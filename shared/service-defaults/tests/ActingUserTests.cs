using System.Security.Claims;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class ActingUserTests
{
    private static CogPrincipal Principal(string loginName, string userType, params string[] roles) =>
        new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(CogClaimTypes.LoginName, loginName), new Claim(CogClaimTypes.UserType, userType) }
                .Concat(roles.Select(r => new Claim(ClaimTypes.Role, r))),
            authenticationType: "Bearer")).ToCogPrincipal();

    private static readonly CogPrincipal AdminService = Principal("admin-service", "Service", CogRoles.Service);
    private static readonly CogPrincipal AdminUser    = Principal("alice", "Employee", CogRoles.Admin);

    [Fact]
    public void Service_caller_with_header_audits_as_person_via_service() =>
        ActingUser.ResolveAuditName(AdminService, "bob.smith").Should().Be("bob.smith via admin-service");

    [Fact]
    public void Service_caller_without_header_audits_as_service() =>
        ActingUser.ResolveAuditName(AdminService, null).Should().Be("admin-service");

    [Fact]
    public void User_token_ignores_header_so_users_cannot_impersonate() =>
        ActingUser.ResolveAuditName(AdminUser, "someone-else").Should().Be("alice");

    [Theory]
    [InlineData("bob\r\nINFO forged log line")]
    [InlineData("bob smith")]
    [InlineData("bob;drop")]
    public void Header_with_unsafe_characters_is_ignored(string header) =>
        ActingUser.ResolveAuditName(AdminService, header).Should().Be("admin-service");

    [Fact]
    public void Header_longer_than_limit_is_ignored() =>
        ActingUser.ResolveAuditName(AdminService, new string('a', ActingUser.MaxLength + 1)).Should().Be("admin-service");
}
