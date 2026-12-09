namespace AuthService.Configuration;

/// <summary>
/// Who may read sign-in addresses. Every service can mint a service token, so the plain
/// <c>Service</c> role is not enough: only the services named here (their application names) are
/// answered. accounts-service runs the agents' IP Checker and decides which players an agent sees.
/// </summary>
public sealed class LoginHistoryOptions
{
    public const string SectionName = "Security:LoginHistory";

    public string[] Readers { get; set; } = ["AccountsService"];
}
