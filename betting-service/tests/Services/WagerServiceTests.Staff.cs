using BettingService.Entities;
using BettingService.Models.Requests;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Tests.Services;

/// <summary>
/// Staff (Employee) logins other than ticket writers, by the permissions auth-service gives their
/// role: Wagers.Read reviews any wager (Supervisor, ReadOnly, AgentManager, LinesMaker),
/// Wagers.Cancel cancels any pending wager (SuperAdmin; legacy "Delete Wagers").
/// </summary>
public partial class WagerServiceTests
{
    [Theory]
    [InlineData(CogRoles.Supervisor)]
    [InlineData(CogRoles.ReadOnly)]
    [InlineData(CogRoles.AgentManager)]
    [InlineData(CogRoles.LinesMaker)]
    public async Task WagerViewers_SeeEveryWager_ButPlaceAndCancelNone(string role)
    {
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        _principal.Set("staff", CogUserType.Employee, role);

        (await _sut.GetWagerByIdAsync(placed.Id, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetWagersByCustomerAsync(3, WagerListFilter.All, 1, 25, CancellationToken.None)).Value!.Items.Should().ContainSingle();
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).Value!.Items.Should().ContainSingle();

        (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.CancelWagerAsync(placed.Id, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _db.Wagers.AsNoTracking().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task WagerViewers_ReadEveryGradedWager_WithoutNamingAnAgent()
    {
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        var wager = await _db.Wagers.SingleAsync(w => w.Id == placed.Id);
        wager.Status = WagerStatus.Won;
        wager.GradedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        _principal.Set("readonly1", CogUserType.Employee, CogRoles.ReadOnly);

        (await _sut.GetGradedWagersAsync(null, null, 1, 25, CancellationToken.None)).Value!.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task SuperAdmin_CancelsAnyPendingWager()
    {
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        _principal.Set("superadmin1", CogUserType.Employee, CogRoles.SuperAdmin);

        (await _sut.CancelWagerAsync(placed.Id, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _db.Wagers.AsNoTracking().SingleAsync()).Status.Should().Be(WagerStatus.Cancelled);
    }

    [Theory]
    [InlineData(CogRoles.Cashier)]        // no wager permission
    [InlineData(CogRoles.MasterAgent)]    // an agent role on a staff login: no staff rights, no agent
    public async Task StaffWithoutWagerRights_SeeNoWager(string role)
    {
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        _principal.Set("staff", CogUserType.Employee, role);

        (await _sut.GetWagerByIdAsync(placed.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetPendingWagersByAgentAsync(9, 1, 25, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.GetGradedWagersAsync(null, null, 1, 25, CancellationToken.None)).Value!.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task AgentPermissions_DoNotWidenAnAgentsView()
    {
        // agent 2's token carries Wagers.Read and Wagers.Cancel, for its own tree only.
        var placed = (await _sut.CreateWagerAsync(Straight(customerId: 3), CancellationToken.None)).Value!;
        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);

        (await _sut.GetWagerByIdAsync(placed.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.CancelWagerAsync(placed.Id, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }
}
