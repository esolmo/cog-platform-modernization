using Cog.ServiceDefaults.Security;

namespace AdminService.Services;

/// <summary>The signed-in user of the current request, as the access token describes them.</summary>
public interface ICurrentCaller
{
    /// <summary>auth-service user id (<c>sub</c>); 0 when unknown.</summary>
    int UserId { get; }
    bool IsAdmin { get; }
    IReadOnlySet<string> Permissions { get; }
}

public sealed class CurrentCaller(IHttpContextAccessor httpContextAccessor) : ICurrentCaller
{
    private const string PermissionClaim = "permission";

    private CogPrincipal Principal => CogPrincipal.FromClaims(httpContextAccessor.HttpContext?.User);

    public int UserId => Principal.UserId ?? 0;

    public bool IsAdmin => Principal.IsAdmin;

    public IReadOnlySet<string> Permissions =>
        (httpContextAccessor.HttpContext?.User.FindAll(PermissionClaim).Select(c => c.Value) ?? [])
            .ToHashSet(StringComparer.Ordinal);
}
