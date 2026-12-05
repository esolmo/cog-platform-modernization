using Cog.ServiceDefaults.Security;

namespace AuthService.Configuration;

/// <summary>
/// Who may manage users, roles and permissions.
/// <para>
/// Every service can mint a service token (they share the signing key), so the plain
/// <c>Service</c> role would let any of them, casino or lottery included, grant Admin to anyone.
/// Only the services named in <see cref="UserAdministrationOptions.TrustedServices"/> are accepted;
/// a service token carries its name (the application name) as its login name.
/// </para>
/// </summary>
public static class UserAdministrationPolicies
{
    /// <summary>Admins and trusted services: update, reset, deactivate, roles, permissions.</summary>
    public const string Administer = "UserAdministration";

    /// <summary><see cref="Administer"/> plus master agents (create and list; limited in the service).</summary>
    public const string CreateOrList = "UserCreation";

    public static void AddUserAdministrationPolicies(this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(UserAdministrationOptions.SectionName).Get<UserAdministrationOptions>()
                      ?? new UserAdministrationOptions();
        var access = new UserAdministrationAccess(options);
        services.AddSingleton(access);

        services.AddAuthorizationBuilder()
            .AddPolicy(Administer, policy => policy.RequireAssertion(ctx =>
                access.CanAdminister(ctx.User.ToCogPrincipal())))
            .AddPolicy(CreateOrList, policy => policy.RequireAssertion(ctx =>
            {
                var caller = ctx.User.ToCogPrincipal();
                return access.CanAdminister(caller) || caller.IsInRole(CogRoles.MasterAgent);
            }));
    }
}

public sealed class UserAdministrationOptions
{
    public const string SectionName = "Security:UserAdministration";

    /// <summary>
    /// Service names (their application names) allowed to manage users: admin-service (the
    /// admin-ui facade) and accounts-service (provisioning agent and customer logins).
    /// </summary>
    public string[] TrustedServices { get; set; } = ["AdminService", "AccountsService"];
}

public sealed class UserAdministrationAccess(UserAdministrationOptions options)
{
    private readonly HashSet<string> _trusted = new(options.TrustedServices, StringComparer.Ordinal);

    /// <summary>An administrator, or a service on the trusted list.</summary>
    public bool CanAdminister(CogPrincipal caller) =>
        caller.IsAdmin || (caller.IsService && _trusted.Contains(caller.LoginName));
}
