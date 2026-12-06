using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Tests.Services;

/// <summary>
/// Placing and quoting teasers and if-bets. Besides the games in <see cref="WagerServiceTests"/>:
/// game 5 (football, period 5: spread −7, total 40, −110) and game 6 (basketball, period 6: spread −5).
/// Teasers: 1 "6pt Football" (spreads and totals 6 points, 2–3 legs, ties push; 2 legs −110,
/// 3 legs +160, 3 legs with 2 won −110), 2 suspended, 3 "2-team only", 4 without a pay card.
/// </summary>
public partial class WagerServiceTests
{
    private async Task SeedTeasersAsync()
    {
        _db.SportTypes.Add(new SportType { Id = 2, Name = "Basketball", Code = "BB", DisplayOrder = 2 });
        _db.Games.AddRange(
            new Game { Id = 5, SportTypeId = 1, HomeTeam = "Team I", AwayTeam = "Team J", GameDate = DateTime.UtcNow.AddDays(1) },
            new Game { Id = 6, SportTypeId = 2, HomeTeam = "Team K", AwayTeam = "Team L", GameDate = DateTime.UtcNow.AddDays(1) });
        _db.GamePeriods.AddRange(
            new GamePeriod { Id = 5, GameId = 5, PeriodDescription = "Full Game" },
            new GamePeriod { Id = 6, GameId = 6, PeriodDescription = "Full Game" });
        _db.LineSets.AddRange(
            new LineSet
            {
                Id = 5, GamePeriodId = 5, Spread = -7m, SpreadJuice = -110m, Total = 40m, OverJuice = -110m, UnderJuice = -110m,
                OfferingSpread = true, OfferingTotal = true
            },
            new LineSet { Id = 6, GamePeriodId = 6, Spread = -5m, SpreadJuice = -110m, OfferingSpread = true });

        TeaserSportRule[] FootballSixPoints() =>
        [
            new() { SportTypeId = 1, ItemType = WagerItemType.Spread, Points = 6m },
            new() { SportTypeId = 1, ItemType = WagerItemType.Total,  Points = 6m }
        ];
        _db.TeaserSpecs.AddRange(
            new TeaserSpec
            {
                Id = 1, Name = "6pt Football", Ties = TeaserTieRule.Push, MinPicks = 2, MaxPicks = 3,
                SportRules = FootballSixPoints(),
                PayCard =
                [
                    new TeaserPayCardEntry { LegsPicked = 2, LegsWon = 2, Price = -110m },
                    new TeaserPayCardEntry { LegsPicked = 3, LegsWon = 3, Price = 160m },
                    new TeaserPayCardEntry { LegsPicked = 3, LegsWon = 2, Price = -110m }
                ]
            },
            new TeaserSpec
            {
                Id = 2, Name = "Suspended", MinPicks = 2, MaxPicks = 2, IsSuspended = true, SportRules = FootballSixPoints(),
                PayCard = [new TeaserPayCardEntry { LegsPicked = 2, LegsWon = 2, Price = -110m }]
            },
            new TeaserSpec
            {
                Id = 3, Name = "2-team only", MinPicks = 2, MaxPicks = 2, SportRules = FootballSixPoints(),
                PayCard = [new TeaserPayCardEntry { LegsPicked = 2, LegsWon = 2, Price = -110m }]
            },
            new TeaserSpec { Id = 4, Name = "Unpriced", MinPicks = 2, MaxPicks = 2, SportRules = FootballSixPoints() });
        await _db.SaveChangesAsync();
    }

    private static CreateWagerRequest Teaser(int teaserId, params (int PeriodId, WagerItemType Type, WagerSide Side)[] legs) => new()
    {
        CustomerId = 1, WagerType = WagerType.Teaser, TeaserId = teaserId, RiskAmount = 110m,
        Items = legs.Select(l => new WagerItemRequest { GamePeriodId = l.PeriodId, ItemType = l.Type, Side = l.Side }).ToList()
    };

    /// <summary>Away on game 1 (home −3.5 teased to −9.5, i.e. away +9.5) and under 40 on game 5 (teased to 46).</summary>
    private static CreateWagerRequest TwoTeamTeaser() =>
        Teaser(1, (1, WagerItemType.Spread, WagerSide.Away), (5, WagerItemType.Total, WagerSide.Under));

