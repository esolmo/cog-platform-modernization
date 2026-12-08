using BettingService.Entities;
using BettingService.Models.Requests;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Tests.Services;

/// <summary>
/// Ticket writers (legacy BetMaker) answer players' calls and post their wagers, for any customer.
/// With Wagers.Read they review any customer's wagers and any agent's lists, but they are no
/// agents: they cancel nothing.
/// </summary>
public partial class WagerServiceTests
{
    private void SetTicketWriter(string loginName = "betmaker1") =>
        _principal.Set(loginName, CogUserType.Employee, CogRoles.TicketWriter);

    [Theory]
    [InlineData(1)]   // under agent 2
    [InlineData(3)]   // under the unrelated agent 9
    public async Task TicketWriter_PlacesWagersForAnyCustomer_AndIsRecordedAsPlacingThem(int customerId)
    {
        SetTicketWriter();

        var result = await _sut.CreateWagerAsync(Straight(customerId), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.CustomerId.Should().Be(customerId);
        result.Value.PlacedBy.Should().Be("betmaker1");
        (await _db.Wagers.AsNoTracking().SingleAsync()).PlacedBy.Should().Be("betmaker1");
        _ledger.Holds.Should().ContainSingle().Which.Customer.Should().Be(customerId.ToString());
    }

    [Fact]
    public async Task TicketWriter_StillMeetsTheCustomersRules()
    {
        SetTicketWriter();

        var suspended = await _sut.CreateWagerAsync(Straight(customerId: 2), CancellationToken.None);
        var unknown = await _sut.CreateWagerAsync(Straight(customerId: 404), CancellationToken.None);

        suspended.ErrorCode.Should().Be("CUSTOMER_INACTIVE");
        unknown.ErrorCode.Should().Be("NOT_FOUND");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task Customer_PlacingItsOwnWager_IsRecordedAsPlacingIt()
    {
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        var result = await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None);

        result.Value!.PlacedBy.Should().Be("cust1");
    }

    [Fact]
    public async Task TicketWriter_SeesTheCustomersWagers_AndAgentLists_ButCannotCancelThem()
    {
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        SetTicketWriter();

        (await _sut.GetWagerByIdAsync(placed.Id, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetWagersByCustomerAsync(3, WagerListFilter.All, 1, 25, CancellationToken.None)).Value!.Items.Should().ContainSingle();

        (await _sut.CancelWagerAsync(placed.Id, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _db.Wagers.AsNoTracking().SingleAsync()).Status.Should().Be(WagerStatus.Pending);
        _ledger.Released.Should().BeEmpty();
        // Wagers.Read: a ticket writer reviews any agent's wagers (legacy BetMaker's ticket lookup).
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).Value!.Items.Should().ContainSingle();
        (await _sut.GetGradedWagersAsync(9, null, 1, 25, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task WriterWithoutWagersRead_PlacesWagers_ButReadsNoAgentLists()
    {
        // An administrator may edit the TicketWriter role: rights follow its permissions.
        _principal.SetWithPermissions("writer", CogUserType.Employee, "PhoneDesk", [CogPermissions.WagersCreate]);

        (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
    }

    [Theory]
    [InlineData(CogUserType.Employee, CogRoles.Supervisor)]   // other staff take no wagers
    [InlineData(CogUserType.Employee, CogRoles.LinesManager)]
    [InlineData(CogUserType.Agent, CogRoles.TicketWriter)]    // the role only counts on a staff login
    [InlineData(CogUserType.Customer, CogRoles.TicketWriter)]
    public async Task OnlyStaffTicketWriters_PlaceWagersForOtherCustomers(CogUserType userType, string role)
    {
        _principal.Set("someone", userType, role);

        var result = await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None);

        result.ErrorCode.Should().Be("NOT_FOUND");
        _ledger.Holds.Should().BeEmpty();
    }
}
