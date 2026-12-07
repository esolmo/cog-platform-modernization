using System.Security.Claims;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class StaffAuthorizationTests
{
    private static ClaimsPrincipal Token(string userType, string[] roles, params string[] permissions)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, "42"),
            new(CogClaimTypes.LoginName, "someone"),
            new(CogClaimTypes.UserType, userType),
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(permissions.Select(p => new Claim(CogClaimTypes.Permission, p)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Bearer"));
    }

    [Fact]
    public void Permissions_AreReadFromThePermissionClaims()
    {
        var principal = Token("Employee", [CogRoles.Cashier], CogPermissions.AccountsRead, CogPermissions.AccountsDeposit)
            .ToCogPrincipal();

        principal.Permissions.Should().BeEquivalentTo([CogPermissions.AccountsRead, CogPermissions.AccountsDeposit]);
        principal.HasPermission(CogPermissions.AccountsDeposit).Should().BeTrue();
        principal.HasPermission(CogPermissions.AccountsWrite).Should().BeFalse();
    }

    [Theory]
    [InlineData("Employee", true)]
    [InlineData("Agent", false)]     // an agent's Accounts.Read covers its own hierarchy only
    [InlineData("Customer", false)]  // a customer's Wagers.Read covers its own wagers only
    [InlineData("Service", false)]
    [InlineData("Martian", false)]
    public void StaffPermission_IsOnlyHeldByEmployeeLogins(string userType, bool expected)
    {
        var principal = Token(userType, [], CogPermissions.AccountsRead).ToCogPrincipal();

        principal.HasStaffPermission(CogPermissions.AccountsRead).Should().Be(expected);
    }

    [Theory]
    [InlineData(CogRoles.MasterAgent)]
    [InlineData(CogRoles.Agent)]
    [InlineData(CogRoles.SubAgent)]
    [InlineData(CogRoles.CustomerWeb)]
    public void EmployeeHoldingAnAgentOrCustomerRole_HasNoStaffPermission(string role)
    {
        // MasterAgent's permissions are meant for its own tree: on a staff login they would reach the whole book.
        var principal = Token("Employee", [CogRoles.Cashier, role], CogPermissions.AccountsWrite).ToCogPrincipal();

        principal.IsStaff.Should().BeFalse();
        principal.HasStaffPermission(CogPermissions.AccountsWrite).Should().BeFalse();
    }

    [Fact]
    public void StaffPermission_NeedsOneOfTheNamedPermissions()
    {
        var principal = Token("Employee", [], CogPermissions.LinesRead).ToCogPrincipal();

        principal.HasStaffPermission(CogPermissions.AccountsRead, CogPermissions.LinesRead).Should().BeTrue();
        principal.HasStaffPermission(CogPermissions.AccountsRead).Should().BeFalse();
        CogPrincipal.Anonymous.HasStaffPermission(CogPermissions.AccountsRead).Should().BeFalse();
    }

    private static async Task<bool> AuthorizeAsync(ClaimsPrincipal user)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddAuthorizationBuilder().AddPolicy("p", policy =>
            policy.RequireRoleOrStaffPermission([CogRoles.Admin, CogRoles.MasterAgent], CogPermissions.AccountsDeposit));
        await using var provider = services.BuildServiceProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();
        return (await authorization.AuthorizeAsync(user, "p")).Succeeded;
    }

    [Fact]
    public async Task Policy_AdmitsTheNamedRoles()
    {
        (await AuthorizeAsync(Token("Agent", [CogRoles.MasterAgent]))).Should().BeTrue();
        (await AuthorizeAsync(Token("Employee", [CogRoles.Admin]))).Should().BeTrue();
    }

    [Fact]
    public async Task Policy_AdmitsStaffWithThePermission_NotAgentsOrStaffWithout()
    {
        (await AuthorizeAsync(Token("Employee", [CogRoles.Cashier], CogPermissions.AccountsDeposit))).Should().BeTrue();
        (await AuthorizeAsync(Token("Employee", [CogRoles.ReadOnly], CogPermissions.AccountsRead))).Should().BeFalse();
        (await AuthorizeAsync(Token("Agent", [CogRoles.Agent], CogPermissions.AccountsDeposit))).Should().BeFalse();
    }

    [Fact]
    public async Task Policy_RejectsAnonymousCallers()
    {
        (await AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()))).Should().BeFalse();
    }

    [Fact]
    public void Policy_WithoutPermissions_IsAMistake()
    {
        var build = () => new AuthorizationPolicyBuilder().RequireRoleOrStaffPermission([CogRoles.Admin]);

        build.Should().Throw<ArgumentException>();
    }
}
