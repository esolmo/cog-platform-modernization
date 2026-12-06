using AdminService.Controllers;
using AdminService.Services;
using AdminService.Services.AuthService;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace AdminService.Tests.Unit;

public class ErrorResultsTests
{
    [Theory]
    [InlineData(AuthErrorCodes.NotFound, StatusCodes.Status404NotFound)]
    [InlineData(AuthErrorCodes.Unavailable, StatusCodes.Status503ServiceUnavailable)]
    [InlineData(GrantGuard.Escalation, StatusCodes.Status403Forbidden)]
    [InlineData(AuthErrorCodes.Rejected, StatusCodes.Status502BadGateway)]
    [InlineData(AuthErrorCodes.InvalidRequest, StatusCodes.Status400BadRequest)]
    [InlineData("PERMISSION_NOT_FOUND", StatusCodes.Status400BadRequest)]
    [InlineData("DUPLICATE_LOGIN", StatusCodes.Status409Conflict)]
    [InlineData("LAST_ADMIN", StatusCodes.Status409Conflict)]
    [InlineData("ROLE_IN_USE", StatusCodes.Status409Conflict)]
    public void StatusFor_MapsEachCode(string code, int status) =>
        ErrorResults.StatusFor(code).Should().Be(status);
}
