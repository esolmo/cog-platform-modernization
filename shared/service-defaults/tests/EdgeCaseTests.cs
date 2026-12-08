using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

/// <summary>The corners the other suites do not reach.</summary>
public class EdgeCaseTests
{
    [Fact]
    public void Principal_lists_roles_and_answers_any_of_several()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, CogRoles.Agent), new Claim("role", "Extra")], "Bearer")).ToCogPrincipal();

        principal.Roles.Should().BeEquivalentTo([CogRoles.Agent, "Extra"]);
        principal.IsInAnyRole(CogRoles.Admin, CogRoles.Agent).Should().BeTrue();
        principal.IsInAnyRole(CogRoles.Admin).Should().BeFalse();
        principal.IsInAnyRole().Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_user_or_an_unauthenticated_identity_is_anonymous(bool withIdentity)
    {
        var user = withIdentity ? new ClaimsPrincipal(new ClaimsIdentity([new Claim(CogClaimTypes.LoginName, "x")])) : null;

        var principal = CogPrincipal.FromClaims(user);

        principal.IsAuthenticated.Should().BeFalse();
        principal.AuditName.Should().Be("system");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_service_without_a_name_signs_its_tokens_as_cog_service(string name)
    {
        var key = Encoding.UTF8.GetBytes(JwtSigningKeyGuard.DevelopmentSigningKey);
        var token = new ServiceTokenProvider(new CogJwtOptions(), key, name, TimeProvider.System).GetToken();

        new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
            .Should().Contain(c => c.Type == CogClaimTypes.LoginName && c.Value == "cog-service");
    }

    private sealed class WriteOnlyAudit
    {
        private string _value = "forged";
        public string CreatedBy { set => _value = value; }
        public string Value => _value;
    }

    [Fact]
    public void Stamp_skips_a_property_it_cannot_read()
    {
        var target = new WriteOnlyAudit();

        AuditStampingFilter.Stamp(target, "alice", depth: 0);

        target.Value.Should().Be("forged");
    }

    [Fact]
    public void Wager_limits_keep_each_value()
    {
        var limits = new DirectoryWagerLimits(MaxStraight: 1, MaxParlay: 2, MaxParlayPayout: 3, MaxParlayLegs: 4,
            MaxTeaser: 5, MaxIfBet: 6, MinWager: 7);

        (limits.MaxStraight, limits.MaxParlay, limits.MaxParlayPayout, limits.MaxParlayLegs, limits.MaxTeaser, limits.MaxIfBet, limits.MinWager)
            .Should().Be((1m, 2m, 3m, 4, 5m, 6m, 7m));
    }
}
