using AuthService.Configuration;
using AuthService.Data;
using AuthService.Services;
using FluentValidation;
using FluentValidation.AspNetCore;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

namespace AuthService.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddControllers()
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddEndpointsApiExplorer();

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        services.AddDbContext<AuthDbContext>(opts =>
            opts.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                sql => sql.EnableRetryOnFailure(3)));

        services.AddStackExchangeRedisCache(opts =>
            opts.Configuration = configuration.GetConnectionString("Redis"));

        services.AddValidatorsFromAssemblyContaining<Program>();
        services.AddFluentValidationAutoValidation();

        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<IAuthService,  AuthService.Services.AuthService>();
        services.AddScoped<ILoginHistory, LoginHistory>();
        services.Configure<LoginHistoryOptions>(configuration.GetSection(LoginHistoryOptions.SectionName));
        services.AddScoped<IUserService,  UserService>();
        services.AddScoped<IRoleService,  RoleService>();

        services.AddHealthChecks()
            .AddDbContextCheck<AuthDbContext>("database")
            .AddRedis(configuration.GetConnectionString("Redis")!, "redis");

        return services;
    }

    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // Same validation as every other service; refuses to start with a missing, weak or
        // committed-development signing key outside Development/Testing.
        services.AddCogJwtAuthentication(configuration, environment);
        services.AddAuthorization();
        services.AddUserAdministrationPolicies(configuration);
        return services;
    }

    /// <summary>
    /// Brute-force protection for the anonymous credential endpoints: a per-client-IP fixed
    /// window on /api/auth/login and /api/auth/refresh (see <see cref="AuthRateLimiting"/>),
    /// plus the per-login lockout in <see cref="ILoginAttemptTracker"/>.
    /// </summary>
    public static IServiceCollection AddLoginProtection(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<LoginLockoutOptions>(configuration.GetSection(LoginLockoutOptions.SectionName));
        services.AddScoped<ILoginAttemptTracker, DistributedLoginAttemptTracker>();

        var limits = configuration.GetSection(AuthRateLimiting.SectionName).Get<AuthRateLimiting>() ?? new AuthRateLimiting();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(AuthRateLimiting.LoginPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit          = limits.PermitLimit,
                        Window               = TimeSpan.FromSeconds(limits.WindowSeconds),
                        QueueLimit           = 0,
                        AutoReplenishment    = true
                    }));
            options.OnRejected = (context, _) =>
            {
                context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger("AuthService.RateLimiting")
                    .LogWarning("Login rate limit exceeded for {ClientIp} on {Path}",
                        context.HttpContext.Connection.RemoteIpAddress, context.HttpContext.Request.Path);
                return ValueTask.CompletedTask;
            };
        });

        return services;
    }

    public static IServiceCollection AddSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title       = "COG Auth Service API",
                Version     = "v1",
                Description = "Authentication, authorization, and user management"
            });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description  = "Paste your JWT access token (obtained from POST /api/auth/login). Do NOT include the 'Bearer ' prefix — Swagger adds it automatically.",
                Name         = "Authorization",
                In           = ParameterLocation.Header,
                Type         = SecuritySchemeType.Http,
                Scheme       = "bearer",
                BearerFormat = "JWT"
            });

            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                    },
                    Array.Empty<string>()
                }
            });
        });

        return services;
    }
}

/// <summary>Per-client-IP limit for the anonymous credential endpoints.</summary>
public sealed class AuthRateLimiting
{
    public const string SectionName = "Security:LoginRateLimit";
    public const string LoginPolicy = "login";

    public int PermitLimit   { get; set; } = 20;
    public int WindowSeconds { get; set; } = 60;
}
