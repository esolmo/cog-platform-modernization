using Xunit;
using AuthService.Configuration;
using AuthService.Entities;
using AuthService.Services;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace AuthService.Tests.Unit;

public class TokenServiceTests
{
    private readonly TokenService _sut;
    private readonly JwtOptions   _options;

    public TokenServiceTests()
    {
        _options = new JwtOptions
        {
            SecretKey                = "SuperSecretKeyForTestingPurposesOnly123!",
            Issuer                   = "cog-auth-service",
            Audience                 = "cog-services",
            AccessTokenExpiryMinutes = 15,
            RefreshTokenExpiryDays   = 7
        };
        _sut = new TokenService(Options.Create(_options));
    }

    [Fact]
    public void GenerateAccessToken_WithValidUser_ReturnsNonEmptyToken()
    {
        var user = BuildTestUser();
        var roles = new[] { RoleNames.Agent };
        var permissions = new[] { PermissionNames.WagersCreate, PermissionNames.WagersRead };

        var token = _sut.GenerateAccessToken(user, roles, permissions);

        token.Should().NotBeNullOrEmpty();
        token.Split('.').Should().HaveCount(3, "JWT must have three dot-separated parts");
    }

    // Tokens are validated exactly as the downstream services do (Cog.ServiceDefaults
    // AddCogJwtAuthentication): issuer, audience, lifetime and HMAC signature.
    private ClaimsPrincipal? Validate(string token)
    {
        try
        {
            return new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer      = _options.Issuer,
                ValidAudience    = _options.Audience,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SecretKey)),
                ClockSkew        = TimeSpan.Zero
            }, out _);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    [Fact]
    public void GenerateAccessToken_ProducesTokenCarryingUserIdentity()
    {
        var user  = BuildTestUser();
        var token = _sut.GenerateAccessToken(user, [RoleNames.Agent], []);

        var principal = Validate(token);

        principal.Should().NotBeNull();
        principal!.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be(user.Id.ToString());
        principal.FindFirstValue("login_name").Should().Be(user.LoginName);
        principal.FindFirstValue("user_type").Should().Be("Agent");
        principal.FindFirstValue("domain_id").Should().Be("10");
    }

    [Fact]
    public void GenerateAccessToken_TamperedTokenFailsValidation()
    {
        var user  = BuildTestUser();
        var token = _sut.GenerateAccessToken(user, [], []);
        var tampered = token[..^5] + "XXXXX";

        Validate(tampered).Should().BeNull();
    }

    [Fact]
    public void GenerateRefreshToken_ProducesUniqueTokens()
    {
        var token1 = _sut.GenerateRefreshToken();
        var token2 = _sut.GenerateRefreshToken();

        token1.Should().NotBe(token2);
    }

    [Fact]
    public void HashToken_SameInputProducesSameHash()
    {
        const string raw = "my-test-token";

        var hash1 = _sut.HashToken(raw);
        var hash2 = _sut.HashToken(raw);

        hash1.Should().Be(hash2);
    }

    [Fact]
    public void HashToken_DifferentInputsProduceDifferentHashes()
    {
        var hash1 = _sut.HashToken("token-one");
        var hash2 = _sut.HashToken("token-two");

        hash1.Should().NotBe(hash2);
    }

    [Fact]
    public void GenerateAccessToken_IncludesRolesAndPermissionsAsClaims()
    {
        var user        = BuildTestUser();
        var roles       = new[] { RoleNames.Agent, RoleNames.LinesManager };
        var permissions = new[] { PermissionNames.LinesRead, PermissionNames.LinesWrite };

        var token     = _sut.GenerateAccessToken(user, roles, permissions);
        var principal = Validate(token);

        principal.Should().NotBeNull();
        principal!.FindAll(ClaimTypes.Role).Select(c => c.Value).Should().BeEquivalentTo(roles);
        principal.FindAll("permission").Select(c => c.Value).Should().BeEquivalentTo(permissions);
    }

    private static ApplicationUser BuildTestUser() => new()
    {
        Id             = 42,
        LoginName      = "testagent",
        PasswordHash   = BCrypt.Net.BCrypt.HashPassword("TestPass123!"),
        UserType       = UserType.Agent,
        DomainEntityId = 10,
        IsActive       = true
    };
}
