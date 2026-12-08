using AccountsService.Entities;
using AccountsService.Models.Requests;
using FluentAssertions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Limits, free play, comments, settle figure, reassignment and batch bodies: before these
/// validators a negative award took free play away and over-long text was a SQL 500.
/// </summary>
public class ExtendedRequestValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    // ─── Wager / casino limits ───────────────────────────────────────────────

    [Fact]
    public void WagerLimits_NothingSentOrZero_IsValid()
    {
        var validator = new UpdateCustomerWagerLimitsRequestValidator();

        validator.Validate(new UpdateCustomerWagerLimitsRequest()).IsValid.Should().BeTrue();
        validator.Validate(new UpdateCustomerWagerLimitsRequest
        {
            MaxStraightWager = 0m, MaxParlayWager = 0m, MaxParlayPayout = 0m, MaxTeaserWager = 0m, MaxIfBetWager = 0m,
            MaxLotteryPick3 = 0m, MaxLotteryPick4 = 0m, MaxParlayLegs = 0, MinimumWager = 0,
        }).IsValid.Should().BeTrue();
    }

    public static TheoryData<string, UpdateCustomerWagerLimitsRequest> BadWagerLimits => new()
    {
        { "MaxStraightWager", new() { MaxStraightWager = -1m } },
        { "MaxParlayWager",   new() { MaxParlayWager = 0.001m } },
        { "MaxParlayPayout",  new() { MaxParlayPayout = MoneyLimit + 1m } },
        { "MaxTeaserWager",   new() { MaxTeaserWager = -0.01m } },
        { "MaxIfBetWager",    new() { MaxIfBetWager = -5m } },
        { "MaxLotteryPick3",  new() { MaxLotteryPick3 = -5m } },
        { "MaxLotteryPick4",  new() { MaxLotteryPick4 = 1.234m } },
        { "MaxParlayLegs",    new() { MaxParlayLegs = -1 } },
        { "MinimumWager",     new() { MinimumWager = -1 } },
    };

    private const decimal MoneyLimit = TransactionLimits.MaxAmount * 1_000;

    [Theory]
    [MemberData(nameof(BadWagerLimits))]
    public void WagerLimits_NegativeOutOfRangeOrFractionalCents_AreRefused(string property, UpdateCustomerWagerLimitsRequest request)
    {
        var result = new UpdateCustomerWagerLimitsRequestValidator().Validate(request);

        result.Errors.Should().ContainSingle().Which.PropertyName.Should().Be(property);
    }

    [Theory]
    [InlineData(-1.0, null)]
    [InlineData(null, -1.0)]
    [InlineData(10.005, null)]
    public void CasinoLimits_NegativeOrFractionalCents_AreRefused(double? wager, double? credit)
    {
        var request = new UpdateCustomerCasinoLimitsRequest { CasinoWagerLimit = (decimal?)wager, CasinoCreditLimit = (decimal?)credit };

        new UpdateCustomerCasinoLimitsRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CasinoLimits_AtTheBounds_AreAccepted() =>
        new UpdateCustomerCasinoLimitsRequestValidator()
            .Validate(new UpdateCustomerCasinoLimitsRequest { CasinoWagerLimit = 0m, CasinoCreditLimit = MoneyLimit })
            .IsValid.Should().BeTrue();

    // ─── Settle figure and reassignment ──────────────────────────────────────

    [Theory]
    [InlineData(-250, true)]
    [InlineData(0, true)]
    [InlineData(1.5, true)]
    [InlineData(1.555, false)]
    public void SettleFigure_MayBeNegativeButHasAtMostTwoDecimals(double figure, bool valid) =>
        new UpdateCustomerSettleFigureRequestValidator()
            .Validate(new UpdateCustomerSettleFigureRequest { SettleFigure = (decimal)figure }).IsValid.Should().Be(valid);

    [Fact]
    public void SettleFigure_BeyondTheColumn_IsRefused() =>
        new UpdateCustomerSettleFigureRequestValidator()
            .Validate(new UpdateCustomerSettleFigureRequest { SettleFigure = -MoneyLimit - 1m }).IsValid.Should().BeFalse();

    [Theory]
    [InlineData(0, false)]
    [InlineData(-3, false)]
    [InlineData(1, true)]
    public void Reassign_NeedsAPositiveAgentId(int agentId, bool valid) =>
        new ReassignCustomerAgentRequestValidator()
            .Validate(new ReassignCustomerAgentRequest { NewAgentId = agentId }).IsValid.Should().Be(valid);

    // ─── Free play ───────────────────────────────────────────────────────────

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static AwardFreePlayRequestValidator FreePlay() => new(new FixedClock(Now));

    [Theory]
    [InlineData(0)]
    [InlineData(-25)]
    [InlineData(10.001)]
    [InlineData(1_000_000.01)]
    public void FreePlay_AmountMustBePositiveCentsWithinTheMaximum(double amount) =>
        FreePlay().Validate(new AwardFreePlayRequest { Amount = (decimal)amount }).Errors
            .Should().ContainSingle().Which.PropertyName.Should().Be("Amount");

    [Fact]
    public void FreePlay_AtTheMaximumWithAFutureExpiry_IsAccepted() =>
        FreePlay().Validate(new AwardFreePlayRequest
        {
            Amount = TransactionLimits.MaxAmount, Description = new string('d', 200), ExpiresAt = Now.UtcDateTime.AddSeconds(1),
        }).IsValid.Should().BeTrue();

    [Fact]
    public void FreePlay_ExpiringNowOrEarlier_IsRefused()
    {
        FreePlay().Validate(new AwardFreePlayRequest { Amount = 1m, ExpiresAt = Now.UtcDateTime }).IsValid.Should().BeFalse();
        FreePlay().Validate(new AwardFreePlayRequest { Amount = 1m, ExpiresAt = Now.UtcDateTime.AddDays(-1) }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void FreePlay_DescriptionLongerThanItsColumnOrNull_IsRefused()
    {
        FreePlay().Validate(new AwardFreePlayRequest { Amount = 1m, Description = new string('d', 201) }).IsValid.Should().BeFalse();
        FreePlay().Validate(new AwardFreePlayRequest { Amount = 1m, Description = null! }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void FreePlay_DefaultValidatorUsesTheSystemClock() =>
        new AwardFreePlayRequestValidator()
            .Validate(new AwardFreePlayRequest { Amount = 1m, ExpiresAt = DateTime.UtcNow.AddMinutes(-1) }).IsValid.Should().BeFalse();

    // ─── Comments ────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Comment_BodyIsRequiredAndFitsItsColumn(int length, bool valid) =>
        new AddCustomerCommentRequestValidator()
            .Validate(new AddCustomerCommentRequest { Body = new string('b', length) }).IsValid.Should().Be(valid);

    // ─── Batch transactions ──────────────────────────────────────────────────

    private static BatchTransactionRequest Batch(int lines, Func<int, BatchTransactionItem>? line = null) => new()
    {
        Transactions = Enumerable.Range(1, lines)
            .Select(i => line?.Invoke(i) ?? new BatchTransactionItem { CustomerId = i, Type = "Credit", Amount = 1m })
            .ToList(),
    };

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(201, false)]
    public void Batch_HoldsBetweenOneAndTwoHundredLines(int lines, bool valid) =>
        new BatchTransactionRequestValidator().Validate(Batch(lines)).IsValid.Should().Be(valid);

    public static TheoryData<string, BatchTransactionItem> BadLines => new()
    {
        { "CustomerId", new() { CustomerId = 0, Type = "Credit", Amount = 1m } },
        { "Type",       new() { CustomerId = 1, Type = "Refund", Amount = 1m } },
        { "Type",       new() { CustomerId = 1, Type = null!, Amount = 1m } },
        { "Amount",     new() { CustomerId = 1, Type = "Debit", Amount = 0m } },
        { "Amount",     new() { CustomerId = 1, Type = "Debit", Amount = 1.001m } },
        { "Amount",     new() { CustomerId = 1, Type = "Debit", Amount = TransactionLimits.MaxAmount + 0.01m } },
        { "Note",       new() { CustomerId = 1, Type = "credit", Amount = 1m, Note = new string('n', 256) } },
    };

    [Theory]
    [MemberData(nameof(BadLines))]
    public void Batch_ABadLine_IsReportedByItsPositionAndField(string field, BatchTransactionItem bad)
    {
        var result = new BatchTransactionRequestValidator().Validate(Batch(3, i => i == 2 ? bad : new() { CustomerId = i, Type = "Debit", Amount = 1m }));

        result.Errors.Should().ContainSingle().Which.PropertyName.Should().Be($"Transactions[1].{field}");
    }

    [Theory]
    [InlineData("credit")]
    [InlineData("DEBIT")]
    [InlineData("Debit")]
    public void Batch_TypeIsCaseInsensitive(string type) =>
        new BatchTransactionRequestValidator()
            .Validate(Batch(1, _ => new() { CustomerId = 1, Type = type, Amount = 1m, Note = new string('n', 255) }))
            .IsValid.Should().BeTrue();
}
