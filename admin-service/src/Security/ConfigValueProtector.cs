using System.Security.Cryptography;
using System.Text;

namespace AdminService.Security;

/// <summary>
/// Encrypts configuration values marked <c>IsEncrypted</c> before they are stored, so a copy of the
/// database (backup, replica, dump) does not reveal them.
/// <para>
/// AES-256-GCM with a key that lives outside the database (<c>ConfigEncryption:Key</c>, from AWS
/// Secrets Manager through the <c>cog-admin-config-key</c> Kubernetes secret). The configuration key
/// (e.g. <c>smtp.password</c>) is bound in as associated data, so a ciphertext copied onto another
/// row does not decrypt. Stored form: <c>enc:v1:&lt;key id&gt;:&lt;base64(nonce | ciphertext | tag)&gt;</c>,
/// where the key id (first 8 hex digits of the key's SHA-256) says which key encrypted it; earlier
/// keys listed in <c>ConfigEncryption:PreviousKeys</c> still decrypt after a rotation.
/// </para>
/// </summary>
public sealed class ConfigValueProtector
{
    public const string Prefix = "enc:v1:";

    /// <summary>The committed local-development key. Never valid outside Development/Testing.</summary>
    public const string DevelopmentKey = "q0Tn1d8h3Yp2bFzW6m9xKc4vRs7uLe5JgA1oPi0HtDw=";

    private const int KeyBytes = 32, NonceBytes = 12, TagBytes = 16;

    private readonly byte[] _key;
    private readonly string _keyId;
    private readonly Dictionary<string, byte[]> _decryptionKeys;

    public ConfigValueProtector(string? key, IEnumerable<string>? previousKeys, IHostEnvironment environment)
    {
        _key = ParseKey(key, "ConfigEncryption:Key");
        if (key == DevelopmentKey && !Cog.ServiceDefaults.Security.JwtSigningKeyGuard.EnvironmentsAllowingDevelopmentKey.Contains(environment.EnvironmentName))
            throw new InvalidOperationException(
                $"ConfigEncryption:Key is the committed development key, which is not allowed in the " +
                $"'{environment.EnvironmentName}' environment. Inject a unique key via ConfigEncryption__Key.");

        _keyId = KeyId(_key);
        _decryptionKeys = new Dictionary<string, byte[]> { [_keyId] = _key };
        foreach (var previous in previousKeys ?? [])
        {
            var bytes = ParseKey(previous, "ConfigEncryption:PreviousKeys");
            _decryptionKeys.TryAdd(KeyId(bytes), bytes);
        }
    }

    public static bool IsProtected(string? stored) => stored is not null && stored.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Encrypts <paramref name="plaintext"/> for the configuration entry <paramref name="configKey"/>.</summary>
    public string Protect(string configKey, string plaintext)
    {
        var data = Encoding.UTF8.GetBytes(plaintext);
        var blob = new byte[NonceBytes + data.Length + TagBytes];
        var nonce = blob.AsSpan(0, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagBytes);
        aes.Encrypt(nonce, data, blob.AsSpan(NonceBytes, data.Length), blob.AsSpan(NonceBytes + data.Length), Encoding.UTF8.GetBytes(configKey));
        return $"{Prefix}{_keyId}:{Convert.ToBase64String(blob)}";
    }

    /// <summary>
    /// The plaintext of a value stored by <see cref="Protect"/>. Throws <see cref="CryptographicException"/>
    /// when the value is malformed, was encrypted with an unknown key, belongs to another entry or was altered.
    /// </summary>
    public string Unprotect(string configKey, string stored)
    {
        if (!IsProtected(stored))
            throw new CryptographicException("The value is not an encrypted configuration value.");
        var parts = stored[Prefix.Length..].Split(':');
        if (parts.Length != 2)
            throw new CryptographicException("The encrypted configuration value is malformed.");
        if (!_decryptionKeys.TryGetValue(parts[0], out var key))
            throw new CryptographicException($"The value was encrypted with key {parts[0]}, which is not configured.");

        byte[] blob;
        try { blob = Convert.FromBase64String(parts[1]); }
        catch (FormatException ex) { throw new CryptographicException("The encrypted configuration value is malformed.", ex); }
        if (blob.Length < NonceBytes + TagBytes)
            throw new CryptographicException("The encrypted configuration value is malformed.");

        var length = blob.Length - NonceBytes - TagBytes;
        var data = new byte[length];
        using var aes = new AesGcm(key, TagBytes);
        aes.Decrypt(blob.AsSpan(0, NonceBytes), blob.AsSpan(NonceBytes, length), blob.AsSpan(NonceBytes + length), data,
            Encoding.UTF8.GetBytes(configKey));
        return Encoding.UTF8.GetString(data);
    }

    /// <summary>Whether <paramref name="stored"/> was encrypted with an earlier key (re-encrypt it on the next write).</summary>
    public bool UsesPreviousKey(string stored) =>
        IsProtected(stored) && !stored.AsSpan(Prefix.Length).StartsWith(_keyId + ":", StringComparison.Ordinal);

    private static byte[] ParseKey(string? key, string setting)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException(
                $"{setting} is not configured. Provide a base64 256-bit key through ConfigEncryption__Key " +
                "(from the cog-admin-config-key Kubernetes secret / AWS Secrets Manager).");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(key); }
        catch (FormatException) { throw new InvalidOperationException($"{setting} must be base64."); }
        if (bytes.Length != KeyBytes)
            throw new InvalidOperationException($"{setting} must be {KeyBytes} bytes (256 bits); got {bytes.Length}.");
        return bytes;
    }

    private static string KeyId(byte[] key) => Convert.ToHexStringLower(SHA256.HashData(key))[..8];
}
