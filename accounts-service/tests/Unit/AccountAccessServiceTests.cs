using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Hierarchy used: master(1) → agent(2) → sub(3); unrelated agent(4).
/// Customers: 10 under agent 2, 11 under sub 3, 12 under agent 4.
/// </summary>
public class AccountAccessServiceTests : IDisposable
{
    private readonly AccountsDbContext _db;
    private readonly AccountAccessService _sut;

    /// <summary>The service over the seeded hierarchy, for the staff tests.</summary>
    internal AccountAccessService Sut => _sut;

    public AccountAccessServiceTests()
    {
        _db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new AccountAccessService(_db, NullLogger<AccountAccessService>.Instance);

        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master", AgentType = AgentType.Master, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent",  AgentType = AgentType.Agent, ParentAgentId = 1, CreatedBy = "seed" },
            new Agent { Id = 3, LoginName = "sub",    AgentType = AgentType.SubAgent, ParentAgentId = 2, CreatedBy = "seed" },
            new Agent { Id = 4, LoginName = "other",  AgentType = AgentType.Agent, CreatedBy = "seed" });
        _db.Customers.AddRange(
            NewCustomer(10, agentId: 2), NewCustomer(11, agentId: 3), NewCustomer(12, agentId: 4));
        _db.SaveChanges();
    }

    private static Customer NewCustomer(int id, int agentId) => new()
    {
        Id = id, LoginName = $"player{id}", AgentId = agentId, CreatedBy = "seed",
        Balance = new CustomerBalance { CustomerId = id },
        Limits  = new CustomerLimits  { CustomerId = id }
    };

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
