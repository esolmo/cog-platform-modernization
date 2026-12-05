using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

namespace Cog.ServiceDefaults.Security;

public sealed class CogJwtOptions
{
    public const string SectionName = "Jwt";

    public string SecretKey { get; set; } = string.Empty;
    public string Issuer    { get; set; } = "cog-auth-service";
    public string Audience  { get; set; } = "cog-services";
}

public static class CogJwtAuthenticationExtensions
{
    /// <summary>
    /// Registers JWT bearer validation identical across all COG services, plus
    /// <see cref="ICurrentPrincipalAccessor"/> and <see cref="IServiceTokenProvider"/>.
    /// Startup fails if the signing key is missing, too short, or the committed development
    /// key outside Development/Testing (see <see cref="JwtSigningKeyGuard"/>).
    /// </summary>
    /// <param name="signalRHubPathPrefix">
    /// When set, an <c>access_token</c> query-string parameter is accepted for requests under this
    /// path (browsers cannot send an Authorization header on a WebSocket upgrade).
    /// </param>
    public static IServiceCollection AddCogJwtAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string? signalRHubPathPrefix = null)
    {
        var jwt = configuration.GetSection(CogJwtOptions.SectionName).Get<CogJwtOptions>() ?? new CogJwtOptions();
        var keyBytes = JwtSigningKeyGuard.EnsureUsable(jwt.SecretKey, environment);
        var signingKey = new SymmetricSecurityKey(keyBytes);

        services.Configure<CogJwtOptions>(configuration.GetSection(CogJwtOptions.SectionName));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // auth-service issues tokens with JwtSecurityTokenHandler and no 'kid' header;
                // the newer JsonWebTokenHandler rejects those with IDX10517.
                options.UseSecurityTokenValidators = true;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer           = true,
                    ValidateAudience         = true,
                    ValidateLifetime         = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer              = jwt.Issuer,
                    ValidAudience            = jwt.Audience,
                    IssuerSigningKey         = signingKey,
                    IssuerSigningKeyResolver = (_, _, _, _) => [signingKey],
                    ClockSkew                = TimeSpan.FromSeconds(30)
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (signalRHubPathPrefix is not null
                            && context.HttpContext.Request.Path.StartsWithSegments(signalRHubPathPrefix)
                            && context.Request.Query.TryGetValue("access_token", out var token)
                            && !string.IsNullOrEmpty(token))
                        {
                            context.Token = token;
                        }
                        return Task.CompletedTask;
                    },
                    OnAuthenticationFailed = context =>
                    {
                        var logger = context.HttpContext.RequestServices
                            .GetRequiredService<ILoggerFactory>()
                            .CreateLogger("Cog.ServiceDefaults.JwtAuthentication");
                        logger.LogWarning("JWT authentication failed: {FailureType} - {FailureMessage}",
                            context.Exception.GetType().Name, context.Exception.Message);
                        return Task.CompletedTask;
                    }
                };
            });

        services.AddHttpContextAccessor();
        services.AddSingleton<ICurrentPrincipalAccessor, HttpContextCurrentPrincipalAccessor>();
        services.AddSingleton<IServiceTokenProvider>(sp =>
            new ServiceTokenProvider(jwt, keyBytes, environment.ApplicationName, TimeProvider.System));
        services.AddTransient<ServiceTokenHandler>();

        return services;
    }
}
