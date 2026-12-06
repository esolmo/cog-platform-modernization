using BettingService.Entities;
using BettingService.Models.Requests;
using FluentAssertions;

namespace BettingService.Tests;

public class CreateWagerRequestValidatorTests
{
    private readonly CreateWagerRequestValidator _validator = new();

    private static CreateWagerRequest Wager(WagerType type, int legs, WagerItemType itemType = WagerItemType.Spread,
        int? teaserId = null, bool continueOnPush = false) => new()
    {
        CustomerId = 1, WagerType = type, RiskAmount = 110m, TeaserId = teaserId, ContinueOnPush = continueOnPush,
        Items = Enumerable.Range(1, legs)
            .Select(id => new WagerItemRequest { GamePeriodId = id, ItemType = itemType, Side = WagerSide.Home })
            .ToList()
    };

    private bool IsValid(CreateWagerRequest request) => _validator.Validate(request).IsValid;

    [Fact]
    public void Teaser_WithATeaserAndSpreadLegs_IsValid() =>
        IsValid(Wager(WagerType.Teaser, 2, teaserId: 1)).Should().BeTrue();

    [Fact]
    public void Teaser_WithTotalLegs_IsValid()
    {
        var request = Wager(WagerType.Teaser, 2, WagerItemType.Total, teaserId: 1);
        request.Items.ForEach(i => i.Side = WagerSide.Over);
        IsValid(request).Should().BeTrue();
    }

    [Fact]
    public void Teaser_WithoutATeaser_IsInvalid() =>
        IsValid(Wager(WagerType.Teaser, 2)).Should().BeFalse();

    [Fact]
    public void Teaser_WithOneLeg_IsInvalid() =>
        IsValid(Wager(WagerType.Teaser, 1, teaserId: 1)).Should().BeFalse();

    [Fact]
    public void Teaser_WithAMoneylineLeg_IsInvalid() =>
        _validator.Validate(Wager(WagerType.Teaser, 2, WagerItemType.MoneyLine, teaserId: 1))
            .Errors.Should().Contain(e => e.ErrorMessage == "Only spread and total legs can be teased.");

    [Theory]
    [InlineData(WagerType.Straight, 1)]
    [InlineData(WagerType.Parlay, 2)]
    [InlineData(WagerType.IfBet, 2)]
    [InlineData(WagerType.Reverse, 2)]
    public void OtherTypes_WithATeaser_AreInvalid(WagerType type, int legs) =>
        IsValid(Wager(type, legs, teaserId: 1)).Should().BeFalse();

    [Theory]
    [InlineData(2, true)]
    [InlineData(CreateWagerRequestValidator.MaxIfBetLegs, true)]
    [InlineData(1, false)]
    [InlineData(CreateWagerRequestValidator.MaxIfBetLegs + 1, false)]
    public void IfBet_TakesTwoToMaxLegs(int legs, bool valid) =>
        IsValid(Wager(WagerType.IfBet, legs, WagerItemType.MoneyLine)).Should().Be(valid);

    [Fact]
    public void IfBet_MayContinueOnPush() =>
        IsValid(Wager(WagerType.IfBet, 2, continueOnPush: true)).Should().BeTrue();

    [Theory]
    [InlineData(WagerType.Reverse, 2, true)]
    [InlineData(WagerType.ActionReverse, CreateWagerRequestValidator.MaxReverseLegs, true)]
    [InlineData(WagerType.Reverse, 1, false)]
    [InlineData(WagerType.ActionReverse, CreateWagerRequestValidator.MaxReverseLegs + 1, false)]
    public void Reverse_TakesTwoToMaxLegs(WagerType type, int legs, bool valid) =>
        IsValid(Wager(type, legs, WagerItemType.MoneyLine)).Should().Be(valid);

    [Fact]
    public void WinReverse_MayContinueOnPush() =>
        IsValid(Wager(WagerType.Reverse, 2, continueOnPush: true)).Should().BeTrue();

