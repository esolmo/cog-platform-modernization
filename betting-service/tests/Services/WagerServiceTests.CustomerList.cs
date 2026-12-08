using BettingService.Entities;
using BettingService.Models.Requests;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Tests.Services;

/// <summary>
/// A customer's wager list, as a player's My Bets reads it: the open (pending) wagers, and the
/// settled ones by the day they were graded (legacy AlICPlayerPending / AlDailyFigure).
/// </summary>
public partial class WagerServiceTests
{
    private static readonly DateTime Monday = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Places a wager for customer 1 and sets what grading or time would have.</summary>
    private async Task<int> PlaceForCustomer1(WagerStatus status, DateTime placedAt, DateTime? gradedAt = null)
    {
        var id = (await _sut.CreateWagerAsync(Straight(customerId: 1), CancellationToken.None)).Value!.Id;
        var wager = await _db.Wagers.SingleAsync(w => w.Id == id);
        wager.Status = status;
        wager.CreatedAt = placedAt;
        wager.GradedAt = gradedAt;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return id;
    }

    private async Task<List<int>> ListAsCustomer1(WagerListFilter filter)
    {
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);
        var result = await _sut.GetWagersByCustomerAsync(1, filter, 1, 100, CancellationToken.None);
        result.IsSuccess.Should().BeTrue(result.Error);
        return result.Value!.Items.Select(w => w.Id).ToList();
    }

    [Fact]
    public async Task OpenWagers_AreThePendingOnes_NewestPlacedFirst()
    {
        var older = await PlaceForCustomer1(WagerStatus.Pending, Monday.AddHours(1));
        var newer = await PlaceForCustomer1(WagerStatus.Pending, Monday.AddHours(5));
        await PlaceForCustomer1(WagerStatus.Won, Monday, Monday.AddHours(3));
        await PlaceForCustomer1(WagerStatus.Cancelled, Monday);

        (await ListAsCustomer1(new WagerListFilter(WagerListStatus.Open))).Should().Equal(newer, older);
    }

    [Fact]
    public async Task SettledWagers_AreTheGradedOnes_LatestGradedFirst_WithoutCancelledOrPending()
    {
        var won = await PlaceForCustomer1(WagerStatus.Won, Monday, Monday.AddHours(2));
        var lost = await PlaceForCustomer1(WagerStatus.Lost, Monday, Monday.AddHours(6));
        var push = await PlaceForCustomer1(WagerStatus.Push, Monday, Monday.AddHours(4));
        var noAction = await PlaceForCustomer1(WagerStatus.NoAction, Monday, Monday.AddHours(1));
        await PlaceForCustomer1(WagerStatus.Cancelled, Monday);
        await PlaceForCustomer1(WagerStatus.Pending, Monday);

        (await ListAsCustomer1(new WagerListFilter(WagerListStatus.Settled))).Should().Equal(lost, push, won, noAction);
    }

    [Fact]
    public async Task SettledWagers_AreDatedByWhenTheyWereGraded_FromInclusive_ToExclusive()
    {
        // Placed the week before, graded this week: it counts this week, as the daily figure does.
        var placedEarlierGradedMonday = await PlaceForCustomer1(WagerStatus.Won, Monday.AddDays(-3), Monday);
        var gradedSunday = await PlaceForCustomer1(WagerStatus.Lost, Monday.AddDays(6), Monday.AddDays(6).AddHours(23));
        await PlaceForCustomer1(WagerStatus.Lost, Monday, Monday.AddDays(7));
        await PlaceForCustomer1(WagerStatus.Won, Monday, Monday.AddTicks(-1));

        var week = new WagerListFilter(WagerListStatus.Settled, new DateTimeOffset(Monday), new DateTimeOffset(Monday.AddDays(7)));

        (await ListAsCustomer1(week)).Should().Equal(gradedSunday, placedEarlierGradedMonday);
    }

    [Fact]
    public async Task OpenWagers_AndTheWholeList_AreDatedByWhenTheyWerePlaced()
    {
        var mondayOpen = await PlaceForCustomer1(WagerStatus.Pending, Monday.AddHours(9));
        var mondayCancelled = await PlaceForCustomer1(WagerStatus.Cancelled, Monday.AddHours(10));
        await PlaceForCustomer1(WagerStatus.Pending, Monday.AddDays(1));
        await PlaceForCustomer1(WagerStatus.Won, Monday.AddDays(-1), Monday.AddHours(8));

        // An offset in the query is the same instant in UTC: 19:00 on Sunday at -05:00 is Monday 00:00 UTC.
        var from = new DateTimeOffset(2026, 12, 6, 19, 0, 0, TimeSpan.FromHours(-5));
        var to = from.AddDays(1);

        (await ListAsCustomer1(new WagerListFilter(WagerListStatus.Open, from, to))).Should().Equal(mondayOpen);
        (await ListAsCustomer1(new WagerListFilter(null, from, to))).Should().Equal(mondayCancelled, mondayOpen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task APeriodThatEndsBeforeItStarts_IsRefused(int days)
    {
        var filter = new WagerListFilter(WagerListStatus.Settled, new DateTimeOffset(Monday), new DateTimeOffset(Monday.AddDays(days)));
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        var result = await _sut.GetWagersByCustomerAsync(1, filter, 1, 25, CancellationToken.None);

        result.ErrorCode.Should().Be("VALIDATION");
        result.Error.Should().Be("'to' must be after 'from'.");
    }

    [Fact]
    public void AFilterWithOnlyOneEnd_OrNone_CanBeApplied()
    {
        WagerListFilter.All.Problem.Should().BeNull();
        new WagerListFilter(From: new DateTimeOffset(Monday)).Problem.Should().BeNull();
        new WagerListFilter(To: new DateTimeOffset(Monday)).Problem.Should().BeNull();
    }

    [Fact]
    public async Task WagerTimes_ComeBackAsUtc_EvenWhenTheStoreKeepsNoKind()
    {
        // SQL Server hands datetime2 back unspecified; the response must still say UTC.
        await PlaceForCustomer1(WagerStatus.Won,
            DateTime.SpecifyKind(Monday.AddHours(1), DateTimeKind.Unspecified),
            DateTime.SpecifyKind(Monday.AddHours(4), DateTimeKind.Unspecified));
        await PlaceForCustomer1(WagerStatus.Pending, DateTime.SpecifyKind(Monday, DateTimeKind.Unspecified));
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        var wagers = (await _sut.GetWagersByCustomerAsync(1, WagerListFilter.All, 1, 25, CancellationToken.None)).Value!.Items;

        var won = wagers.Single(w => w.Status == WagerStatus.Won);
        won.CreatedAt.Should().Be(Monday.AddHours(1)).And.BeIn(DateTimeKind.Utc);
        won.GradedAt!.Value.Should().Be(Monday.AddHours(4)).And.BeIn(DateTimeKind.Utc);
        wagers.Single(w => w.Status == WagerStatus.Pending).GradedAt.Should().BeNull();
    }

    [Fact]
    public async Task AnotherCustomersFilteredList_IsStillNotFound()
    {
        await PlaceForCustomer1(WagerStatus.Won, Monday, Monday);
        _principal.Set("cust3", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 3);

        (await _sut.GetWagersByCustomerAsync(1, new WagerListFilter(WagerListStatus.Settled), 1, 25, CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");
    }
}
