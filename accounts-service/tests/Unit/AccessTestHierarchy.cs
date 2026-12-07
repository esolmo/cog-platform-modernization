using AccountsService.Data;
using AccountsService.Entities;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Tests.Unit;

/// <summary>
/// In-memory accounts database for the access tests.
/// Hierarchy: master(1) → agent(2) → sub(3); unrelated agent(4).
/// Customers: 10 under agent 2, 11 under sub 3, 12 under agent 4.
/// </summary>
internal static class AccessTestHierarchy
{
    public static AccountsDbContext CreateDb()
    {
        var db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master", AgentType = AgentType.Master, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent",  AgentType = AgentType.Agent, ParentAgentId = 1, CreatedBy = "seed" },
            new Agent { Id = 3, LoginName = "sub",    AgentType = AgentType.SubAgent, ParentAgentId = 2, CreatedBy = "seed" },
            new Agent { Id = 4, LoginName = "other",  AgentType = AgentType.Agent, CreatedBy = "seed" });
        db.Customers.AddRange(
            NewCustomer(10, agentId: 2), NewCustomer(11, agentId: 3), NewCustomer(12, agentId: 4));
        db.SaveChanges();
        return db;
    }

    private static Customer NewCustomer(int id, int agentId) => new()
    {
        Id = id, LoginName = $"player{id}", AgentId = agentId, CreatedBy = "seed",
        Balance = new CustomerBalance { CustomerId = id },
        Limits  = new CustomerLimits  { CustomerId = id }
    };
}
