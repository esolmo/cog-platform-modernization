using System.Security.Claims;
using AuthService.Configuration;
using AuthService.Controllers;
using AuthService.Data;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using AuthService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace AuthService.Tests.Unit;

public sealed class LoginHistoryTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly LoginHistory _sut;

    public LoginHistoryTests() => _sut = new LoginHistory(_db, NullLogger<LoginHistory>.Instance);

    public void Dispose() => _db.Dispose();

    private void Login(UserType type, int? domainId, string ip, DateTime at) =>
        _db.LoginRecords.Add(new LoginRecord { UserId = 1, UserType = type, DomainEntityId = domainId, IpAddress = ip, LoggedInAt = at });

    [Fact]
    public async Task GroupsTheCustomersSignInsPerAddress_SinceTheMoment()
    {
        Login(UserType.Customer, 11, "10.0.0.1", Now.AddDays(-1));
        Login(UserType.Customer, 11, "10.0.0.1", Now.AddHours(-1));
        Login(UserType.Customer, 11, "10.0.0.2", Now.AddHours(-2));
        Login(UserType.Customer, 12, "10.0.0.1", Now.AddHours(-3));
        Login(UserType.Customer, 11, "10.0.0.9", Now.AddDays(-30));   // too old
        Login(UserType.Customer, 13, "10.0.0.1", Now.AddHours(-1));   // not asked about
        Login(UserType.Agent, 11, "10.0.0.1", Now.AddHours(-1));      // an agent with the same id
        await _db.SaveChangesAsync();

        var rows = await _sut.GetCustomerLoginIpsAsync(new CustomerLoginIpsRequest([11, 12, 11], new DateTimeOffset(Now.AddDays(-7))), default);

        rows.OrderBy(r => r.CustomerId).ThenBy(r => r.IpAddress).Should().Equal(
            new CustomerLoginIpResponse(11, "10.0.0.1", 2, Now.AddDays(-1), Now.AddHours(-1)),
            new CustomerLoginIpResponse(11, "10.0.0.2", 1, Now.AddHours(-2), Now.AddHours(-2)),
            new CustomerLoginIpResponse(12, "10.0.0.1", 1, Now.AddHours(-3), Now.AddHours(-3)));
    }

    [Theory]
    [InlineData("10.1.2.3", "10.1.2.3")]
    [InlineData(" ::ffff:192.168.0.7 ", "192.168.0.7")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("not-an-ip", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeIp_KeepsOnlyAddresses_AndUnmapsIPv4(string? input, string? expected) =>
        LoginHistory.NormalizeIp(input).Should().Be(expected);

    private static LoginHistoryController Controller(ILoginHistory history) =>
        new(history, Options.Create(new LoginHistoryOptions()));

    [Fact]
    public async Task Controller_AnswersOnlyTheReaderServices_AndRefusesTooManyCustomers()
    {
        var history = Substitute.For<ILoginHistory>();
        var request = new CustomerLoginIpsRequest([11], DateTimeOffset.UnixEpoch);
        history.GetCustomerLoginIpsAsync(request, default).Returns([new CustomerLoginIpResponse(11, "10.0.0.1", 1, Now, Now)]);

        var asService = await Controller(history).On(Callers.Service("AccountsService")).GetCustomerLoginIps(request, default);
        asService.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeAssignableTo<IReadOnlyList<CustomerLoginIpResponse>>()
            .Which.Should().ContainSingle();
        (await Controller(history).On(Callers.Admin).GetCustomerLoginIps(request, default)).Should().BeOfType<ForbidResult>();
        (await Controller(history).On(Callers.Service("CasinoService")).GetCustomerLoginIps(request, default)).Should().BeOfType<ForbidResult>();
        (await Controller(history).On(Callers.Service("AccountsService")).GetCustomerLoginIps(new CustomerLoginIpsRequest(null!, DateTimeOffset.UnixEpoch), default))
            .Should().BeOfType<BadRequestObjectResult>();
        var tooMany = new CustomerLoginIpsRequest(Enumerable.Range(1, LoginHistory.MaxCustomers + 1).ToList(), DateTimeOffset.UnixEpoch);
        Callers.StatusOf(await Controller(history).On(Callers.Service("AccountsService")).GetCustomerLoginIps(tooMany, default)).Should().Be(400);
    }
}
