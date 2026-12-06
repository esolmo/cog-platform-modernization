using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AccountsService.Tests.Unit;

public class DirectoryServiceTests
{
    private readonly AccountsDbContext _db;
    private readonly DirectoryService _sut;

    public DirectoryServiceTests()
    {
        _db = new AccountsDbContext(new DbContextOptionsBuilder<AccountsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _sut = new DirectoryService(_db);

        // Master (1) → Agent (2) → SubAgent (3); Master (1) → Agent (4); Master (5) alone
        _db.Agents.AddRange(
            new Agent { Id = 1, LoginName = "master01", AgentType = AgentType.Master, CreatedBy = "seed" },
            new Agent { Id = 2, LoginName = "agent01", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 1 },
            new Agent { Id = 3, LoginName = "sub01", AgentType = AgentType.SubAgent, CreatedBy = "seed", ParentAgentId = 2 },
            new Agent { Id = 4, LoginName = "agent02", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 1 },
            new Agent { Id = 5, LoginName = "master02", AgentType = AgentType.Master, CreatedBy = "seed" });
        _db.Customers.AddRange(
            new Customer { Id = 10, LoginName = "active1", AgentId = 3, Status = CustomerStatus.Active, CreatedBy = "seed",
                Limits = new CustomerLimits { MaxStraightWager = 500m, MaxParlayWager = 200m, MaxParlayPayout = 5000m,
                    MaxParlayLegs = 6, MaxTeaserWager = 150m, MaxIfBetWager = 100m, MinimumWager = 5 } },
            new Customer { Id = 11, LoginName = "susp1", AgentId = 3, Status = CustomerStatus.Suspended, CreatedBy = "seed" },
            new Customer { Id = 12, LoginName = "off1", AgentId = 3, Status = CustomerStatus.Active, IsActive = false, CreatedBy = "seed" });
        _db.SaveChanges();
    }

    [Fact]
    public async Task GetCustomer_ReturnsAgentStatusAndLimits()
    {
        var customer = await _sut.GetCustomerAsync(10, default);

        customer.Should().NotBeNull();
        customer!.LoginName.Should().Be("active1");
        customer.AgentId.Should().Be(3);
        customer.Status.Should().Be("Active");
        customer.CanWager.Should().BeTrue();
        customer.WagerLimits.Should().Be(new Cog.ServiceDefaults.Directory.DirectoryWagerLimits(500m, 200m, 5000m, 6, 150m, 100m, 5m));
    }

    [Theory]
    [InlineData(11, "Suspended")]
    [InlineData(12, "Active")]
    public async Task GetCustomer_SuspendedOrDeactivated_CannotWager(int id, string status)
    {
        var customer = await _sut.GetCustomerAsync(id, default);

        customer!.Status.Should().Be(status);
        customer.CanWager.Should().BeFalse();
    }

    [Fact]
    public async Task GetCustomer_WithoutLimits_ReturnsNullLimits_MeaningNoRestriction()
    {
        var customer = await _sut.GetCustomerAsync(11, default);

        customer!.WagerLimits.Should().BeNull("a customer without a limits row is unrestricted, not blocked");
    }

    [Fact]
    public async Task GetCustomer_Unknown_ReturnsNull()
    {
        (await _sut.GetCustomerAsync(999, default)).Should().BeNull();
        (await _sut.GetCustomerByLoginAsync("nobody", default)).Should().BeNull();
    }

    [Fact]
    public async Task GetCustomerByLogin_FindsCustomer()
    {
        (await _sut.GetCustomerByLoginAsync("susp1", default))!.Id.Should().Be(11);
    }

    [Fact]
    public async Task GetAgentSubtree_IncludesAgentAndAllDescendants()
    {
        var subtree = await _sut.GetAgentSubtreeAsync(1, default);

        subtree!.AgentId.Should().Be(1);
        subtree.AgentIds.Should().BeEquivalentTo([1, 2, 3, 4]);
    }

    [Fact]
    public async Task GetAgentSubtree_Leaf_IsJustItself()
    {
        (await _sut.GetAgentSubtreeAsync(3, default))!.AgentIds.Should().Equal(3);
    }

    [Fact]
    public async Task GetAgentSubtree_Unknown_ReturnsNull()
    {
        (await _sut.GetAgentSubtreeAsync(999, default)).Should().BeNull();
    }

    [Fact]
    public async Task GetAgentSubtree_CycleInBadData_Terminates()
    {
        // 20 → 21 → 22 → 20: corrupt data must not loop forever or repeat ids.
        _db.Agents.AddRange(
            new Agent { Id = 20, LoginName = "c20", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 22 },
            new Agent { Id = 21, LoginName = "c21", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 20 },
            new Agent { Id = 22, LoginName = "c22", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 21 });
        await _db.SaveChangesAsync();

        (await _sut.GetAgentSubtreeAsync(20, default))!.AgentIds.Should().Equal(20, 21, 22);
    }

    [Fact]
    public async Task GetAgentAncestry_IsTheAgentThenEachParent_NearestFirst()
    {
        (await _sut.GetAgentAncestryAsync(3, default))!.AgentIds.Should().Equal(3, 2, 1);
        (await _sut.GetAgentAncestryAsync(1, default))!.AgentIds.Should().Equal(1);
        (await _sut.GetAgentAncestryAsync(999, default)).Should().BeNull();
    }

    [Fact]
    public async Task GetAgentAncestry_CycleOrMissingParentInBadData_Terminates()
    {
        _db.Agents.AddRange(
            new Agent { Id = 20, LoginName = "c20", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 22 },
            new Agent { Id = 21, LoginName = "c21", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 20 },
            new Agent { Id = 22, LoginName = "c22", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 21 },
            new Agent { Id = 30, LoginName = "orphan", AgentType = AgentType.Agent, CreatedBy = "seed", ParentAgentId = 777 });
        await _db.SaveChangesAsync();

        (await _sut.GetAgentAncestryAsync(20, default))!.AgentIds.Should().Equal(20, 22, 21);
        (await _sut.GetAgentAncestryAsync(30, default))!.AgentIds.Should().Equal(30);
    }

    [Fact]
    public async Task GetAgentAncestry_ChainDeeperThanCap_StopsAtCap()
    {
        const int firstId = 300;
        for (var i = 0; i <= DirectoryService.MaxDepth + 5; i++)
            _db.Agents.Add(new Agent
            {
                Id = firstId + i, LoginName = $"up{i}", AgentType = AgentType.SubAgent, CreatedBy = "seed",
                ParentAgentId = i == 0 ? null : firstId + i - 1
            });
        await _db.SaveChangesAsync();

        (await _sut.GetAgentAncestryAsync(firstId + DirectoryService.MaxDepth + 5, default))!.AgentIds
            .Should().HaveCount(DirectoryService.MaxDepth + 1);
    }

    [Fact]
    public async Task GetAgentSubtree_ChainDeeperThanCap_StopsAtCap()
    {
        const int firstId = 100;
        for (var i = 0; i <= DirectoryService.MaxDepth + 5; i++)
            _db.Agents.Add(new Agent
            {
                Id = firstId + i, LoginName = $"deep{i}", AgentType = AgentType.SubAgent, CreatedBy = "seed",
                ParentAgentId = i == 0 ? null : firstId + i - 1
            });
        await _db.SaveChangesAsync();

        var subtree = await _sut.GetAgentSubtreeAsync(firstId, default);

        subtree!.AgentIds.Should().HaveCount(DirectoryService.MaxDepth + 1);
    }
}
