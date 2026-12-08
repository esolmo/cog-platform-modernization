using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Weekly settlement (calculate / confirm / makeup / history), position, figures and the
/// update / move / deactivate guards of <see cref="AgentService"/>: the edge cases the
/// happy-path tests in <see cref="AgentServiceTests"/> do not reach.
/// </summary>
public class AgentServiceSettlementTests : IDisposable
{
    // Saturday; the settlement week runs Sunday 22 Nov 00:00 to Saturday 28 Nov 23:59:59.
    private static readonly DateTime WeekEnding = new(2026, 11, 28);
    private static readonly DateTime WeekStart  = new(2026, 11, 22);

    private readonly AccountsDbContext _db;
    private readonly AgentService      _sut;
    private int _nextTransactionId = 1;

    public AgentServiceSettlementTests()
    {
        var options = new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        _db  = new AccountsDbContext(options);
        _sut = new AgentService(_db, Substitute.For<IAuthProvisioningService>(), NullLogger<AgentService>.Instance);

        // Hierarchy: master01 (1) → agent01 (2) → subagent01 (3)
        //                         → agent02 (4)
        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master01",   AgentType = AgentType.Master,   CreditLimitMax = 100_000m, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent01",    AgentType = AgentType.Agent,    CreditLimitMax = 10_000m,  CreatedBy = "seed", ParentAgentId = 1 },
            new Agent { Id = 3, LoginName = "subagent01", AgentType = AgentType.SubAgent, CreditLimitMax = 5_000m,   CreatedBy = "seed", ParentAgentId = 2 },
            new Agent { Id = 4, LoginName = "agent02",    AgentType = AgentType.Agent,    CreditLimitMax = 8_000m,   CreatedBy = "seed", ParentAgentId = 1 });

        // Customers: 10 and 12 under agent01, 11 under subagent01, 13 under agent02 (outside agent01's tree).
        _db.Customers.AddRange(
            NewCustomer(10, "zulu",  agentId: 2, currentBalance: 100m, pending: 20m, pendingCount: 1, freePlay: 5m,  creditLimit: 1_000m),
            NewCustomer(11, "sub",   agentId: 3, currentBalance: 0m),
            NewCustomer(12, "alpha", agentId: 2, currentBalance: -50m, pending: 10m, pendingCount: 2, freePlay: 0m, creditLimit: 500m, isActive: false),
            NewCustomer(13, "other", agentId: 4, currentBalance: 0m));
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private static Customer NewCustomer(
        int id, string login, int agentId, decimal currentBalance,
        decimal pending = 0m, int pendingCount = 0, decimal freePlay = 0m, decimal creditLimit = 0m,
        bool isActive = true) => new()
    {
        Id        = id,
        LoginName = login,
        AgentId   = agentId,
        IsActive  = isActive,
        CreatedBy = "seed",
        Balance   = new CustomerBalance
        {
            CustomerId          = id,
            CurrentBalance      = currentBalance,
            PendingWagerBalance = pending,
            PendingWagerCount   = pendingCount,
            FreePlayBalance     = freePlay,
            CreditLimit         = creditLimit,
        },
        Limits    = new CustomerLimits { CustomerId = id },
    };

    private void AddTransaction(
        int customerId, TransactionCode code, decimal amount, DateTime when,
        TransactionType type = TransactionType.WagerSettlement, int? agentId = null, bool casino = false)
    {
        var customer = _db.Customers.Find(customerId)!;
        _db.CustomerTransactions.Add(new CustomerTransaction
        {
            Id                 = _nextTransactionId++,
            CustomerId         = customerId,
            AgentId            = agentId ?? customer.AgentId,
            Code               = code,
            Type               = type,
            Amount             = amount,
            TransactionDate    = when,
            EnteredBy          = "test",
            IsCasinoAdjustment = casino,
        });
        _db.SaveChanges();
    }

    private void SetCommission(int agentId, CommissionType type, decimal rate)
    {
        var agent = _db.Agents.Find(agentId)!;
        agent.CommissionType = type;
        agent.CommissionRate = rate;
        _db.SaveChanges();
    }

    private void AddDistribution(int agentId, DateTime weekEnding, decimal newMakeup, bool confirmed = false)
    {
        _db.AgentDistributions.Add(new AgentDistribution
        {
            AgentId      = agentId,
            WeekEnding   = weekEnding,
            NewMakeup    = newMakeup,
            IsConfirmed  = confirmed,
            CalculatedBy = "seed",
        });
        _db.SaveChanges();
    }

    private Task<AccountsService.Common.Result<Models.Responses.AgentDistributionResponse>> Calculate(int agentId, DateTime weekEnding) =>
        _sut.CalculateDistributionAsync(agentId, weekEnding, "tester", CancellationToken.None);

    // ─── CalculateDistribution: aggregation window and scope ─────────────────

    [Fact]
    public async Task Calculate_CountsTheWholeSubTreeInsideTheWeekWindowOnly()
    {
        SetCommission(2, CommissionType.WeeklyProfit, 50m);
        AddTransaction(10, TransactionCode.Credit, 1_000m, WeekStart);                               // first instant: in
        AddTransaction(11, TransactionCode.Credit,   500m, WeekEnding.AddDays(1).AddTicks(-1));     // last instant, sub-agent's customer: in
        AddTransaction(10, TransactionCode.Debit,    300m, WeekStart.AddDays(3));                    // in
        AddTransaction(10, TransactionCode.Credit,   999m, WeekStart.AddTicks(-1));                  // the Saturday before: out
        AddTransaction(11, TransactionCode.Credit,   777m, WeekEnding.AddDays(1));                   // the Sunday after: out
        AddTransaction(13, TransactionCode.Credit, 5_000m, WeekStart.AddDays(2));                    // another agent's tree: out

        var result = await Calculate(2, WeekEnding.AddHours(15));   // the time of day is ignored

        result.IsSuccess.Should().BeTrue();
        var d = result.Value!;
        d.WeekEnding.Should().Be(WeekEnding);
        d.WinAmount.Should().Be(1_500m);
        d.LossAmount.Should().Be(300m);
        d.NetAmount.Should().Be(1_200m);
        d.CommissionType.Should().Be("WeeklyProfit");
        d.CommissionRate.Should().Be(50m);
        d.CommissionAmount.Should().Be(600m);
        d.PreviousMakeup.Should().Be(0m);
        d.NewMakeup.Should().Be(0m);
        d.NewBalance.Should().Be(600m);
        d.ActivePlayerCount.Should().Be(2, "customers 10 and 11 had activity; 13 is outside the tree");
        d.IsConfirmed.Should().BeFalse();
        d.AgentLoginName.Should().Be("agent01");
        _db.AgentDistributions.Single().CalculatedBy.Should().Be("tester");
    }

    [Fact]
    public async Task Calculate_WithNoActivity_StoresAZeroWeek()
    {
        var result = await Calculate(4, WeekEnding);

        result.IsSuccess.Should().BeTrue();
        result.Value!.NetAmount.Should().Be(0m);
        result.Value.CommissionAmount.Should().Be(0m);
        result.Value.NewMakeup.Should().Be(0m);
        result.Value.ActivePlayerCount.Should().Be(0);
    }

    [Fact]
    public async Task Calculate_ForUnknownAgent_ReturnsNotFound()
    {
        var result = await Calculate(999, WeekEnding);

        result.ErrorCode.Should().Be("NOT_FOUND");
        _db.AgentDistributions.Should().BeEmpty();
    }

    [Fact]
    public async Task Calculate_ForAConfirmedWeek_IsRefusedAndLeavesTheRowAlone()
    {
        AddDistribution(2, WeekEnding, newMakeup: -10m, confirmed: true);
        AddTransaction(10, TransactionCode.Credit, 1_000m, WeekStart);

        var result = await Calculate(2, WeekEnding);

        result.ErrorCode.Should().Be("ALREADY_CONFIRMED");
        _db.AgentDistributions.Single().NewMakeup.Should().Be(-10m);
    }

    [Fact]
    public async Task Calculate_AgainBeforeConfirming_UpdatesTheSameRowInPlace()
    {
        SetCommission(2, CommissionType.WeeklyProfit, 50m);
        AddTransaction(10, TransactionCode.Credit, 100m, WeekStart);
        var first = await Calculate(2, WeekEnding);

        AddTransaction(10, TransactionCode.Credit, 300m, WeekStart.AddDays(1));
        var second = await Calculate(2, WeekEnding);

        second.Value!.Id.Should().Be(first.Value!.Id);
        second.Value.WinAmount.Should().Be(400m);
        second.Value.CommissionAmount.Should().Be(200m);
        _db.AgentDistributions.Should().ContainSingle();
    }

    [Fact]
    public async Task Calculate_CarriesTheMakeupOfTheLatestEarlierWeekOnly()
    {
        AddDistribution(2, WeekEnding.AddDays(-14), newMakeup: -100m);
        AddDistribution(2, WeekEnding.AddDays(-7),  newMakeup: -50m);
        AddDistribution(2, WeekEnding.AddDays(7),   newMakeup: -999m);   // a later week never feeds an earlier one
        AddDistribution(4, WeekEnding.AddDays(-7),  newMakeup: -777m);   // nor does another agent's makeup

        var result = await Calculate(2, WeekEnding);

        result.Value!.PreviousMakeup.Should().Be(-50m);
        result.Value.NewMakeup.Should().Be(-50m, "a zero week leaves the debt where it was");
        result.Value.CommissionAmount.Should().Be(0m);
    }

    // ─── Commission engine ───────────────────────────────────────────────────

    [Theory]
    [InlineData(CommissionType.WeeklyProfit)]
    [InlineData(CommissionType.AffiliateWeekly)]
    [InlineData((CommissionType)99)]   // an unknown legacy code falls back to weekly profit
    public async Task WeeklyProfit_ALosingWeekBecomesMakeupThatLaterWinsPayOffFirst(CommissionType type)
    {
        SetCommission(2, type, 50m);

        // Week 1: the book loses 1,000 → agent's half is -500, carried as makeup, no commission.
        AddTransaction(10, TransactionCode.Debit, 1_000m, WeekStart.AddDays(-14));
        var week1 = await Calculate(2, WeekEnding.AddDays(-14));
        week1.Value!.CommissionAmount.Should().Be(0m);
        week1.Value.NewMakeup.Should().Be(-500m);
        week1.Value.NewBalance.Should().Be(-500m);

        // Week 2: the book wins 600 → +300 only shrinks the makeup to -200.
        AddTransaction(10, TransactionCode.Credit, 600m, WeekStart.AddDays(-7));
        var week2 = await Calculate(2, WeekEnding.AddDays(-7));
        week2.Value!.PreviousMakeup.Should().Be(-500m);
        week2.Value.CommissionAmount.Should().Be(0m);
        week2.Value.NewMakeup.Should().Be(-200m);

        // Week 3: the book wins 1,000 → +500 clears the -200 and pays the remaining 300.
        AddTransaction(10, TransactionCode.Credit, 1_000m, WeekStart);
        var week3 = await Calculate(2, WeekEnding);
        week3.Value!.PreviousMakeup.Should().Be(-200m);
        week3.Value.CommissionAmount.Should().Be(300m);
        week3.Value.NewMakeup.Should().Be(0m);
        week3.Value.NewBalance.Should().Be(300m);
    }

    [Fact]
    public async Task WeeklyProfit_AWeekThatExactlyClearsTheMakeup_PaysNothingAndOwesNothing()
    {
        SetCommission(2, CommissionType.WeeklyProfit, 50m);
        AddDistribution(2, WeekEnding.AddDays(-7), newMakeup: -100m);
        AddTransaction(10, TransactionCode.Credit, 200m, WeekStart);

        var result = await Calculate(2, WeekEnding);

        result.Value!.CommissionAmount.Should().Be(0m);
        result.Value.NewMakeup.Should().Be(0m);
        result.Value.NewBalance.Should().Be(0m);
    }

    [Theory]
    [InlineData(CommissionType.Split)]
    [InlineData(CommissionType.SplitVariant)]
    public async Task Split_AddsCreditAdjustmentsAndSubtractsCasinoAdjustments(CommissionType type)
    {
        SetCommission(2, type, 50m);
        AddTransaction(10, TransactionCode.Credit, 1_000m, WeekStart);
        AddTransaction(10, TransactionCode.Credit,   100m, WeekStart, TransactionType.CreditAdjustment);
        AddTransaction(10, TransactionCode.Debit,     40m, WeekStart, TransactionType.CasinoAdjustment);

        var result = await Calculate(2, WeekEnding);

        var d = result.Value!;
        d.NetAmount.Should().Be(1_060m);
        d.CreditAdjustments.Should().Be(100m);
        d.DebitAdjustments.Should().Be(40m);
        d.CommissionAmount.Should().Be(1_060m * 0.5m + 100m - 40m);
        d.NewMakeup.Should().Be(0m);
    }

    [Fact]
    public async Task Split_ALosingWeekAddsToTheMakeup()
    {
        SetCommission(2, CommissionType.Split, 50m);
        AddDistribution(2, WeekEnding.AddDays(-7), newMakeup: -100m);
        AddTransaction(10, TransactionCode.Debit, 400m, WeekStart);

        var result = await Calculate(2, WeekEnding);

        result.Value!.CommissionAmount.Should().Be(0m);
        result.Value.NewMakeup.Should().Be(-300m);
    }

    [Theory]
    [InlineData(CommissionType.RedFigure)]
    [InlineData(CommissionType.RedFigureVariant)]
    public async Task RedFigure_SettlesEachWeekOnItsOwnAndNeverCarriesMakeup(CommissionType type)
    {
        SetCommission(2, type, 50m);
        AddDistribution(2, WeekEnding.AddDays(-7), newMakeup: -300m);
        AddTransaction(10, TransactionCode.Debit, 1_000m, WeekStart);

        var result = await Calculate(2, WeekEnding);

        var d = result.Value!;
        d.PreviousMakeup.Should().Be(-300m, "it is recorded for the statement");
        d.CommissionAmount.Should().Be(-500m, "the agent pays their share of the loss now");
        d.NewMakeup.Should().Be(0m);
        d.NewBalance.Should().Be(-500m);
    }

    // ─── ConfirmDistribution ─────────────────────────────────────────────────

    [Fact]
    public async Task Confirm_LocksTheWeekOnce()
    {
        await Calculate(2, WeekEnding);

        var confirmed = await _sut.ConfirmDistributionAsync(2, WeekEnding.AddHours(9), "boss", CancellationToken.None);
        confirmed.IsSuccess.Should().BeTrue();
        confirmed.Value!.IsConfirmed.Should().BeTrue();
        confirmed.Value.ConfirmedAt.Should().NotBeNull();

        var again = await _sut.ConfirmDistributionAsync(2, WeekEnding, "boss", CancellationToken.None);
        again.ErrorCode.Should().Be("ALREADY_CONFIRMED");
    }

    [Fact]
    public async Task Confirm_BeforeCalculating_IsRefused()
    {
        var result = await _sut.ConfirmDistributionAsync(2, WeekEnding, "boss", CancellationToken.None);

        result.ErrorCode.Should().Be("NOT_CALCULATED");
    }

    [Fact]
    public async Task Confirm_ForUnknownAgent_ReturnsNotFound()
    {
        var result = await _sut.ConfirmDistributionAsync(999, WeekEnding, "boss", CancellationToken.None);

        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    // ─── Makeup, single week and history ─────────────────────────────────────

    [Fact]
    public async Task GetMakeup_WithNoHistory_IsZeroWithNoWeek()
    {
        var result = await _sut.GetMakeupAsync(2, CancellationToken.None);

        result.Value!.CurrentMakeup.Should().Be(0m);
        result.Value.AsOfWeekEnding.Should().BeNull();
        result.Value.AgentLoginName.Should().Be("agent01");
    }

    [Fact]
    public async Task GetMakeup_ReadsTheLatestWeek()
    {
        AddDistribution(2, WeekEnding.AddDays(-7), newMakeup: -10m);
        AddDistribution(2, WeekEnding,             newMakeup: -25m);

        var result = await _sut.GetMakeupAsync(2, CancellationToken.None);

        result.Value!.CurrentMakeup.Should().Be(-25m);
        result.Value.AsOfWeekEnding.Should().Be(WeekEnding);
    }

    [Fact]
    public async Task GetMakeup_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.GetMakeupAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task GetDistribution_MatchesTheWeekByDateIgnoringTime()
    {
        AddDistribution(2, WeekEnding, newMakeup: -5m);

        var found   = await _sut.GetDistributionAsync(2, WeekEnding.AddHours(23), CancellationToken.None);
        var missing = await _sut.GetDistributionAsync(2, WeekEnding.AddDays(-7), CancellationToken.None);
        var noAgent = await _sut.GetDistributionAsync(999, WeekEnding, CancellationToken.None);

        found.Value!.NewMakeup.Should().Be(-5m);
        found.Value.AgentLoginName.Should().Be("agent01");
        missing.ErrorCode.Should().Be("NOT_FOUND");
        noAgent.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task GetDistributionHistory_ReturnsTheNewestWeeksFirstUpToTheLimit()
    {
        for (var week = 0; week < 5; week++)
            AddDistribution(2, WeekEnding.AddDays(-7 * week), newMakeup: -week);
        AddDistribution(4, WeekEnding, newMakeup: -999m);

        var result = await _sut.GetDistributionHistoryAsync(2, weeksBack: 3, CancellationToken.None);

        result.Value!.Select(d => d.WeekEnding).Should().Equal(
            WeekEnding, WeekEnding.AddDays(-7), WeekEnding.AddDays(-14));
        result.Value.Should().OnlyContain(d => d.AgentId == 2);
    }

    [Fact]
    public async Task GetDistributionHistory_ForAnAgentWithoutWeeks_IsEmpty() =>
        (await _sut.GetDistributionHistoryAsync(3, 12, CancellationToken.None)).Value.Should().BeEmpty();

    [Fact]
    public async Task GetDistributionHistory_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.GetDistributionHistoryAsync(999, 12, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    // ─── ListAll ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task ListAll_ReturnsActiveAgentsByLoginWithTheirCounts()
    {
        _db.Agents.Add(new Agent { Id = 5, LoginName = "aaa-retired", IsActive = false, CreatedBy = "seed", ParentAgentId = 1 });
        _db.SaveChanges();

        var result = await _sut.ListAllAsync(CancellationToken.None);

        result.Value!.Select(a => a.LoginName).Should().Equal("agent01", "agent02", "master01", "subagent01");
        var agent01 = result.Value!.Single(a => a.Id == 2);
        agent01.CustomerCount.Should().Be(2, "inactive customers still belong to the agent");
        agent01.SubAgentCount.Should().Be(1);
        agent01.ParentLoginName.Should().Be("master01");
        result.Value!.Single(a => a.Id == 1).SubAgentCount.Should().Be(3, "the retired agent is still a child row");
    }

    // ─── Update / credit limits ──────────────────────────────────────────────

    [Fact]
    public async Task UpdateAgent_ChangesOnlyTheFieldsSent()
    {
        var result = await _sut.UpdateAgentAsync(2, new UpdateAgentRequest { CommissionRate = 35m, UpdatedBy = "boss" },
            CancellationToken.None);

        result.Value!.CommissionRate.Should().Be(35m);
        result.Value.CreditLimitMax.Should().Be(10_000m);
        result.Value.CommissionType.Should().Be("WeeklyProfit");
        result.Value.CustomerCount.Should().Be(2);
        result.Value.SubAgentCount.Should().Be(1);
    }

    [Fact]
    public async Task UpdateAgent_WithEveryField_ChangesThemAll()
    {
        var result = await _sut.UpdateAgentAsync(2, new UpdateAgentRequest
        {
            Name           = "Renamed",
            CreditLimitMax = 9_000m,
            WagerLimitMax  = 900m,
            CommissionType = CommissionType.Split,
            CommissionRate = 25m,
            UpdatedBy      = "boss",
        }, CancellationToken.None);

        var stored = _db.Agents.Find(2)!;
        stored.Name.Should().Be("Renamed");
        stored.CreditLimitMax.Should().Be(9_000m);
        stored.WagerLimitMax.Should().Be(900m);
        stored.CommissionType.Should().Be(CommissionType.Split);
        stored.CommissionRate.Should().Be(25m);
        result.Value!.ParentLoginName.Should().Be("master01");
    }

    [Fact]
    public async Task UpdateAgent_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.UpdateAgentAsync(999, new UpdateAgentRequest(), CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task UpdateCreditLimits_AboveTheParentsMaximum_IsRefused()
    {
        var result = await _sut.UpdateCreditLimitsAsync(3,
            new UpdateAgentCreditLimitsRequest { CreditLimitMax = 10_000.01m, WagerLimitMax = 1m }, CancellationToken.None);

        result.ErrorCode.Should().Be("CREDIT_LIMIT_EXCEEDS_PARENT");
        _db.Agents.Find(3)!.CreditLimitMax.Should().Be(5_000m);
    }

    [Fact]
    public async Task UpdateCreditLimits_EqualToTheParentsMaximum_IsAllowed()
    {
        var result = await _sut.UpdateCreditLimitsAsync(3,
            new UpdateAgentCreditLimitsRequest { CreditLimitMax = 10_000m, WagerLimitMax = 2_000m }, CancellationToken.None);

        result.Value!.CreditLimitMax.Should().Be(10_000m);
        result.Value.WagerLimitMax.Should().Be(2_000m);
    }

    [Fact]
    public async Task UpdateCreditLimits_ForATopLevelAgent_HasNoCeiling()
    {
        var result = await _sut.UpdateCreditLimitsAsync(1,
            new UpdateAgentCreditLimitsRequest { CreditLimitMax = 5_000_000m, WagerLimitMax = 1m }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value!.SubAgentCount.Should().Be(2);
    }

    [Fact]
    public async Task UpdateCreditLimits_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.UpdateCreditLimitsAsync(999, new UpdateAgentCreditLimitsRequest(), CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");

    // ─── Move ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 3)]   // under its grandchild
    [InlineData(2, 3)]   // under its child
    [InlineData(2, 2)]   // under itself
    public async Task MoveAgent_IntoItsOwnSubTree_IsRefused(int agentId, int newParentId)
    {
        var result = await _sut.MoveAgentAsync(agentId, new MoveAgentRequest { NewParentAgentId = newParentId },
            CancellationToken.None);

        result.ErrorCode.Should().Be("CIRCULAR_HIERARCHY");
        _db.Agents.Find(agentId)!.ParentAgentId.Should().NotBe(newParentId);
    }

    [Fact]
    public async Task MoveAgent_UnderASibling_ReportsTheNewParent()
    {
        var result = await _sut.MoveAgentAsync(3, new MoveAgentRequest { NewParentAgentId = 4, UpdatedBy = "boss" },
            CancellationToken.None);

        result.Value!.ParentAgentId.Should().Be(4);
        result.Value.ParentLoginName.Should().Be("agent02");
        result.Value.CustomerCount.Should().Be(1);
    }

    [Fact]
    public async Task MoveAgent_ForUnknownAgentOrParent_ReturnsTheMatchingCode()
    {
        (await _sut.MoveAgentAsync(999, new MoveAgentRequest { NewParentAgentId = 1 }, CancellationToken.None))
            .ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.MoveAgentAsync(3, new MoveAgentRequest { NewParentAgentId = 999 }, CancellationToken.None))
            .ErrorCode.Should().Be("PARENT_NOT_FOUND");
    }

    // ─── Deactivate ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Deactivate_WithAnActiveCustomer_IsRefused()
    {
        var result = await _sut.DeactivateAgentAsync(3, "boss", CancellationToken.None);

        result.ErrorCode.Should().Be("HAS_ACTIVE_CUSTOMERS");
        _db.Agents.Find(3)!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Deactivate_WithAnActiveSubAgent_IsRefused()
    {
        _db.Customers.Find(10)!.IsActive = false;   // agent01's only active customer
        _db.SaveChanges();

        var result = await _sut.DeactivateAgentAsync(2, "boss", CancellationToken.None);

        result.ErrorCode.Should().Be("HAS_ACTIVE_SUBAGENTS");
    }

    [Fact]
    public async Task Deactivate_WithOnlyInactiveCustomersAndSubAgents_Succeeds()
    {
        _db.Customers.Find(10)!.IsActive = false;
        _db.Customers.Find(11)!.IsActive = false;
        _db.Agents.Find(3)!.IsActive     = false;
        _db.SaveChanges();

        var result = await _sut.DeactivateAgentAsync(2, "boss", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        _db.Agents.Find(2)!.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task Deactivate_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.DeactivateAgentAsync(999, "boss", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    // ─── Position ────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetPosition_SumsTheAgentsOwnCustomersOnly()
    {
        var result = await _sut.GetPositionAsync(2, CancellationToken.None);

        var p = result.Value!;
        p.TotalCustomers.Should().Be(2, "subagent01's customer is not agent01's own");
        p.ActiveCustomers.Should().Be(1);
        p.TotalCurrentBalance.Should().Be(50m);
        p.TotalPendingWager.Should().Be(30m);
        p.TotalPendingWagerCount.Should().Be(3);
        p.TotalFreePlay.Should().Be(5m);
        p.TotalCreditLimit.Should().Be(1_500m);
        p.TotalAvailableCredit.Should().Be((1_000m + 100m - 20m) + (500m - 50m - 10m));
    }

    [Fact]
    public async Task GetPosition_ForAnAgentWithoutCustomers_IsAllZero()
    {
        var result = await _sut.GetPositionAsync(1, CancellationToken.None);

        result.Value!.TotalCustomers.Should().Be(0);
        result.Value.TotalCurrentBalance.Should().Be(0m);
    }

    [Fact]
    public async Task GetPosition_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.GetPositionAsync(999, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");

    [Fact]
    public async Task GetPositionSummary_ListsActiveAgentsWithTheirTotals()
    {
        _db.Agents.Find(4)!.IsActive = false;
        _db.SaveChanges();

        var result = await _sut.GetPositionSummaryAsync(CancellationToken.None);

        result.Value!.Select(s => s.LoginName).Should().Equal("agent01", "master01", "subagent01");
        var agent01 = result.Value!.Single(s => s.AgentId == 2);
        agent01.CustomerCount.Should().Be(2);
        agent01.TotalBalance.Should().Be(50m);
        agent01.TotalPending.Should().Be(30m);
        agent01.TotalCreditLimit.Should().Be(1_500m);
        agent01.AgentType.Should().Be("Agent");
    }

    // ─── Figures ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetFigures_GroupsByCustomerInsideTheInclusiveDateRange()
    {
        var from = new DateTime(2026, 11, 23);
        var to   = new DateTime(2026, 11, 25);
        AddTransaction(10, TransactionCode.Credit, 100m, from);                                   // first instant: in
        AddTransaction(10, TransactionCode.Debit,   30m, to.AddDays(1).AddTicks(-1));             // last instant: in
        AddTransaction(10, TransactionCode.Credit,  20m, from, TransactionType.CasinoAdjustment, casino: true);
        AddTransaction(10, TransactionCode.Debit,    5m, from, TransactionType.CasinoAdjustment, casino: true);
        AddTransaction(12, TransactionCode.Credit,  15m, to, TransactionType.FreePlay);
        AddTransaction(10, TransactionCode.Credit, 999m, from.AddTicks(-1));                      // day before: out
        AddTransaction(10, TransactionCode.Credit, 999m, to.AddDays(1));                          // day after: out
        AddTransaction(11, TransactionCode.Credit, 999m, from);                                   // sub-agent's: out
        AddTransaction(13, TransactionCode.Credit, 999m, from, agentId: 4);                       // other agent: out

        var result = await _sut.GetFiguresAsync(2, from.AddHours(10), to.AddHours(1), CancellationToken.None);

        var f = result.Value!;
        f.From.Should().Be(from);
        f.To.Should().Be(to);
        f.TransactionCount.Should().Be(5);
        f.Customers.Select(c => c.LoginName).Should().Equal("alpha", "zulu");

        var zulu = f.Customers.Single(c => c.CustomerId == 10);
        zulu.Credits.Should().Be(120m);
        zulu.Debits.Should().Be(35m);
        zulu.Net.Should().Be(85m);
        zulu.CasinoAdj.Should().Be(15m, "casino credits count up, casino debits down");
        zulu.CurrentBalance.Should().Be(100m);
        zulu.TxCount.Should().Be(4);

        var alpha = f.Customers.Single(c => c.CustomerId == 12);
        alpha.FreePlay.Should().Be(15m);

        f.TotalCredits.Should().Be(135m);
        f.TotalDebits.Should().Be(35m);
        f.NetTransactions.Should().Be(100m);
        f.CasinoAdjustments.Should().Be(15m);
        f.FreePlayIssued.Should().Be(15m);
    }

    [Fact]
    public async Task GetFigures_WithNoActivity_IsEmpty()
    {
        var result = await _sut.GetFiguresAsync(2, WeekStart, WeekEnding, CancellationToken.None);

        result.Value!.Customers.Should().BeEmpty();
        result.Value.TransactionCount.Should().Be(0);
    }

    [Fact]
    public async Task GetFigures_ForUnknownAgent_ReturnsNotFound() =>
        (await _sut.GetFiguresAsync(999, WeekStart, WeekEnding, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
}
