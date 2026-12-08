using System.Security.Cryptography;
using AdminService.Security;
using FluentAssertions;
using Microsoft.Extensions.Hosting.Internal;

namespace AdminService.Tests.Unit;

/// <summary>Encryption of configuration values marked IsEncrypted, and which keys it accepts.</summary>
public class ConfigValueProtectorTests
{
    private static readonly string OtherKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    private static HostingEnvironment Env(string name) => new() { EnvironmentName = name };

    private static ConfigValueProtector Protector(string? key = ConfigValueProtector.DevelopmentKey, string[]? previous = null, string env = "Testing") =>
        new(key, previous, Env(env));

    [Theory]
    [InlineData("s3cret")]
    [InlineData("")]
    [InlineData("pässwörd ✓ with: colons")]
    public void Protect_ThenUnprotect_ReturnsThePlaintext(string plaintext)
    {
        var protector = Protector();

        var stored = protector.Protect("smtp.password", plaintext);

        ConfigValueProtector.IsProtected(stored).Should().BeTrue();
        if (plaintext.Length > 0) stored.Should().NotContain(plaintext);
        protector.Unprotect("smtp.password", stored).Should().Be(plaintext);
        protector.UsesPreviousKey(stored).Should().BeFalse();
    }

    [Fact]
    public void Protect_UsesAFreshNonce_SoEqualValuesDoNotLookEqual()
    {
        var protector = Protector();

        protector.Protect("k", "same").Should().NotBe(protector.Protect("k", "same"));
    }

    [Fact]
    public void AValueCopiedToAnotherEntry_DoesNotDecrypt()
    {
        var protector = Protector();
        var stored = protector.Protect("smtp.password", "s3cret");

        protector.Invoking(p => p.Unprotect("api.token", stored)).Should().Throw<CryptographicException>();
    }

    [Fact]
    public void AnAlteredValue_DoesNotDecrypt()
    {
        var protector = Protector();
        var stored = protector.Protect("k", "s3cret");
        var blob = Convert.FromBase64String(stored[(stored.LastIndexOf(':') + 1)..]);
        blob[^1] ^= 1;
        var tampered = stored[..(stored.LastIndexOf(':') + 1)] + Convert.ToBase64String(blob);

        protector.Invoking(p => p.Unprotect("k", tampered)).Should().Throw<CryptographicException>();
    }

    [Theory]
    [InlineData("plain text")]
    [InlineData("enc:v1:onlyonepart")]
    [InlineData("enc:v1:a:b:c")]
    [InlineData("enc:v1:{id}:not base64!")]
    [InlineData("enc:v1:{id}:AAAA")]
    public void MalformedValues_AreRefused(string stored)
    {
        var protector = Protector();
        var keyId = protector.Protect("k", "x")[ConfigValueProtector.Prefix.Length..].Split(':')[0];

        protector.Invoking(p => p.Unprotect("k", stored.Replace("{id}", keyId))).Should().Throw<CryptographicException>();
    }

    [Fact]
    public void AValueUnderAnUnknownKey_IsRefused_WithoutRevealingTheKey()
    {
        var stored = Protector(OtherKey).Protect("k", "s3cret");

        Protector().Invoking(p => p.Unprotect("k", stored))
            .Should().Throw<CryptographicException>().WithMessage("*not configured*")
            .Which.Message.Should().NotContain(OtherKey);
    }

    [Fact]
    public void AfterARotation_ThePreviousKeyStillDecrypts_AndItsValuesAreFlagged()
    {
        var oldValue = Protector(OtherKey).Protect("k", "s3cret");
        var rotated = Protector(ConfigValueProtector.DevelopmentKey, [OtherKey, OtherKey]);

        rotated.Unprotect("k", oldValue).Should().Be("s3cret");
        rotated.UsesPreviousKey(oldValue).Should().BeTrue();
        rotated.UsesPreviousKey(rotated.Protect("k", "s3cret")).Should().BeFalse();
        rotated.UsesPreviousKey("plain").Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain")]
    [InlineData("ENC:V1:abc:def")]
    public void IsProtected_IsFalseForValuesWithoutThePrefix(string? value) =>
        ConfigValueProtector.IsProtected(value).Should().BeFalse();

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void TheDevelopmentKey_IsRefusedOutsideDevelopmentAndTesting(string env)
    {
        var create = () => Protector(env: env);

        create.Should().Throw<InvalidOperationException>().WithMessage("*development key*");
        Protector(OtherKey, env: env).Should().NotBeNull();
    }

    [Theory]
    [InlineData(null, "*not configured*")]
    [InlineData("  ", "*not configured*")]
    [InlineData("not base64!", "*base64*")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==", "*32 bytes*got 16*")]
    public void AMissingOrInvalidKey_StopsStartUp(string? key, string message) =>
        ((Action)(() => Protector(key, env: "Development"))).Should().Throw<InvalidOperationException>().WithMessage(message);

    [Fact]
    public void AnInvalidPreviousKey_StopsStartUp_NamingThatSetting() =>
        ((Action)(() => Protector(previous: ["short"]))).Should().Throw<InvalidOperationException>()
            .WithMessage("ConfigEncryption:PreviousKeys*");
}
