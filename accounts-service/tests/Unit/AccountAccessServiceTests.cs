using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>Agents, customers and admins over <see cref="AccessTestHierarchy"/>.</summary>
public class AccountAccessServiceTests : IDisposable
{
    private readonly AccountsDbContext _db;
    private readonly AccountAccessService _sut;

    public AccountAccessServiceTests()
    {
        _db  = AccessTestHierarchy.CreateDb();
        _sut = new AccountAccessService(_db, NullLogger<AccountAccessService>.Instance);
    }

    [Fact]
    public async Task Admin_And_Service_AreUnrestricted()
    {
        (await _sut.GetAccessibleAgentIdsAsync(TestPrincipals.Admin(), default)).Should().BeNull();
        (await _sut.CanAccessCustomerAsync(TestPrincipals.Admin(), 12, default)).Should().BeTrue();
        (await _sut.CanAccessAgentAsync(TestPrincipals.Service(), 4, default)).Should().BeTrue();
    }

    [Fact]
    public async Task Agent_SeesOwnSubtreeOnly()
    {
        var agent = TestPrincipals.Agent(2);

        (await _sut.GetAccessibleAgentIdsAsync(agent, default)).Should().BeEquivalentTo([2, 3]);
        (await _sut.CanAccessAgentAsync(agent, 3, default)).Should().BeTrue();
        (await _sut.CanAccessAgentAsync(agent, 1, default)).Should().BeFalse("a parent is outside the subtree");
        (await _sut.CanAccessAgentAsync(agent, 4, default)).Should().BeFalse();
    }

    [Fact]
    public async Task MasterAgent_SeesWholeHierarchyBelow()
    {
        var master = TestPrincipals.Agent(1, "MasterAgent");

        (await _sut.CanAccessCustomersAsync(master, [10, 11], default)).Should().BeTrue();
        (await _sut.CanAccessCustomerAsync(master, 12, default)).Should().BeFalse();
    }

    [Fact]
    public async Task Agent_CannotTouchAnotherAgentsCustomer_EvenInABatch()
    {
        var agent = TestPrincipals.Agent(2);

        (await _sut.CanAccessCustomerAsync(agent, 11, default)).Should().BeTrue();
        (await _sut.CanAccessCustomersAsync(agent, [10, 12], default)).Should().BeFalse();
    }

    [Fact]
    public async Task Customer_SeesOnlySelf()
    {
        var customer = TestPrincipals.Customer(10);

        (await _sut.CanAccessCustomerAsync(customer, 10, default)).Should().BeTrue();
        (await _sut.CanAccessCustomerAsync(customer, 11, default)).Should().BeFalse();
        (await _sut.CanAccessAgentAsync(customer, 2, default)).Should().BeFalse();
    }

    [Fact]
    public async Task EmployeeWithoutAdmin_SeesNothing()
    {
        var employee = TestPrincipals.Employee();

        (await _sut.CanAccessCustomerAsync(employee, 10, default)).Should().BeFalse();
        (await _sut.GetAccessibleAgentIdsAsync(employee, default)).Should().BeEmpty();
    }

    public void Dispose() => _db.Dispose();
}