    private static CreateWagerRequest IfBet(bool continueOnPush = false) => new()
    {
        CustomerId = 1, WagerType = WagerType.IfBet, RiskAmount = 110m, ContinueOnPush = continueOnPush,
        Items =
        [
            new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.MoneyLine, Side = WagerSide.Away }, // +130
            new WagerItemRequest { GamePeriodId = 3, ItemType = WagerItemType.Spread, Side = WagerSide.Home }     // −2 at −110
        ]
    };

    // ── Teasers ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateWager_Teaser_TeasesEachLeg_PaysFromItsCard_AndRecordsItsTerms()
    {
        await SeedTeasersAsync();

        var result = await _sut.CreateWagerAsync(TwoTeamTeaser(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.WinAmount.Should().Be(100m, "110 at the 2-leg price of −110");
        result.Value.Items.OrderBy(i => i.LegNumber).Select(i => i.PointsAtTimeOfWager).Should().Equal(-9.5m, 46m);
        result.Value.Teaser!.TeaserId.Should().Be(1);
        result.Value.Teaser.Name.Should().Be("6pt Football");
        _ledger.Holds.Should().ContainSingle().Which.Amount.Should().Be(110m);

        _db.ChangeTracker.Clear();
        var stored = await _db.Wagers.SingleAsync();
        stored.Teaser!.Ties.Should().Be(TeaserTieRule.Push);
        stored.Teaser.PayCard.Select(p => (p.Legs, p.Price)).Should().Equal([(2, -110m)], "only the card for 2 legs picked");
    }

    // ── Reverses ──────────────────────────────────────────────────────────────

    /// <summary>Away moneyline on game 1 (+130) and home spread −2 on game 3 (−110), 110 on each if-bet.</summary>
    private static CreateWagerRequest Reverse(WagerType type = WagerType.Reverse, bool continueOnPush = false)
    {
        var request = IfBet(continueOnPush);
        request.WagerType = type;
        return request;
    }

    [Theory]
    [InlineData(WagerType.Reverse, false)]
    [InlineData(WagerType.ActionReverse, true)]
    public async Task CreateWager_Reverse_RisksTheStakeOnEachIfBet_AndHoldsAllOfThem(WagerType type, bool continues)
    {
        var quote = await _sut.QuoteWagerAsync(Reverse(type), CancellationToken.None);
        quote.Value!.RiskAmount.Should().Be(220m);
        quote.Value.WinAmount.Should().Be(486m);
        _ledger.Holds.Should().BeEmpty("a quote holds nothing");

        var result = await _sut.CreateWagerAsync(Reverse(type), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.RiskAmount.Should().Be(220m, "two if-bets of 110");
        result.Value.WinAmount.Should().Be(486m);
        result.Value.ContinueOnPush.Should().Be(continues, "an action reverse always continues");
        result.Value.Items.OrderBy(i => i.LegNumber).Select(i => (i.RiskAmount, i.WinAmount))
            .Should().Equal((110m, 143m), (110m, 100m));
        _ledger.Holds.Should().ContainSingle().Which.Amount.Should().Be(220m);
    }

    [Fact]
    public async Task CreateWager_Reverse_IsHeldToTheIfBetMaximum_ForEachIfBetsStake()
    {
        _directory.AddCustomer(6, "capped", agentId: 2,
            limits: FakeAccountsDirectory.DefaultLimits with { MaxIfBet = 150m });

        var withinLimit = Reverse();
        withinLimit.CustomerId = 6;
        (await _sut.CreateWagerAsync(withinLimit, CancellationToken.None)).IsSuccess.Should().BeTrue("110 per if-bet, 220 in all");

        var overLimit = Reverse();
        overLimit.CustomerId = 6;
        overLimit.RiskAmount = 160m;
        (await _sut.CreateWagerAsync(overLimit, CancellationToken.None)).ErrorCode.Should().Be("LIMIT_EXCEEDED");
    }

    [Fact]
    public async Task CreateWager_Reverse_WithTwoPlaysOnOneGame_IsRefused()
    {
        _db.GamePeriods.Add(new GamePeriod { Id = 11, GameId = 1, PeriodDescription = "1st Half" });
        _db.LineSets.Add(new LineSet { Id = 11, GamePeriodId = 11, HomeMoneyLine = -120m, AwayMoneyLine = 100m, OfferingMoneyLine = true });
        await _db.SaveChangesAsync();
        var request = Reverse(WagerType.ActionReverse);
        request.Items[1] = new WagerItemRequest { GamePeriodId = 11, ItemType = WagerItemType.MoneyLine, Side = WagerSide.Home };

        (await _sut.CreateWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("SAME_GAME");
        _ledger.Holds.Should().BeEmpty();

        request.WagerType = WagerType.IfBet;
        (await _sut.CreateWagerAsync(request, CancellationToken.None)).IsSuccess.Should().BeTrue("only reverses had the legacy rule");
    }

    [Fact]
    public async Task Reverse_PlacedAndGraded_NetsItsIfBets()
    {
        var placed = (await _sut.CreateWagerAsync(Reverse(), CancellationToken.None)).Value!;

        // Game 1: away wins (ML +130 wins 143). Game 3: home −2 loses by 1 point margin (home wins by 1).
        await _sut.GradeGameAsync(1, Scores(Score(1, 20, 24)), CancellationToken.None);
        (await _db.Wagers.AsNoTracking().SingleAsync()).Status.Should().Be(WagerStatus.Pending, "every leg starts an if-bet");
        await _sut.GradeGameAsync(3, Scores(Score(3, 21, 20)), CancellationToken.None);

        // A→B: +143 − 110 = +33; B→A: −110. Net −77 of 220 held.
        var graded = await _db.Wagers.AsNoTracking().Include(w => w.Items).SingleAsync();
        graded.Status.Should().Be(WagerStatus.Lost);
        graded.ActualPayout.Should().Be(143m);
        graded.Items.Select(i => i.Status).Should().BeEquivalentTo([WagerItemStatus.Won, WagerItemStatus.Lost]);
        _ledger.Settled[WagerService.LedgerReference(placed.TicketNumber!)].Should().Be(-77m);
    }

    [Fact]
    public async Task CreateWager_TeaserLeg_OnASpreadWithNoPostedPrice_IsAccepted_AndGraded()
    {
        await SeedTeasersAsync();
        var lines = await _db.LineSets.SingleAsync(l => l.Id == 5);
        lines.SpreadJuice = null;
        lines.OverJuice = null;
        lines.UnderJuice = null;
        await _db.SaveChangesAsync();
        var request = Teaser(1, (1, WagerItemType.Spread, WagerSide.Away), (5, WagerItemType.Spread, WagerSide.Home));

        var quote = await _sut.QuoteWagerAsync(request, CancellationToken.None);
        quote.IsSuccess.Should().BeTrue(quote.Error);
        quote.Value!.Items.Select(i => i.LineAtTimeOfWager).Should().Equal(-110m, null);

        var placed = await _sut.CreateWagerAsync(request, CancellationToken.None);
        placed.IsSuccess.Should().BeTrue(placed.Error);
        placed.Value!.WinAmount.Should().Be(100m, "the pay card prices a teaser, not its legs");
        placed.Value.Items.OrderBy(i => i.LegNumber).Select(i => (i.LineAtTimeOfWager, i.PointsAtTimeOfWager))
            .Should().Equal((-110m, -9.5m), ((decimal?)null, -1m));

        // Game 1: home wins by 3 (away +9.5 covers). Game 5: home wins by 4 (home −1 covers).
        await _sut.GradeGameAsync(1, Scores(Score(1, 20, 17)), CancellationToken.None);
        await _sut.GradeGameAsync(5, Scores(Score(5, 24, 20)), CancellationToken.None);
        var graded = await _db.Wagers.AsNoTracking().SingleAsync();
        graded.Status.Should().Be(WagerStatus.Won);
        graded.ActualPayout.Should().Be(210m);
    }

    [Fact]
    public async Task OnlyATeaser_TakesASpreadWithNoPostedPrice()
    {
        await SeedTeasersAsync();
        var lines = await _db.LineSets.SingleAsync(l => l.Id == 5);
        lines.SpreadJuice = null;
        await _db.SaveChangesAsync();
        WagerItemRequest Spread5() => new() { GamePeriodId = 5, ItemType = WagerItemType.Spread, Side = WagerSide.Home };

        (await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Straight, RiskAmount = 110m, Items = [Spread5()]
        }, CancellationToken.None)).ErrorCode.Should().Be("MARKET_NOT_OFFERED");
        (await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.Parlay, RiskAmount = 110m,
            Items = [new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.Spread, Side = WagerSide.Home }, Spread5()]
        }, CancellationToken.None)).ErrorCode.Should().Be("MARKET_NOT_OFFERED");
        (await _sut.CreateWagerAsync(new CreateWagerRequest
        {
            CustomerId = 1, WagerType = WagerType.IfBet, RiskAmount = 110m,
            Items = [new WagerItemRequest { GamePeriodId = 1, ItemType = WagerItemType.Spread, Side = WagerSide.Home }, Spread5()]
        }, CancellationToken.None)).ErrorCode.Should().Be("MARKET_NOT_OFFERED");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_TeaserLeg_OnASpreadNotOffered_IsStillRefused()
    {
        await SeedTeasersAsync();
        var lines = await _db.LineSets.SingleAsync(l => l.Id == 5);
        lines.SpreadJuice = null;
        lines.OfferingSpread = false;
        await _db.SaveChangesAsync();

        (await _sut.CreateWagerAsync(Teaser(1, (1, WagerItemType.Spread, WagerSide.Away), (5, WagerItemType.Spread, WagerSide.Home)),
            CancellationToken.None)).ErrorCode.Should().Be("MARKET_NOT_OFFERED");
    }

    [Fact]
    public async Task CreateWager_Teaser_NotOnTheCustomersOwnList_IsRefused()
    {
        await SeedTeasersAsync();
        _db.CustomerTeaserLists.Add(new CustomerTeaserList
        {
            CustomerId = 1, UpdatedBy = "agent", Teasers = [new CustomerTeaser { CustomerId = 1, TeaserSpecId = 3 }]
        });
        await _db.SaveChangesAsync();

        var refused = await _sut.CreateWagerAsync(TwoTeamTeaser(), CancellationToken.None);
        refused.ErrorCode.Should().Be("TEASER_NOT_OFFERED", "teaser 1 is in the base offering but not on the customer's list");
        (await _sut.QuoteWagerAsync(TwoTeamTeaser(), CancellationToken.None)).ErrorCode.Should().Be("TEASER_NOT_OFFERED");
        _ledger.Holds.Should().BeEmpty();

        var request = TwoTeamTeaser();
        request.TeaserId = 3;
        (await _sut.CreateWagerAsync(request, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateWager_TeaserOutsideTheBaseOffering_NeedsTheCustomersList()
    {
        await SeedTeasersAsync();
        var special = await _db.TeaserSpecs.SingleAsync(t => t.Id == 3);
        special.IsBaseOffering = false;
        await _db.SaveChangesAsync();
        var request = TwoTeamTeaser();
        request.TeaserId = 3;

        (await _sut.CreateWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("TEASER_NOT_OFFERED");

        _db.CustomerTeaserLists.Add(new CustomerTeaserList
        {
            CustomerId = 1, UpdatedBy = "agent", Teasers = [new CustomerTeaser { CustomerId = 1, TeaserSpecId = 3 }]
        });
        await _db.SaveChangesAsync();
        (await _sut.CreateWagerAsync(request, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task CreateWager_SuspendedTeaser_OnTheCustomersList_IsStillRefused()
    {
        await SeedTeasersAsync();
        _db.CustomerTeaserLists.Add(new CustomerTeaserList
        {
            CustomerId = 1, UpdatedBy = "agent", Teasers = [new CustomerTeaser { CustomerId = 1, TeaserSpecId = 2 }]
        });
        await _db.SaveChangesAsync();
        var request = TwoTeamTeaser();
        request.TeaserId = 2;

        (await _sut.CreateWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("TEASER_NOT_OFFERED");
    }

    [Fact]
    public async Task CreateWager_ThreeTeamTeaser_RecordsTheThreeLegCard_ByLegsWon()
    {
        await SeedTeasersAsync();
        var request = Teaser(1,
            (1, WagerItemType.Spread, WagerSide.Home), (3, WagerItemType.Spread, WagerSide.Home), (5, WagerItemType.Total, WagerSide.Over));
        request.RiskAmount = 100m;

        var result = await _sut.CreateWagerAsync(request, CancellationToken.None);

        result.Value!.WinAmount.Should().Be(160m);
        result.Value.Teaser!.PayCard.Select(p => (p.Legs, p.Price)).Should().Equal((2, -110m), (3, 160m));
        result.Value.Items.OrderBy(i => i.LegNumber).Select(i => i.PointsAtTimeOfWager).Should().Equal(2.5m, 4m, 34m);
    }

    [Fact]
    public async Task QuoteWager_Teaser_IsWhatPlacingAccepts_AndHoldsNothing()
    {
        await SeedTeasersAsync();

        var quote = await _sut.QuoteWagerAsync(TwoTeamTeaser(), CancellationToken.None);

        quote.Value!.WinAmount.Should().Be(100m);
        quote.Value.Items.Select(i => i.PointsAtTimeOfWager).Should().Equal(-9.5m, 46m);
        quote.Value.Teaser!.Name.Should().Be("6pt Football");
        quote.Value.Items.Should().OnlyContain(i => i.RiskAmount == null && i.WinAmount == null);
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_Teaser_TeasesTheAgentsShadedLine()
    {
        await SeedTeasersAsync();
        _db.LineShades.Add(new LineShade { LineSetId = 1, AgentId = 2, SpreadAdjustment = -0.5m });
        await _db.SaveChangesAsync();

        var result = await _sut.CreateWagerAsync(
            Teaser(1, (1, WagerItemType.Spread, WagerSide.Home), (5, WagerItemType.Spread, WagerSide.Home)), CancellationToken.None);

        result.Value!.Items.Single(i => i.GamePeriodId == 1).PointsAtTimeOfWager.Should().Be(2m, "shaded −4, teased 6");
    }

    [Theory]
    [InlineData(99)]
    [InlineData(2)]
    public async Task CreateWager_TeaserUnknownOrSuspended_IsRefused(int teaserId)
    {
        await SeedTeasersAsync();
        var request = TwoTeamTeaser();
        request.TeaserId = teaserId;

        var result = await _sut.CreateWagerAsync(request, CancellationToken.None);

        result.ErrorCode.Should().Be("TEASER_NOT_OFFERED");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_TeaserWithMoreLegsThanItTakes_IsRefused()
    {
        await SeedTeasersAsync();

        var result = await _sut.CreateWagerAsync(Teaser(3,
            (1, WagerItemType.Spread, WagerSide.Home), (3, WagerItemType.Spread, WagerSide.Home), (5, WagerItemType.Total, WagerSide.Over)),
            CancellationToken.None);

        result.ErrorCode.Should().Be("TEASER_LEG_COUNT");
    }

    [Fact]
    public async Task CreateWager_TeaserLegOnASportItDoesNotTease_IsRefused()
    {
        await SeedTeasersAsync();

        var result = await _sut.CreateWagerAsync(
            Teaser(1, (1, WagerItemType.Spread, WagerSide.Home), (6, WagerItemType.Spread, WagerSide.Home)), CancellationToken.None);

        result.ErrorCode.Should().Be("TEASER_LEG_NOT_ALLOWED");
        _ledger.Holds.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateWager_TeaserWithoutAPriceForItsLegs_IsRefused()
    {
        await SeedTeasersAsync();
        var request = TwoTeamTeaser();
        request.TeaserId = 4;

        (await _sut.CreateWagerAsync(request, CancellationToken.None)).ErrorCode.Should().Be("TEASER_NOT_OFFERED");
    }

    [Fact]
    public async Task PlacedTeaser_IsGradedAtItsTeasedPoints_AndPaidFromTheCardItWasAcceptedAt()
    {
        await SeedTeasersAsync();
        var placed = await _sut.CreateWagerAsync(TwoTeamTeaser(), CancellationToken.None);

        // The teaser's price changes after the wager was accepted: the wager keeps its own card.
        var card = await _db.TeaserPayCards.SingleAsync(p => p.TeaserSpecId == 1 && p.LegsPicked == 2);
        card.Price = 200m;
        await _db.SaveChangesAsync();

        // Home wins game 1 by 7: away +9.5 covers (untouched +3.5 would lose). Game 5 totals 44: under 46.
        await _sut.GradeGameAsync(1, Scores(Score(1, 27, 20)), CancellationToken.None);
        await _sut.GradeGameAsync(5, Scores(Score(5, 24, 20)), CancellationToken.None);

        _ledger.Settled[WagerService.LedgerReference(placed.Value!.TicketNumber!)].Should().Be(100m);
    }

    // ── If-bets ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateWager_IfBet_EachLegRisksTheStake_AndWinsItsStraightPrice()
    {
        var result = await _sut.CreateWagerAsync(IfBet(continueOnPush: true), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.WinAmount.Should().Be(243m, "143 at +130 plus 100 at −110");
        result.Value.ContinueOnPush.Should().BeTrue();
        result.Value.Teaser.Should().BeNull();
        result.Value.Items.OrderBy(i => i.LegNumber)
            .Select(i => (i.LegNumber, i.RiskAmount, i.WinAmount))
            .Should().Equal((1, 110m, 143m), (2, 110m, 100m));
        _ledger.Holds.Should().ContainSingle().Which.Amount.Should().Be(110m, "the most the chain can lose");
    }

    [Fact]
    public async Task QuoteWager_IfBet_ShowsEachLegsAmounts()
    {
        var quote = await _sut.QuoteWagerAsync(IfBet(), CancellationToken.None);

        quote.Value!.WinAmount.Should().Be(243m);
        quote.Value.ContinueOnPush.Should().BeFalse();
        quote.Value.Items.Select(i => (i.RiskAmount, i.WinAmount)).Should().Equal((110m, 143m), (110m, 100m));
    }

    [Fact]
    public async Task CreateWager_ContinueOnPush_IsOnlyRecordedForIfBets()
    {
        var request = Straight();
        request.ContinueOnPush = true;   // the validator refuses this; the service ignores it regardless

        var result = await _sut.CreateWagerAsync(request, CancellationToken.None);

        result.Value!.ContinueOnPush.Should().BeFalse();
        result.Value.Items.Should().OnlyContain(i => i.RiskAmount == null && i.WinAmount == null);
    }

    [Fact]
    public async Task PlacedIfBet_FirstLegWins_SecondLoses_NetsTheDifference()
    {
        var placed = await _sut.CreateWagerAsync(IfBet(), CancellationToken.None);

        await _sut.GradeGameAsync(1, Scores(Score(1, 20, 30)), CancellationToken.None);   // away +130 wins 143
        _ledger.Settled.Should().BeEmpty("the second leg is still to play");
        var result = await _sut.GradeGameAsync(3, Scores(Score(3, 20, 30)), CancellationToken.None);   // home −2 loses 110

        result.Value!.WagersWon.Should().Be(1);
        _ledger.Settled[WagerService.LedgerReference(placed.Value!.TicketNumber!)].Should().Be(33m);
    }

    [Fact]
    public async Task PlacedIfBet_SecondGameGradedFirst_ThenTheFirstLegLoses_TheSecondLegHadNoAction()
    {
        var placed = await _sut.CreateWagerAsync(IfBet(), CancellationToken.None);

        await _sut.GradeGameAsync(3, Scores(Score(3, 30, 20)), CancellationToken.None);   // second leg (home −2) wins first
        _ledger.Settled.Should().BeEmpty("the first leg decides whether the second plays");
        await _sut.GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);   // first leg (away +130) loses

        _ledger.Settled[WagerService.LedgerReference(placed.Value!.TicketNumber!)].Should().Be(-110m);
        _db.ChangeTracker.Clear();
        (await _db.WagerItems.Where(i => i.WagerId == placed.Value.Id).OrderBy(i => i.LegNumber).Select(i => i.Status).ToListAsync())
            .Should().Equal(WagerItemStatus.Lost, WagerItemStatus.NoAction);
    }

    [Fact]
    public async Task PlacedIfBet_FirstLegLoses_LosesTheStakeOnly()
    {
        var placed = await _sut.CreateWagerAsync(IfBet(), CancellationToken.None);

        await _sut.GradeGameAsync(1, Scores(Score(1, 30, 20)), CancellationToken.None);   // away loses

        _ledger.Settled[WagerService.LedgerReference(placed.Value!.TicketNumber!)].Should().Be(-110m);
    }
}
