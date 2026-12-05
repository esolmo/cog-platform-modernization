using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class JwtSigningKeyGuardTests
{
    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private const string StrongKey = "a-unique-production-secret-that-is-long-enough-123";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_key_is_rejected(string? key)
    {
        var act = () => JwtSigningKeyGuard.EnsureUsable(key, new FakeEnvironment("Production"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*not configured*");
    }

    [Fact]
    public void Short_key_is_rejected()
    {
        var act = () => JwtSigningKeyGuard.EnsureUsable("too-short", new FakeEnvironment("Development"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*at least 32 bytes*");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Development_key_is_rejected_outside_development(string environment)
    {
        var act = () => JwtSigningKeyGuard.EnsureUsable(
            JwtSigningKeyGuard.DevelopmentSigningKey, new FakeEnvironment(environment));
        act.Should().Throw<InvalidOperationException>().WithMessage("*committed development key*");
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Development_key_is_allowed_locally(string environment)
    {
        JwtSigningKeyGuard.EnsureUsable(JwtSigningKeyGuard.DevelopmentSigningKey, new FakeEnvironment(environment))
            .Should().NotBeEmpty();
    }

    [Fact]
    public void Strong_key_is_allowed_in_production()
    {
        JwtSigningKeyGuard.EnsureUsable(StrongKey, new FakeEnvironment("Production")).Should().NotBeEmpty();
    }
}