    [Theory]
    [InlineData(WagerType.Straight, 1)]
    [InlineData(WagerType.Parlay, 2)]
    [InlineData(WagerType.Teaser, 2)]
    [InlineData(WagerType.ActionReverse, 2)]
    public void OtherTypes_ContinuingOnPush_AreInvalid(WagerType type, int legs) =>
        IsValid(Wager(type, legs, teaserId: type == WagerType.Teaser ? 1 : null, continueOnPush: true)).Should().BeFalse();
}

public class CreateTeaserRequestValidatorTests
{
    private readonly CreateTeaserRequestValidator _validator = new();

    /// <summary>A 6-point football teaser of 2–3 legs, ties push.</summary>
    internal static CreateTeaserRequest SixPointFootball() => new()
    {
        Name = "6pt Football", Ties = TeaserTieRule.Push, MinPicks = 2, MaxPicks = 3,
        SportRules =
        [
            new TeaserSportRuleRequest { SportTypeId = 1, ItemType = WagerItemType.Spread, Points = 6m },
            new TeaserSportRuleRequest { SportTypeId = 1, ItemType = WagerItemType.Total, Points = 6m }
        ],
        PayCard =
        [
            new TeaserPayCardEntryRequest { LegsPicked = 2, LegsWon = 2, Price = -110m },
            new TeaserPayCardEntryRequest { LegsPicked = 3, LegsWon = 3, Price = 160m },
            new TeaserPayCardEntryRequest { LegsPicked = 3, LegsWon = 2, Price = -110m }
        ]
    };

    private bool IsValid(Action<CreateTeaserRequest> change)
    {
        var request = SixPointFootball();
        change(request);
        return _validator.Validate(request).IsValid;
    }

    [Fact]
    public void ATeaserPricedForEveryLegCount_IsValid() => IsValid(_ => { }).Should().BeTrue();

    [Fact]
    public void ALegCountWithoutAnAllWinPrice_IsInvalid() =>
        IsValid(r => r.PayCard.RemoveAll(e => e.LegsPicked == 3 && e.LegsWon == 3)).Should().BeFalse();

    [Fact]
    public void APayCardEntryForALegCountTheTeaserDoesNotTake_IsInvalid() =>
        IsValid(r => r.PayCard.Add(new TeaserPayCardEntryRequest { LegsPicked = 4, LegsWon = 4, Price = 250m })).Should().BeFalse();

    [Fact]
    public void MoreLegsWonThanPicked_IsInvalid() =>
        IsValid(r => r.PayCard.Add(new TeaserPayCardEntryRequest { LegsPicked = 2, LegsWon = 3, Price = 100m })).Should().BeFalse();

    [Fact]
    public void APriceThatIsNotAmericanOdds_IsInvalid() =>
        IsValid(r => r.PayCard[0].Price = 50m).Should().BeFalse();

    [Fact]
    public void TheSameLegsPricedTwice_AreInvalid() =>
        IsValid(r => r.PayCard.Add(new TeaserPayCardEntryRequest { LegsPicked = 2, LegsWon = 2, Price = -120m })).Should().BeFalse();

    [Theory]
    [InlineData(6.25)]
    [InlineData(0)]
    [InlineData(20.5)]
    public void PointsOutsideHalfPointsUpTo20_AreInvalid(double points) =>
        IsValid(r => r.SportRules[0].Points = (decimal)points).Should().BeFalse();

    [Fact]
    public void AMoneylineRule_IsInvalid() =>
        IsValid(r => r.SportRules[0].ItemType = WagerItemType.MoneyLine).Should().BeFalse();

    [Fact]
    public void TheSameSportAndMarketTwice_AreInvalid() =>
        IsValid(r => r.SportRules.Add(new TeaserSportRuleRequest { SportTypeId = 1, ItemType = WagerItemType.Spread, Points = 7m }))
            .Should().BeFalse();

    [Fact]
    public void FewerMaxThanMinPicks_IsInvalid() =>
        IsValid(r => { r.MinPicks = 3; r.MaxPicks = 2; }).Should().BeFalse();

    [Fact]
    public void OneLegTeasers_AreInvalid() =>
        IsValid(r => r.MinPicks = 1).Should().BeFalse();

    [Fact]
    public void NoSportRules_AreInvalid() =>
        IsValid(r => r.SportRules.Clear()).Should().BeFalse();
}
