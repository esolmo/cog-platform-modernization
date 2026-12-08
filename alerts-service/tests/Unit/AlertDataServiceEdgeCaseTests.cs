using AlertsService.Data;
using AlertsService.Entities;
using AlertsService.Models;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlertsService.Tests.Unit;

/// <summary>Filters, mapping, VIP marking and VIP settings beyond the happy path (in-memory provider).</summary>
public class AlertDataServiceEdgeCaseTests : IDisposable
{
    private const int Agent = 10;
    private readonly AlertsDbContext _db;
    private readonly AlertDataService _sut;
    private int _wager;

    public AlertDataServiceEdgeCaseTests()
    {
        _db = new AlertsDbContext(new DbContextOptionsBuilder<AlertsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new AlertDataService(_db, NullLogger<AlertDataService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private AlertTicket Ticket(int agentId = Agent, AlertType type = AlertType.Straight, params string[] sportKeys)
    {
        var n = ++_wager;
        return new AlertTicket
        {
            WagerNumber = n, AgentId = agentId, CustomerId = 100 + n, CustomerLoginName = $"cust{n}",
            InetWagerNumber = $"INET-{n}", AlertType = type, WagerType = WagerType.Straight, Amount = 50m,
            Description = $"Wager {n}", InsertedAt = DateTime.UtcNow.AddSeconds(n), ExpiresAt = DateTime.UtcNow.AddHours(1),
            Details = sportKeys.Select(k => new AlertDetail { Description = $"Leg {k}", SportKey = k }).ToList(),
        };
    }

    private Task<IReadOnlyList<AlertTicketDto>> Get(
        string types = "", string sports = "", bool sharp = true, bool square = true, int agentId = Agent) =>
        _sut.GetActionAlertsAsync(new AlertFilterRequest(agentId, 0, types, sharp, square, sports, 0, null));

    private async Task Seed(params AlertTicket[] tickets)
    {
        _db.AlertTickets.AddRange(tickets);
        await _db.SaveChangesAsync();
    }

    // ─── Filters ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task TypesFilter_ShowsOnlyTheListedTypes()
    {
        await Seed(Ticket(type: AlertType.Straight), Ticket(type: AlertType.Parlay), Ticket(type: AlertType.Action));

        (await Get(types: "2,13")).Select(t => t.WagerNumber).Should().BeEquivalentTo([2, 3]);
    }

    [Fact]
    public async Task TypesFilter_WithNoUsableCode_ShowsEveryType()
    {
        await Seed(Ticket(type: AlertType.Straight), Ticket(type: AlertType.Parlay));

        (await Get(types: "abc,0")).Should().HaveCount(2);
    }

    [Fact]
    public async Task SportsFilter_HidesATicketWithAnyLegInAnExcludedSport_CaseInsensitively()
    {
        await Seed(
            Ticket(sportKeys: ["NFLGAME1H"]),
            Ticket(sportKeys: ["NBAGAMEGAME", "nflgame1h"]),
            Ticket(sportKeys: ["NBAGAMEGAME"]),
            Ticket());

        var shown = await Get(sports: "NFL_GAME_1H");

        shown.Select(t => t.WagerNumber).Should().BeEquivalentTo([3, 4]);
    }

    [Fact]
    public async Task SportsFilter_ThatParsesToNothing_HidesNothing()
    {
        await Seed(Ticket(sportKeys: ["NFLGAME1H"]));

        (await Get(sports: "NFL_GAME")).Should().HaveCount(1);
    }

    [Fact]
    public async Task ShowSquareOff_HidesSquareAction()
    {
        var square = Ticket();
        square.IsSquareAction = true;
        await Seed(square, Ticket());

        (await Get(square: false)).Single().WagerNumber.Should().Be(2);
    }

    [Fact]
    public async Task Results_AreNewestFirst_AndCappedAt200()
    {
        await Seed(Enumerable.Range(0, 205).Select(_ => Ticket()).ToArray());

        var shown = await Get();

        shown.Should().HaveCount(200);
        shown[0].WagerNumber.Should().Be(205);
        shown.Select(t => t.InsertedAt).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task Tickets_CarryTheirAttributesAndLegs()
    {
        var ticket = Ticket(sportKeys: ["NBAGAMEGAME"]);
        ticket.Attributes.Add(new AlertAttribute { Name = "Line", Value = "-110" });
        ticket.Details.Single().Attributes.Add(new AlertDetailAttribute { Name = "Team", Value = "Lakers" });
        await Seed(ticket);

        var shown = (await Get()).Single();

        shown.WagerType.Should().Be("Straight");
        shown.Attributes.Should().Equal(new AttributeDto("Line", "-110"));
        var leg = shown.Details.Single();
        leg.Description.Should().Be("Leg NBAGAMEGAME");
        leg.SportKey.Should().Be("NBAGAMEGAME");
        leg.Attributes.Should().Equal(new AttributeDto("Team", "Lakers"));
    }

    // ─── Creating alerts ─────────────────────────────────────────────────────

    private static CreateAlertRequest Create(int customerId, DateTime expiresAt) =>
        new(1, Agent, customerId, "vipcust", "INET-1", (int)WagerType.Parlay, (int)AlertType.Parlay, 75m, "d", expiresAt);

    [Fact]
    public async Task CreateAlert_ForACustomerOnTheAgentsVipList_IsAVipAlert()
    {
        await _sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent, [new VipCustomerRequest(55, "vipcust")], "desk@example.com"));

        var created = await _sut.CreateAlertAsync(Create(55, DateTime.UtcNow.AddHours(1)));

        created.IsVipAlert.Should().BeTrue();
        created.WagerType.Should().Be("Parlay");
        (await _db.AlertTickets.SingleAsync()).VipAgentId.Should().Be(Agent);
    }

    [Fact]
    public async Task CreateAlert_ForACustomerOnlyOnAnotherAgentsVipList_IsNotVip()
    {
        await _sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent + 1, [new VipCustomerRequest(55, "vipcust")], null));

        var created = await _sut.CreateAlertAsync(Create(55, DateTime.UtcNow.AddHours(1)));

        created.IsVipAlert.Should().BeFalse();
        (await _db.AlertTickets.SingleAsync()).VipAgentId.Should().Be(0);
    }

