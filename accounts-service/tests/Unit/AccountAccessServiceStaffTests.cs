using AccountsService.Authorization;
using AccountsService.Entities;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>Staff (Employee) logins: whole-book scope from their auth-service permissions.</summary>
public class AccountAccessServiceStaffTests : IDisposable
{
    private readonly Data.AccountsDbContext _db = AccessTestHierarchy.CreateDb();
    private readonly Services.AccountAccessService _sut;
    private Services.AccountAccessService Sut => _sut;

    public AccountAccessServiceStaffTests() =>
        _sut = new Services.AccountAccessService(_db, Microsoft.Extensions.Logging.Abstractions.NullLogger<Services.AccountAccessService>.Instance);

    [Fact]
    public async Task Cashier_ReachesEveryCustomerAndAgent()
    {
        var cashier = TestPrincipals.Cashier();

        (await Sut.GetAccessibleAgentIdsAsync(cashier, default)).Should().BeNull();
        (await Sut.CanAccessCustomersAsync(cashier, [10, 11, 12], default)).Should().BeTrue();
        (await Sut.CanAccessAgentAsync(cashier, 4, default)).Should().BeTrue();
    }

    [Fact]
    public async Task StaffWithAgentPermissionsOnly_SeesAgents_NotCustomers()
    {
        var staff = TestPrincipals.Staff("Auditor", CogPermissions.AgentsRead);

        (await Sut.CanAccessAgentAsync(staff, 4, default)).Should().BeTrue();
        (await Sut.CanAccessCustomerAsync(staff, 10, default)).Should().BeFalse();
    }

    [Fact]
    public async Task StaffWithoutAccountsPermissions_SeesNothing()
    {
        var linesMaker = TestPrincipals.Staff(CogRoles.LinesMaker,
            CogPermissions.LinesRead, CogPermissions.LinesWrite, CogPermissions.WagersRead);

        (await Sut.GetAccessibleAgentIdsAsync(linesMaker, default)).Should().BeEmpty();
        (await Sut.CanAccessCustomerAsync(linesMaker, 10, default)).Should().BeFalse();
        (await Sut.CanAccessAgentAsync(linesMaker, 2, default)).Should().BeFalse();
    }

    [Fact]
    public async Task AgentPermissions_DoNotWidenAnAgentsHierarchy()
    {
        var agent = TestPrincipals.AgentWithPermissions(2, CogPermissions.AccountsRead, CogPermissions.AgentsRead);

        (await Sut.GetAccessibleAgentIdsAsync(agent, default)).Should().BeEquivalentTo([2, 3]);
        (await Sut.CanAccessCustomerAsync(agent, 12, default)).Should().BeFalse();
        Sut.CanCreateTopLevelAgent(agent).Should().BeFalse();
    }

    [Theory]
    [InlineData(TransactionCode.Credit, TransactionType.Cash,             true)]
    [InlineData(TransactionCode.Debit,  TransactionType.Wire,             true)]
    [InlineData(TransactionCode.Credit, TransactionType.CreditAdjustment, false)]
    [InlineData(TransactionCode.Credit, TransactionType.FreePlay,         false)]
    [InlineData(TransactionCode.Debit,  TransactionType.ManualCorrection, false)]
    public void Cashier_PostsDepositsAndWithdrawals_NotAdjustments(TransactionCode code, TransactionType type, bool expected)
    {
        Sut.CanPostTransaction(TestPrincipals.Cashier(), code, type).Should().Be(expected);
    }

    [Fact]
    public void DepositOnlyStaff_CannotWithdraw()
    {
        var teller = TestPrincipals.Staff("Teller", CogPermissions.AccountsRead, CogPermissions.AccountsDeposit);

        Sut.CanPostTransaction(teller, TransactionCode.Credit, TransactionType.Cash).Should().BeTrue();
        Sut.CanPostTransaction(teller, TransactionCode.Debit, TransactionType.Cash).Should().BeFalse();
    }

    [Fact]
    public void AgentManager_PostsAdjustments_AndCreatesTopLevelAgents()
    {
        var manager = TestPrincipals.AgentManager();

        Sut.CanPostTransaction(manager, TransactionCode.Credit, TransactionType.CreditAdjustment).Should().BeTrue();
        Sut.CanCreateTopLevelAgent(manager).Should().BeTrue();
    }

    [Fact]
    public void ReadOnly_PostsNothing()
    {
        var readOnly = TestPrincipals.ReadOnly();

        Sut.CanPostTransaction(readOnly, TransactionCode.Credit, TransactionType.Cash).Should().BeFalse();
        Sut.CanCreateTopLevelAgent(readOnly).Should().BeFalse();
    }

    [Fact]
    public void Agents_And_Admin_PostAnyKind()
    {
        Sut.CanPostTransaction(TestPrincipals.Agent(2), TransactionCode.Credit, TransactionType.CreditAdjustment).Should().BeTrue();
        Sut.CanPostTransaction(TestPrincipals.Admin(), TransactionCode.Debit, TransactionType.ManualCorrection).Should().BeTrue();
        Sut.CanPostTransaction(TestPrincipals.Customer(10), TransactionCode.Credit, TransactionType.Cash).Should().BeFalse();
    }

    [Theory]
    [InlineData(TransactionCode.Credit, TransactionType.Cash,         CogPermissions.AccountsDeposit)]
    [InlineData(TransactionCode.Credit, TransactionType.BankTransfer, CogPermissions.AccountsDeposit)]
    [InlineData(TransactionCode.Debit,  TransactionType.Check,        CogPermissions.AccountsWithdraw)]
    [InlineData(TransactionCode.Credit, TransactionType.Reversal,     CogPermissions.AccountsWrite)]
    [InlineData((TransactionCode)9,     TransactionType.Cash,         CogPermissions.AccountsWrite)]
    public void StaffTransactionRules_NameThePermission(TransactionCode code, TransactionType type, string expected)
    {
        StaffTransactionRules.RequiredPermission(code, type).Should().Be(expected);
    }

    public void Dispose() => _db.Dispose();
}
