using System.Text.RegularExpressions;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// When a service calls another service on behalf of a person (admin-service changing a user
/// in auth-service, for example), the call carries the service token, so the person's name is
/// lost. The caller sends it in <see cref="HeaderName"/>, and the receiver records
/// "<c>person via service</c>" in its audit columns.
/// <para>
/// The header is trusted only from service tokens: a user token always audits as itself, so a
/// user cannot pretend to be someone else by setting the header.
/// </para>
/// </summary>
public static partial class ActingUser
{
    public const string HeaderName = "X-Cog-Acting-User";

    /// <summary>Longest name accepted from the header; audit columns are 100 characters.</summary>
    public const int MaxLength = 64;

    /// <summary>The name to record in audit columns for this request.</summary>
    public static string ResolveAuditName(CogPrincipal caller, string? actingUserHeader)
    {
        if (!caller.IsService || string.IsNullOrWhiteSpace(actingUserHeader))
            return caller.AuditName;

        var actingUser = actingUserHeader.Trim();
        if (actingUser.Length > MaxLength || !AllowedName().IsMatch(actingUser))
            return caller.AuditName;

        return $"{actingUser} via {caller.AuditName}";
    }

    // Login names: letters, digits and . _ - @. Anything else (spaces, control characters,
    // separators) could forge or break audit and log lines, so the header is ignored.
    [GeneratedRegex(@"^[A-Za-z0-9._@\-]+$")]
    private static partial Regex AllowedName();
}
