using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Tests.Services;

/// <summary>
/// Teasers per customer (legacy <c>CustTeaser</c>). Teasers: 1 "A base" and 2 "B base" in the base
/// offering, 3 "C special" not, 4 "D suspended" in the base offering but suspended.
/// </summary>
public partial class TeaserServiceTests
{
    private async Task SeedCustomerTeasersAsync()
    {
        TeaserSpec Teaser(int id, string name, bool baseOffering = true, bool suspended = false) => new()
        {
            Id = id, Name = name, MinPicks = 2, MaxPicks = 2, IsBaseOffering = baseOffering, IsSuspended = suspended,
            SportRules = [new TeaserSportRule { SportTypeId = 1, ItemType = WagerItemType.Spread, Points = 6m }],
            PayCard = [new TeaserPayCardEntry { LegsPicked = 2, LegsWon = 2, Price = -110m }]
        };
        _db.TeaserSpecs.AddRange(Teaser(1, "A base"), Teaser(2, "B base"), Teaser(3, "C special", baseOffering: false),
            Teaser(4, "D suspended", suspended: true));
        await _db.SaveChangesAsync();
    }

    private void AsAgent(int agentId) => _principal.Set($"agent{agentId}", CogUserType.Agent, CogRoles.Agent, agentId);

    private void AsCustomer(int customerId) =>
        _principal.Set($"cust{customerId}", CogUserType.Customer, CogRoles.CustomerWeb, customerId);

    private static SetCustomerTeasersRequest List(params int[] ids) => new() { TeaserIds = [.. ids] };

    [Fact]
    public async Task CustomerWithoutAList_IsOfferedTheBaseOffering_LessSuspendedTeasers()
    {
        await SeedCustomerTeasersAsync();

        var teasers = (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).Value!;

        teasers.HasOwnList.Should().BeFalse();
        teasers.ListedTeaserIds.Should().BeEmpty();
        teasers.Offered.Select(t => t.Name).Should().Equal("A base", "B base");
    }

    [Fact]
    public async Task CustomersAgent_GivesItsOwnList_WhichReplacesTheBaseOffering()
    {
        await SeedCustomerTeasersAsync();
        AsAgent(1);   // the master agent above the customer's agent

        var set = await _sut.SetCustomerTeasersAsync(1, List(3, 1, 4), CancellationToken.None);

        set.IsSuccess.Should().BeTrue(set.Error);
        set.Value!.HasOwnList.Should().BeTrue();
        set.Value.ListedTeaserIds.Should().Equal(1, 3, 4);
        set.Value.Offered.Select(t => t.Name).Should().Equal(["A base", "C special"], "a suspended teaser is never offered");
        var stored = await _db.CustomerTeaserLists.SingleAsync();
        stored.UpdatedBy.Should().Be("agent1");

        // Changing it keeps one list and replaces its teasers.
        (await _sut.SetCustomerTeasersAsync(1, List(2), CancellationToken.None)).Value!.ListedTeaserIds.Should().Equal(2);
        (await _db.CustomerTeasers.Select(t => t.TeaserSpecId).ToListAsync()).Should().Equal(2);
    }

    [Fact]
    public async Task AnEmptyList_OffersNoTeasers_AndClearingIt_RestoresTheBaseOffering()
    {
        await SeedCustomerTeasersAsync();

        (await _sut.SetCustomerTeasersAsync(1, List(), CancellationToken.None)).Value!.Offered.Should().BeEmpty();
        (await _db.TeaserSpecs.CountAsync(t => _db.OfferedTo(1).Contains(t))).Should().Be(0);

        var cleared = (await _sut.ClearCustomerTeasersAsync(1, CancellationToken.None)).Value!;
        cleared.HasOwnList.Should().BeFalse();
        cleared.Offered.Select(t => t.Id).Should().Equal(1, 2);
        (await _db.CustomerTeaserLists.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AnotherCustomersList_DoesNotChangeWhatACustomerIsOffered()
    {
        await SeedCustomerTeasersAsync();
        await _sut.SetCustomerTeasersAsync(3, List(3), CancellationToken.None);

        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).Value!.Offered.Select(t => t.Id).Should().Equal(1, 2);
    }

    [Fact]
    public async Task ACustomer_SeesItsOwnTeasers_ButCannotChangeThem()
    {
        await SeedCustomerTeasersAsync();
        AsCustomer(1);

        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.SetCustomerTeasersAsync(1, List(3), CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.ClearCustomerTeasersAsync(1, CancellationToken.None)).ErrorCode.Should().Be("FORBIDDEN");
        (await _sut.GetCustomerTeasersAsync(3, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _db.CustomerTeaserLists.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ACustomerListingTeasers_SeesOnlyThoseOfferedToIt()
    {
        await SeedCustomerTeasersAsync();
        await _sut.SetCustomerTeasersAsync(1, List(3), CancellationToken.None);

        AsCustomer(1);
        (await _sut.GetTeasersAsync(includeSuspended: false, CancellationToken.None)).Select(t => t.Name).Should().Equal("C special");
        AsAgent(2);
        (await _sut.GetTeasersAsync(includeSuspended: false, CancellationToken.None)).Select(t => t.Name)
            .Should().Equal("A base", "B base", "C special");
    }

    [Fact]
    public async Task AnAgentOutsideTheCustomersTree_GetsNotFound()
    {
        await SeedCustomerTeasersAsync();
        AsAgent(9);

        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.SetCustomerTeasersAsync(1, List(3), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.ClearCustomerTeasersAsync(1, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _db.CustomerTeaserLists.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AnEmployeeWithoutAdmin_CannotSeeACustomersTeasers()
    {
        await SeedCustomerTeasersAsync();
        _principal.Set("lines", CogUserType.Employee, CogRoles.LinesManager);

        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task UnknownCustomerOrTeaser_IsRefused()
    {
        await SeedCustomerTeasersAsync();

        (await _sut.GetCustomerTeasersAsync(42, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        var unknownTeaser = await _sut.SetCustomerTeasersAsync(1, List(1, 77), CancellationToken.None);
        unknownTeaser.ErrorCode.Should().Be("UNKNOWN_TEASER");
        unknownTeaser.Error.Should().Contain("77");
        (await _db.CustomerTeaserLists.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task AccountsUnavailable_IsReported_NotGuessed()
    {
        await SeedCustomerTeasersAsync();
        _directory.Available = false;

        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
        (await _sut.SetCustomerTeasersAsync(1, List(3), CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }

    [Fact]
    public async Task BaseOffering_CanBeChanged_AndIsSetAtCreation()
    {
        await SeedCustomerTeasersAsync();

        (await _sut.SetBaseOfferingAsync(3, true, CancellationToken.None)).Value!.IsBaseOffering.Should().BeTrue();
        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).Value!.Offered.Select(t => t.Id).Should().Equal(1, 2, 3);
        (await _sut.SetBaseOfferingAsync(1, false, CancellationToken.None)).Value!.IsBaseOffering.Should().BeFalse();
        (await _sut.GetCustomerTeasersAsync(1, CancellationToken.None)).Value!.Offered.Select(t => t.Id).Should().Equal(2, 3);
        (await _sut.SetBaseOfferingAsync(99, true, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

        var request = CreateTeaserRequestValidatorTests.SixPointFootball();
        request.IsBaseOffering = false;
        (await _sut.CreateTeaserAsync(request, CancellationToken.None)).Value!.IsBaseOffering.Should().BeFalse();
    }
}
