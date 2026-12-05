using Cog.ServiceDefaults.Security;

namespace AdminService.Services.AuthService;

/// <summary>
/// Names the administrator behind a call to auth-service in <see cref="ActingUser.HeaderName"/>:
/// the request itself carries admin-service's service token, so auth-service's audit columns
/// would otherwise only say "AdminService".
/// </summary>
public sealed class ActingUserHandler(IHttpContextAccessor httpContextAccessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var caller = CogPrincipal.FromClaims(httpContextAccessor.HttpContext?.User);
        if (caller.IsAuthenticated && !string.IsNullOrWhiteSpace(caller.LoginName))
        {
            request.Headers.Remove(ActingUser.HeaderName);
            request.Headers.Add(ActingUser.HeaderName, caller.LoginName);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
