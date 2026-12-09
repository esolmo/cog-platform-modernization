using System.Net;
using System.Text.Json;
using AccountsService.Common;
using AccountsService.Controllers;
using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Responses;
using AccountsService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Agents: master 1 → agent 2 → agent 3; unrelated agent 9.
/// Players: amy (11) and bob (12) under agent 2, cal (13) under agent 3, zed (19) under agent 9.
/// </summary>
public sealed class IpReportServiceTests : IDisposable
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime T = Now.UtcDateTime;

    private readonly AccountsDbContext _db;
    private readonly ILoginHistoryClient _history = Substitute.For<ILoginHistoryClient>();
    private readonly IpReportService _sut;

    public IpReportServiceTests()
    {
        _db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new IpReportService(_db, _history, new FixedClock(Now), NullLogger<IpReportService>.Instance);
        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master01", AgentType = AgentType.Master, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent02", AgentType = AgentType.Agent, ParentAgentId = 1, CreatedBy = "seed" },
            new Agent { Id = 3, LoginName = "agent03", AgentType = AgentType.Agent, ParentAgentId = 2, CreatedBy = "seed" },
            new Agent { Id = 9, LoginName = "agent09", AgentType = AgentType.Agent, CreatedBy = "seed" });
        _db.Customers.AddRange(
            new Customer { Id = 11, LoginName = "amy", AgentId = 2, CreatedBy = "seed" },
            new Customer { Id = 12, LoginName = "bob", AgentId = 2, CreatedBy = "seed" },
            new Customer { Id = 13, LoginName = "cal", AgentId = 3, CreatedBy = "seed" },
            new Customer { Id = 19, LoginName = "zed", AgentId = 9, CreatedBy = "seed" });
        _db.SaveChanges();
        _history.GetCustomerLoginIpsAsync(default!, default, default).ReturnsForAnyArgs(Result<IReadOnlyList<CustomerLoginIp>>.Success([
            new CustomerLoginIp(11, "10.0.0.1", 3, T.AddDays(-5), T.AddHours(-1)),
            new CustomerLoginIp(13, "10.0.0.1", 1, T.AddDays(-2), T.AddDays(-2)),
            new CustomerLoginIp(11, "10.0.0.2", 1, T.AddDays(-1), T.AddDays(-1)),
            new CustomerLoginIp(12, "10.0.0.3", 2, T.AddDays(-3), T.AddHours(-2)),
            new CustomerLoginIp(13, "10.0.0.3", 1, T.AddDays(-1), T.AddDays(-1)),
            new CustomerLoginIp(11, "10.0.0.3", 1, T.AddDays(-4), T.AddDays(-4)),
            new CustomerLoginIp(19, "10.0.0.1", 9, T.AddDays(-1), T.AddDays(-1)),   // not asked for; ignored if returned
        ]));
    }

    public void Dispose() => _db.Dispose();

    private static IEnumerable<(string Ip, string[] Players)> Shape(IpReportResponse report) =>
        report.Addresses.Select(a => (a.IpAddress, a.Players.Select(p => p.LoginName).ToArray()));

    [Fact]
    public async Task Matches_AreTheAddressesTwoOrMorePlayersShared_MostPlayersFirst()
    {
        var result = await _sut.GetIpReportAsync(1, new IpReportQuery(7), default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var report = result.Value!;
        report.Days.Should().Be(7);
        report.Since.Should().Be(Now.AddDays(-7));
        Shape(report).Should().BeEquivalentTo(new[]
        {
            ("10.0.0.3", new[] { "amy", "bob", "cal" }),
            ("10.0.0.1", new[] { "amy", "cal" }),
        }, o => o.WithStrictOrdering());
        var shared = report.Addresses[1];
        shared.FirstAt.Should().Be(T.AddDays(-5));
        shared.LastAt.Should().Be(T.AddHours(-1));
        shared.Players[0].Should().Be(new IpPlayer(11, "amy", 2, "agent02", 3, T.AddDays(-5), T.AddHours(-1)));
        shared.Players[1].AgentLoginName.Should().Be("agent03");
        await _history.Received(1).GetCustomerLoginIpsAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.OrderBy(i => i).SequenceEqual(new[] { 11, 12, 13 })), Now.AddDays(-7), default);
    }

    [Fact]
    public async Task ForAPlayer_ListsEveryAddressItUsed_WithWhoElseUsedIt()
    {
        var report = (await _sut.GetIpReportAsync(1, new IpReportQuery(28, CustomerId: 11), default)).Value!;

        Shape(report).Should().BeEquivalentTo(new[]
        {
            ("10.0.0.3", new[] { "amy", "bob", "cal" }),
            ("10.0.0.1", new[] { "amy", "cal" }),
            ("10.0.0.2", new[] { "amy" }),
        }, o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task ForAnAddress_ListsThePlayersOnIt()
    {
        var report = (await _sut.GetIpReportAsync(1, new IpReportQuery(2, IpAddress: " 10.0.0.2 "), default)).Value!;

        Shape(report).Should().BeEquivalentTo(new[] { ("10.0.0.2", new[] { "amy" }) });
        (await _sut.GetIpReportAsync(1, new IpReportQuery(2, IpAddress: "192.0.2.1"), default)).Value!.Addresses.Should().BeEmpty();
    }

    [Fact]
    public async Task ASubAgentSeesOnlyItsOwnPlayers()
    {
        var report = (await _sut.GetIpReportAsync(3, new IpReportQuery(7, CustomerId: 13), default)).Value!;

        report.Addresses.SelectMany(a => a.Players).Select(p => p.LoginName).Distinct().Should().Equal("cal");
    }

    [Fact]
    public async Task RefusesBadQueries_UnknownAgents_PlayersElsewhere_AndPassesOnAnOutage()
    {
        (await _sut.GetIpReportAsync(1, new IpReportQuery(0), default)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _sut.GetIpReportAsync(1, new IpReportQuery(29), default)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _sut.GetIpReportAsync(1, new IpReportQuery(7, 11, "10.0.0.1"), default)).Error.Should().Be("Search for a player or an address, not both.");
        (await _sut.GetIpReportAsync(404, new IpReportQuery(7), default)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetIpReportAsync(2, new IpReportQuery(7, CustomerId: 19), default)).ErrorCode.Should().Be("NOT_FOUND");

        _history.GetCustomerLoginIpsAsync(default!, default, default).ReturnsForAnyArgs(
            Result<IReadOnlyList<CustomerLoginIp>>.Failure("Sign-in history is unavailable; try again shortly.", "AUTH_UNAVAILABLE"));
        (await _sut.GetIpReportAsync(1, new IpReportQuery(7), default)).ErrorCode.Should().Be("AUTH_UNAVAILABLE");
    }
}

public class LoginHistoryClientTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        public List<string> Bodies { get; } = [];
        public List<string> Paths { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.AbsolutePath);
            Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            return Respond(request);
        }
    }

    private readonly StubHandler _handler = new();
    private readonly LoginHistoryClient _sut;

    public LoginHistoryClientTests()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(ServiceClientNames.AuthService).Returns(_ => new HttpClient(_handler) { BaseAddress = new Uri("http://auth.test") });
        _sut = new LoginHistoryClient(factory, NullLogger<LoginHistoryClient>.Instance);
    }

    [Fact]
    public async Task AsksAuthServiceInBatches_AndJoinsTheAnswers()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""[{"customerId":11,"ipAddress":"10.0.0.1","logins":2,"firstAt":"2026-12-08T10:00:00Z","lastAt":"2026-12-09T10:00:00Z"}]""",
                System.Text.Encoding.UTF8, "application/json"),
        };
        var since = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);

        var result = await _sut.GetCustomerLoginIpsAsync(Enumerable.Range(1, LoginHistoryClient.BatchSize + 1).ToList(), since, default);

        result.Value.Should().HaveCount(2);
        result.Value![0].Should().Be(new CustomerLoginIp(11, "10.0.0.1", 2,
            new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc)));
        _handler.Paths.Should().AllBe("/api/login-history/customer-ips");
        using var second = JsonDocument.Parse(_handler.Bodies[1]);
        second.RootElement.GetProperty("customerIds").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(LoginHistoryClient.BatchSize + 1);
        second.RootElement.GetProperty("since").GetDateTimeOffset().Should().Be(since);
    }

    [Fact]
    public async Task ARefusalOrAnOutageIsUnavailable()
    {
        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        (await _sut.GetCustomerLoginIpsAsync([1], DateTimeOffset.UnixEpoch, default)).ErrorCode.Should().Be("AUTH_UNAVAILABLE");

        _handler.Respond = _ => throw new HttpRequestException("connection refused");
        (await _sut.GetCustomerLoginIpsAsync([1], DateTimeOffset.UnixEpoch, default)).ErrorCode.Should().Be("AUTH_UNAVAILABLE");

        _handler.Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json", System.Text.Encoding.UTF8, "application/json") };
        (await _sut.GetCustomerLoginIpsAsync([1], DateTimeOffset.UnixEpoch, default)).ErrorCode.Should().Be("AUTH_UNAVAILABLE");
    }

    [Fact]
    public async Task NoCustomers_NoCall()
    {
        (await _sut.GetCustomerLoginIpsAsync([], DateTimeOffset.UnixEpoch, default)).Value.Should().BeEmpty();
        _handler.Paths.Should().BeEmpty();
    }
}

public class IpReportControllerTests
{
    private readonly IIpReportService _reports = Substitute.For<IIpReportService>();
    private readonly IAccountAccessService _access = Substitute.For<IAccountAccessService>();

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("AUTH_UNAVAILABLE", 503)]
    [InlineData("INVALID_REQUEST", 400)]
    public async Task MapsTheOutcome(string? errorCode, int status)
    {
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 2, Arg.Any<CancellationToken>()).Returns(true);
        _reports.GetIpReportAsync(2, new IpReportQuery(14, 11, null), default).Returns(errorCode is null
            ? Result<IpReportResponse>.Success(new IpReportResponse(14, DateTimeOffset.UnixEpoch, []))
            : Result<IpReportResponse>.Failure("no", errorCode));
        var sut = new IpReportController(_reports, _access).On(ControllerCallers.Agent);

        (await sut.GetIpReport(2, 14, 11)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task RefusesAnAgentOutsideTheCallersTree()
    {
        var sut = new IpReportController(_reports, _access).On(ControllerCallers.Agent);

        (await sut.GetIpReport(9)).StatusOf().Should().Be(403);
        await _reports.DidNotReceiveWithAnyArgs().GetIpReportAsync(default, default!, default);
    }
}
