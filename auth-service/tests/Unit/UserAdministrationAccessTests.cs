using System.Security.Claims;
using AuthService.Configuration;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace AuthService.Tests.Unit;

public class UserAdministrationAccessTests
{
    private static CogPrincipal Principal(string login, string userType, params string[] roles) =>
        new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(CogClaimTypes.LoginName, login), new Claim(CogClaimTypes.UserType, userType) }
                .Concat(roles.Select(r => new Claim(ClaimTypes.Role, r))),
            authenticationType: "Bearer")).ToCogPrincipal();

    private readonly UserAdministrationAccess _access = new(new UserAdministrationOptions());

    [Theory]
    [InlineData("AdminService")]
    [InlineData("AccountsService")]
    public void Trusted_services_may_administer(string service) =>
        _access.CanAdminister(Principal(service, "Service", CogRoles.Service)).Should().BeTrue();

    [Theory]
    [InlineData("CasinoService")]
    [InlineData("LotteryService")]
    [InlineData("adminservice")]   // names are matched exactly
    public void Other_services_may_not_administer(string service) =>
        _access.CanAdminister(Principal(service, "Service", CogRoles.Service)).Should().BeFalse();

    [Fact]
    public void Admin_user_may_administer() =>
        _access.CanAdminister(Principal("alice", "Employee", CogRoles.Admin)).Should().BeTrue();

    [Fact]
    public void A_user_named_like_a_trusted_service_is_not_a_service() =>
        _access.CanAdminister(Principal("AdminService", "Employee", CogRoles.Service)).Should().BeFalse();

    [Fact]
    public void Trusted_list_is_configurable() =>
        new UserAdministrationAccess(new UserAdministrationOptions { TrustedServices = ["OpsService"] })
            .CanAdminister(Principal("AdminService", "Service", CogRoles.Service)).Should().BeFalse();
}
