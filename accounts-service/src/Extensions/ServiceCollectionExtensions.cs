using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using Microsoft.OpenApi.Models;

namespace AccountsService.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<IAgentService, AgentService>();
        services.AddScoped<ITransactionService, TransactionService>();
        services.AddScoped<ILedgerService, LedgerService>();
        services.AddScoped<IDirectoryService, DirectoryService>();
        services.AddScoped<IAccountAccessService, AccountAccessService>();
        services.AddSingleton<IBettingProvisioningService, BettingProvisioningService>();
        services.AddSingleton<IAuthProvisioningService, AuthProvisioningService>();
        return services;
    }

    /// <summary>
    /// Named HttpClients for the services accounts-service calls. Each request carries this
    /// service's own short-lived JWT (role "Service") via <see cref="ServiceTokenHandler"/>.
    /// </summary>
    public static IServiceCollection AddServiceClients(this IServiceCollection services, IConfiguration configuration)
    {
        var authBaseUrl     = configuration["Services:AuthService:BaseUrl"]    ?? "http://localhost:5010";
        var bettingBaseUrl  = configuration["Services:BettingService:BaseUrl"] ?? "http://localhost:5050";

        services.AddHttpClient(ServiceClientNames.AuthService, client =>
        {
            client.BaseAddress = new Uri(authBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        }).AddHttpMessageHandler<ServiceTokenHandler>();

        services.AddHttpClient(ServiceClientNames.BettingService, client =>
        {
            client.BaseAddress = new Uri(bettingBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(15);
        }).AddHttpMessageHandler<ServiceTokenHandler>();

        return services;
    }

    public static IServiceCollection AddJwtAuthentication(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddCogJwtAuthentication(configuration, environment);
        services.AddAuthorization();
        return services;
    }

    public static IServiceCollection AddSwaggerDocumentation(this IServiceCollection services)
    {
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title   = "COG Accounts Service",
                Version = "v1",
                Description = "Customer accounts, balances, and financial transaction management"
            });
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = "JWT Authorization header. Format: Bearer {token}",
                Name        = "Authorization",
                In          = ParameterLocation.Header,
                Type        = SecuritySchemeType.Http,
                Scheme      = "bearer"
            });
            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id   = "Bearer"
                        }
                    },
                    []
                }
            });
        });
        return services;
    }
}
