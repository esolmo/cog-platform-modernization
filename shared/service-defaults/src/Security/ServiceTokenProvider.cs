using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.IdentityModel.Tokens;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// Issues short-lived tokens that identify this service (role <see cref="CogRoles.Service"/>,
/// user type <see cref="CogUserType.Service"/>) for service-to-service calls such as ledger
/// postings and user provisioning.
/// <para>
/// All services already share the HMAC signing key to validate auth-service tokens, so a
/// service-minted token adds no new trust: whoever holds the key can mint any token. It does
/// remove the need to store an Admin password in every caller's configuration.
/// </para>
/// </summary>
public interface IServiceTokenProvider
{
    string GetToken();
}

public sealed class ServiceTokenProvider : IServiceTokenProvider
{
    private static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RenewBefore   = TimeSpan.FromMinutes(1);

    private readonly CogJwtOptions _jwt;
    private readonly SigningCredentials _credentials;
    private readonly string _serviceName;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private string? _cachedToken;
    private DateTimeOffset _cachedExpiry;

    public ServiceTokenProvider(CogJwtOptions jwt, byte[] signingKey, string serviceName, TimeProvider clock)
    {
        _jwt         = jwt;
        _credentials = new SigningCredentials(new SymmetricSecurityKey(signingKey), SecurityAlgorithms.HmacSha256);
        _serviceName = string.IsNullOrWhiteSpace(serviceName) ? "cog-service" : serviceName;
        _clock       = clock;
    }

    public string GetToken()
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            if (_cachedToken is not null && now < _cachedExpiry - RenewBefore)
                return _cachedToken;

            var expires = now + TokenLifetime;
            var token = new JwtSecurityToken(
                issuer:   _jwt.Issuer,
                audience: _jwt.Audience,
                claims:
                [
                    new Claim(CogClaimTypes.Subject,   $"service:{_serviceName}"),
                    new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                    new Claim(CogClaimTypes.LoginName, _serviceName),
                    new Claim(CogClaimTypes.UserType,  nameof(CogUserType.Service)),
                    new Claim(ClaimTypes.Role,         CogRoles.Service),
                ],
                notBefore: now.UtcDateTime,
                expires:   expires.UtcDateTime,
                signingCredentials: _credentials);

            _cachedToken  = new JwtSecurityTokenHandler().WriteToken(token);
            _cachedExpiry = expires;
            return _cachedToken;
        }
    }
}

/// <summary>Attaches this service's own bearer token to every outgoing request of an HttpClient.</summary>
public sealed class ServiceTokenHandler(IServiceTokenProvider tokenProvider) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenProvider.GetToken());
        return base.SendAsync(request, cancellationToken);
    }
}
