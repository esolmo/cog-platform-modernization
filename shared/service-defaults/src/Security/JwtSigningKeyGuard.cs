using System.Text;
using Microsoft.Extensions.Hosting;

namespace Cog.ServiceDefaults.Security;

/// <summary>
/// Refuses to start a service with a missing, weak or publicly known JWT signing key.
/// <para>
/// The development key below is committed to the repository (appsettings.Development.json,
/// test fixtures, E2E scripts), so anyone with repo access could mint an Admin token for any
/// environment that falls back to it. It is accepted only in Development and Testing.
/// </para>
/// </summary>
public static class JwtSigningKeyGuard
{
    /// <summary>The committed local-development key. Never valid outside Development/Testing.</summary>
    public const string DevelopmentSigningKey = "6UZhMYYN1EqSmi7rtNvpRBS46WsNbVuYZwXzNft7h8c=";

    /// <summary>HMAC-SHA256 needs at least 256 bits of key material.</summary>
    public const int MinimumKeyBytes = 32;

    public static readonly IReadOnlySet<string> EnvironmentsAllowingDevelopmentKey =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Environments.Development, "Testing" };

    /// <summary>Returns the key bytes, or throws <see cref="InvalidOperationException"/> with the reason.</summary>
    public static byte[] EnsureUsable(string? signingKey, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
            throw new InvalidOperationException(
                "Jwt:SecretKey is not configured. Provide it through the Jwt__SecretKey environment variable " +
                "(from the cog-jwt-secret Kubernetes secret / AWS Secrets Manager).");

        var keyBytes = Encoding.UTF8.GetBytes(signingKey);
        if (keyBytes.Length < MinimumKeyBytes)
            throw new InvalidOperationException(
                $"Jwt:SecretKey must be at least {MinimumKeyBytes} bytes for HMAC-SHA256 (got {keyBytes.Length}).");

        if (signingKey == DevelopmentSigningKey && !EnvironmentsAllowingDevelopmentKey.Contains(environment.EnvironmentName))
            throw new InvalidOperationException(
                $"Jwt:SecretKey is the committed development key, which is not allowed in the " +
                $"'{environment.EnvironmentName}' environment. Inject a unique secret via Jwt__SecretKey.");

        return keyBytes;
    }
}
