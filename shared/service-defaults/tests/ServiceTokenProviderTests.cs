using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class ServiceTokenProviderTests
{
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly CogJwtOptions Jwt = new()
    {
        SecretKey = JwtSigningKeyGuard.DevelopmentSigningKey,
        Issuer    = "cog-auth-service",
        Audience  = "cog-services",
    };

    private static ServiceTokenProvider CreateProvider(TimeProvider clock) =>
        new(Jwt, Encoding.UTF8.GetBytes(Jwt.SecretKey), "betting-service", clock);

    [Fact]
    public void Token_validates_against_shared_parameters_and_carries_service_identity()
    {
        var token = CreateProvider(TimeProvider.System).GetToken();

        var handler = new JwtSecurityTokenHandler();
        var principal = handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer      = Jwt.Issuer,
            ValidAudience    = Jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Jwt.SecretKey)),
        }, out _);

        var cog = principal.ToCogPrincipal();
        cog.IsService.Should().BeTrue();
        cog.LoginName.Should().Be("betting-service");
        cog.CustomerId.Should().BeNull();
        cog.AgentId.Should().BeNull();
    }

    [Fact]
    public void Token_is_cached_until_close_to_expiry()
    {
        var clock = new ManualClock(DateTimeOffset.UtcNow);
        var provider = CreateProvider(clock);

        var first = provider.GetToken();
        clock.Now = clock.Now.AddMinutes(3);
        provider.GetToken().Should().Be(first);

        clock.Now = clock.Now.AddMinutes(2);
        provider.GetToken().Should().NotBe(first);
    }

    [Theory]
    [InlineData(0, 0, 1, PageRequest.DefaultPageSize)]
    [InlineData(-5, 10, 1, 10)]
    [InlineData(3, 100_000, 3, PageRequest.MaxPageSize)]
    [InlineData(2, 25, 2, 25)]
    public void Paging_is_normalized(int page, int pageSize, int expectedPage, int expectedSize)
    {
        var request = PageRequest.Normalize(page, pageSize);
        request.Page.Should().Be(expectedPage);
        request.PageSize.Should().Be(expectedSize);
        request.Skip.Should().BeGreaterThanOrEqualTo(0);
    }
}