    [Fact]
    public async Task CreateAlert_StoresExpiryInUtc()
    {
        var withOffset = new DateTimeOffset(2030, 1, 1, 12, 0, 0, TimeSpan.FromHours(2)).LocalDateTime;
        var unspecified = new DateTime(2030, 1, 1, 12, 0, 0, DateTimeKind.Unspecified);

        await _sut.CreateAlertAsync(Create(1, withOffset));
        await _sut.CreateAlertAsync(Create(2, unspecified));

        var expiries = await _db.AlertTickets.OrderBy(t => t.CustomerId).Select(t => t.ExpiresAt).ToListAsync();
        expiries[0].Should().Be(new DateTime(2030, 1, 1, 10, 0, 0));
        expiries[1].Should().Be(new DateTime(2030, 1, 1, 12, 0, 0));
    }

    // ─── Dismissing ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Dismiss_RemovesTheAlert_AndAnUnknownIdIsFalse()
    {
        var ticket = Ticket(agentId: 7);
        await Seed(ticket);

        (await _sut.GetAlertAgentIdAsync(ticket.Id)).Should().Be(7);
        (await _sut.DismissAlertAsync(ticket.Id)).Should().BeTrue();
        (await _sut.DismissAlertAsync(ticket.Id)).Should().BeFalse();
        (await _sut.GetAlertAgentIdAsync(ticket.Id)).Should().BeNull();
    }

    // ─── VIP settings ────────────────────────────────────────────────────────

    [Fact]
    public async Task UpdateVip_KeepsEachCustomerOnce_TrimsTheEmail_AndListsByLogin()
    {
        await _sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent,
            [new VipCustomerRequest(2, "zed"), new VipCustomerRequest(1, "amy"), new VipCustomerRequest(2, "zed")],
            "  desk@example.com "));

        var settings = await _sut.GetVipSettingsAsync(Agent);

        settings.Email.Should().Be("desk@example.com");
        settings.Customers.Select(c => c.LoginName).Should().Equal("amy", "zed");
        (await _sut.GetAgentEmailAsync(Agent)).Should().Be("desk@example.com");
    }

    [Fact]
    public async Task UpdateVip_WithNoEmail_TurnsEmailsOff()
    {
        await _sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent, [], "desk@example.com"));
        await _sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent, [], null));

        (await _sut.GetAgentEmailAsync(Agent)).Should().BeEmpty();
        (await _sut.GetVipSettingsAsync(Agent)).Customers.Should().BeEmpty();
    }

    private sealed class FailingSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default) =>
            throw new DbUpdateException("disk full", new InvalidOperationException("disk full"));
    }

    [Fact]
    public async Task UpdateVip_ADatabaseErrorOtherThanARace_IsNotRetried()
    {
        await using var failing = new AlertsDbContext(new DbContextOptionsBuilder<AlertsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).AddInterceptors(new FailingSave()).Options);
        var sut = new AlertDataService(failing, NullLogger<AlertDataService>.Instance);

        var act = () => sut.UpdateVipSettingsAsync(new UpdateVipRequest(Agent, [], null));

        await act.Should().ThrowAsync<DbUpdateException>().WithMessage("disk full");
    }
}
