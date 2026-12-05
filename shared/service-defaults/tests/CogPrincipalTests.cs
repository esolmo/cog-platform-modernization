using System.Security.Claims;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class CogPrincipalTests
{
    private static ClaimsPrincipal Token(string userType, int? domainId, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "42"),
            new(CogClaimTypes.LoginName, "someone"),
            new(CogClaimTypes.UserType, userType),
        };
        if (domainId.HasValue) claims.Add(new Claim(CogClaimTypes.DomainId, domainId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Bearer"));
    }

    [Fact]
    public void Customer_token_exposes_customer_id_but_not_agent_id()
    {
        var principal = Token("Customer", 7, CogRoles.CustomerWeb).ToCogPrincipal();

        principal.IsCustomer.Should().BeTrue();
        principal.CustomerId.Should().Be(7);
        principal.AgentId.Should().BeNull();
        principal.UserId.Should().Be(42);
    }

    [Fact]
    public void Agent_token_with_same_domain_id_never_acts_as_that_customer()
    {
        var principal = Token("Agent", 7, CogRoles.Agent).ToCogPrincipal();

        principal.AgentId.Should().Be(7);
        principal.CustomerId.Should().BeNull("agent and customer ids are separate number spaces");
    }

    [Fact]
    public void Unknown_user_type_grants_neither_identity()
    {
        var principal = Token("Martian", 7).ToCogPrincipal();

        principal.UserType.Should().Be(CogUserType.Unknown);
        principal.CustomerId.Should().BeNull();
        principal.AgentId.Should().BeNull();
    }

    [Fact]
    public void Numeric_user_type_outside_enum_is_unknown()
    {
        Token("99", 7).ToCogPrincipal().UserType.Should().Be(CogUserType.Unknown);
    }

    [Fact]
    public void Service_requires_both_user_type_and_role()
    {
        Token("Service", null, CogRoles.Service).ToCogPrincipal().IsService.Should().BeTrue();
        Token("Employee", null, CogRoles.Service).ToCogPrincipal().IsService.Should().BeFalse();
        Token("Service", null).ToCogPrincipal().IsService.Should().BeFalse();
    }

    [Fact]
    public void Unauthenticated_user_is_anonymous()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity()).ToCogPrincipal();

        principal.IsAuthenticated.Should().BeFalse();
        principal.HasUnrestrictedAccess.Should().BeFalse();
        principal.AuditName.Should().Be("system");
    }

    [Fact]
    public void Admin_has_unrestricted_access()
    {
        Token("Employee", null, CogRoles.Admin).ToCogPrincipal().HasUnrestrictedAccess.Should().BeTrue();
    }
}
