using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Agents: master 1 → agent 2 → agent 3; unrelated agent 9.
/// Players: amy (11) under agent 2, bob (12) under agent 3, zed (19) under agent 9.
/// </summary>
public sealed class AgentTransactionsTests : IDisposable
{
    private static readonly DateTimeOffset Monday = new(2026, 12, 7, 0, 0, 0, TimeSpan.FromHours(-5));
    private static readonly DateTimeOffset NextMonday = Monday.AddDays(7);

    private readonly AccountsDbContext _db;
    private readonly TransactionService _sut;
    private int _nextId = 1;

    public AgentTransactionsTests()
    {
        _db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new TransactionService(_db, NullLogger<TransactionService>.Instance);
        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master01", AgentType = AgentType.Master, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent02", AgentType = AgentType.Agent, ParentAgentId = 1, CreatedBy = "seed" },
            new Agent { Id = 3, LoginName = "agent03", AgentType = AgentType.Agent, ParentAgentId = 2, CreatedBy = "seed" },
            new Agent { Id = 9, LoginName = "agent09", AgentType = AgentType.Agent, CreatedBy = "seed" });
        _db.Customers.AddRange(
            new Customer { Id = 11, LoginName = "amy", AgentId = 2, CreatedBy = "seed" },
            new Customer { Id = 12, LoginName = "bob", AgentId = 3, CreatedBy = "seed" },
            new Customer { Id = 19, LoginName = "zed", AgentId = 9, CreatedBy = "seed" });
        _db.SaveChanges();
    }

    public void Dispose() => _db.Dispose();

    private void Txn(int customerId, TransactionCode code, TransactionType type, decimal amount, DateTimeOffset at) =>
        _db.CustomerTransactions.Add(new CustomerTransaction
        {
            Id = _nextId++, CustomerId = customerId, AgentId = 0, Code = code, Type = type, Amount = amount,
            EnteredBy = "cashier", TransactionDate = at.UtcDateTime,
        });

    private async Task SeedWeekAsync()
    {
        Txn(11, TransactionCode.Credit, TransactionType.Wire, 500m, Monday.AddHours(9));             // deposit
        Txn(11, TransactionCode.Debit, TransactionType.Cash, 200m, Monday.AddDays(1));               // withdrawal
        Txn(11, TransactionCode.Credit, TransactionType.WagerSettlement, 90m, Monday.AddDays(2));     // never listed
        Txn(12, TransactionCode.Credit, TransactionType.FreePlay, 25m, Monday.AddDays(3));            // free play
        Txn(12, TransactionCode.Debit, TransactionType.ManualCorrection, 10m, Monday.AddDays(4));     // adjustment
        Txn(19, TransactionCode.Credit, TransactionType.Wire, 1000m, Monday.AddDays(1));              // another hierarchy
        Txn(11, TransactionCode.Credit, TransactionType.Wire, 70m, Monday.AddSeconds(-1));            // the week before
        Txn(11, TransactionCode.Credit, TransactionType.Wire, 80m, NextMonday);                       // the week after
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task ListsTheSubtreesNonWagerTransactions_NewestFirst_WithTotalsAndWho()
    {
        await SeedWeekAsync();

        var result = await _sut.GetAgentTransactionsAsync(1, new AgentTransactionFilter(Monday, NextMonday), 1, 50, default);

        result.IsSuccess.Should().BeTrue(result.Error);
        var report = result.Value!;
        report.Items.Select(t => (t.CustomerLoginName, t.Category, t.Amount)).Should().Equal(
            ("bob", "Adjustment", 10m), ("bob", "FreePlay", 25m), ("amy", "Withdrawal", 200m), ("amy", "Deposit", 500m));
        report.Items[0].AgentId.Should().Be(3);
        report.Items[0].AgentLoginName.Should().Be("agent03");
        report.Items[0].EnteredBy.Should().Be("cashier");
        report.TotalCount.Should().Be(4);
        report.TotalCredits.Should().Be(525m);
        report.TotalDebits.Should().Be(210m);
    }

    [Fact]
    public async Task NarrowsToASubAgent_APlayer_AndCategories()
    {
        await SeedWeekAsync();

        (await _sut.GetAgentTransactionsAsync(3, new AgentTransactionFilter(Monday, NextMonday), 1, 50, default))
            .Value!.Items.Select(t => t.CustomerLoginName).Should().Equal("bob", "bob");
        (await _sut.GetAgentTransactionsAsync(1, new AgentTransactionFilter(Monday, NextMonday, CustomerId: 11), 1, 50, default))
            .Value!.Items.Select(t => t.Category).Should().Equal("Withdrawal", "Deposit");
        var moneyOnly = await _sut.GetAgentTransactionsAsync(1,
            new AgentTransactionFilter(Monday, NextMonday, Categories: [TransactionCategory.Deposit, TransactionCategory.Adjustment]), 1, 50, default);
        moneyOnly.Value!.Items.Select(t => t.Category).Should().Equal("Adjustment", "Deposit");
        moneyOnly.Value.TotalCredits.Should().Be(500m);
        moneyOnly.Value.TotalDebits.Should().Be(10m);
        (await _sut.GetAgentTransactionsAsync(1,
            new AgentTransactionFilter(Monday, NextMonday, Categories: [TransactionCategory.Withdrawal, TransactionCategory.FreePlay]), 1, 50, default))
            .Value!.Items.Select(t => t.Category).Should().Equal("FreePlay", "Withdrawal");
    }

    [Fact]
    public async Task PagesButTotalsEverythingMatched()
    {
        await SeedWeekAsync();

        var page2 = await _sut.GetAgentTransactionsAsync(1, new AgentTransactionFilter(Monday, NextMonday), 2, 3, default);

        page2.Value!.Items.Select(t => t.Amount).Should().Equal(500m);
        page2.Value.Page.Should().Be(2);
        page2.Value.PageSize.Should().Be(3);
        page2.Value.TotalCount.Should().Be(4);
        page2.Value.TotalCredits.Should().Be(525m);
    }

    [Fact]
    public async Task RefusesAnUnknownAgentAndABadPeriod()
    {
        (await _sut.GetAgentTransactionsAsync(404, new AgentTransactionFilter(Monday, NextMonday), 1, 50, default))
            .ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetAgentTransactionsAsync(1, new AgentTransactionFilter(NextMonday, Monday), 1, 50, default))
            .Error.Should().Be("'to' must be after 'from'.");
        (await _sut.GetAgentTransactionsAsync(1, new AgentTransactionFilter(Monday, Monday.AddDays(94)), 1, 50, default))
            .ErrorCode.Should().Be("INVALID_REQUEST");
    }

    [Theory]
    [InlineData(TransactionCode.Credit, TransactionType.Wire, TransactionCategory.Deposit)]
    [InlineData(TransactionCode.Credit, TransactionType.Check, TransactionCategory.Deposit)]
    [InlineData(TransactionCode.Debit, TransactionType.BankTransfer, TransactionCategory.Withdrawal)]
    [InlineData(TransactionCode.Debit, TransactionType.FreePlay, TransactionCategory.FreePlay)]
    [InlineData(TransactionCode.Credit, TransactionType.CreditAdjustment, TransactionCategory.Adjustment)]
    [InlineData(TransactionCode.Debit, TransactionType.CasinoAdjustment, TransactionCategory.Adjustment)]
    [InlineData(TransactionCode.Credit, TransactionType.Reversal, TransactionCategory.Adjustment)]
    public void CategoryOf_SortsEachTypeIntoItsCategory(TransactionCode code, TransactionType type, TransactionCategory expected) =>
        AgentTransactionFilter.CategoryOf(code, type).Should().Be(expected);

    [Fact]
    public void CategoryOf_LeavesOutWagerSettlements() =>
        AgentTransactionFilter.CategoryOf(TransactionCode.Credit, TransactionType.WagerSettlement).Should().BeNull();

    [Fact]
    public void TryParseCategories_ReadsACommaSeparatedListInAnyCase()
    {
        AgentTransactionFilter.TryParseCategories(" deposit, FreePlay ,deposit", out var parsed).Should().BeTrue();
        parsed.Should().BeEquivalentTo([TransactionCategory.Deposit, TransactionCategory.FreePlay]);
        AgentTransactionFilter.TryParseCategories(null, out var all).Should().BeTrue();
        all.Should().BeEmpty();
        AgentTransactionFilter.TryParseCategories("Deposit,Bribe", out _).Should().BeFalse();
        AgentTransactionFilter.TryParseCategories("7", out _).Should().BeFalse();
    }

    [Fact]
    public void AgentTree_WalksTheSubtreeOnce_EvenWhenCyclic()
    {
        AgentEdge[] edges = [new(1, null), new(2, 1), new(3, 2), new(4, 1), new(5, 3), new(3, 5), new(9, null)];

        AgentTree.Subtree(edges, 1).Should().Equal(1, 2, 4, 3, 5);
        AgentTree.Subtree(edges, 9).Should().Equal(9);
    }
}
