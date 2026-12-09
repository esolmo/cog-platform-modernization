using BettingService.Authorization;
using BettingService.Data;
using BettingService.Services;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Ledger;
using Cog.ServiceDefaults.Security;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;
using System.Text.Json.Serialization;

namespace BettingService.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Audit fields (GradedBy, CreatedBy, ...) come from the token, never the request body.
        services.AddControllers(o => o.Filters.Add<AuditStampingFilter>())
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddEndpointsApiExplorer();

        services.AddDbContext<BettingDbContext>(opts =>
            opts.UseSqlServer(
                configuration.GetConnectionString("DefaultConnection"),
                sql => sql.EnableRetryOnFailure(3)));

        services.AddStackExchangeRedisCache(opts =>
            opts.Configuration = configuration.GetConnectionString("Redis"));

        services.AddValidatorsFromAssemblyContaining<Program>();
        services.AddFluentValidationAutoValidation();
        services.AddAutoMapper(cfg => cfg.AddMaps(typeof(Program).Assembly));

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IBettingAccessService, BettingAccessService>();
        services.AddAccountsLedgerClient(configuration);
        // Customers, wager limits and the agent tree come from accounts-service (finding #20).
        services.AddAccountsDirectoryClient(configuration);

        services.AddScoped<IWagerService, WagerService>();
        services.AddScoped<IAgentReportService, AgentReportService>();
        services.AddScoped<IGameService, GameService>();
        services.AddScoped<ILineService, LineService>();
        services.AddScoped<IShadeAccessService, ShadeAccessService>();
        services.AddScoped<ITeaserService, TeaserService>();
        services.AddScoped<ICustomerLookupService, CustomerLookupService>();

        services.AddHealthChecks()
            .AddDbContextCheck<BettingDbContext>("database")
            .AddRedis(configuration.GetConnectionString("Redis")!, "redis");

        return services;
    }

    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddCogJwtAuthentication(configuration, environment);
        services.AddAuthorization();
        services.AddBettingPolicies();
        return services;
    }

    public static IServiceCollection AddSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "COG Betting Service API",
                Version = "v1",
                Description = "Wager management, game lines, and sports data"
            });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Authorization header. Paste the token only — Bearer prefix is added automatically.",
                Name = "Authorization",
                In = ParameterLocation.Header,
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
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
