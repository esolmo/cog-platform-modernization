using System.Collections.Concurrent;
using Cog.ServiceDefaults.Directory;

namespace BettingService.Tests;

/// <summary>
/// In-memory stand-in for accounts-service's directory: customers and the agent tree, by
/// accounts-service id. Set <see cref="Available"/> to false to simulate an outage.
/// </summary>
internal sealed class FakeAccountsDirectory : IAccountsDirectoryClient
{
    public static readonly DirectoryWagerLimits DefaultLimits = new(
        MaxStraight: 500m, MaxParlay: 500m, MaxParlayPayout: 0m, MaxParlayLegs: 8, MaxTeaser: 500m, MaxIfBet: 500m, MinWager: 5m);

    private readonly ConcurrentDictionary<int, DirectoryCustomer> _customers = new();
    private readonly ConcurrentDictionary<int, int?> _agentParents = new();

    public bool Available { get; set; } = true;

    /// <summary>False: only ancestry lookups are unavailable (customers still answer).</summary>
    public bool AncestryAvailable { get; set; } = true;

    public FakeAccountsDirectory AddAgent(int agentId, int? parentAgentId = null)
    {
        _agentParents[agentId] = parentAgentId;
        return this;
    }

    public FakeAccountsDirectory AddCustomer(int customerId, string loginName, int agentId, bool canWager = true,
        DirectoryWagerLimits? limits = null, bool noLimits = false)
    {
        _agentParents.TryAdd(agentId, null);
        _customers[customerId] = new DirectoryCustomer(customerId, loginName, agentId,
            canWager ? "Active" : "Suspended", canWager, noLimits ? null : limits ?? DefaultLimits);
        return this;
    }

    public void MoveCustomer(int customerId, int newAgentId) =>
        _customers[customerId] = _customers[customerId] with { AgentId = newAgentId };

    public void Clear()
    {
        _customers.Clear();
        _agentParents.Clear();
        Available = true;
        AncestryAvailable = true;
    }

    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerAsync(int customerId, CancellationToken ct) =>
        Task.FromResult(!Available ? DirectoryLookup<DirectoryCustomer>.Unavailable
            : _customers.TryGetValue(customerId, out var c) ? DirectoryLookup<DirectoryCustomer>.Found(c)
            : DirectoryLookup<DirectoryCustomer>.NotFound);

    public Task<DirectoryLookup<DirectoryCustomer>> GetCustomerByLoginAsync(string loginName, CancellationToken ct) =>
        Task.FromResult(!Available ? DirectoryLookup<DirectoryCustomer>.Unavailable
            : _customers.Values.FirstOrDefault(c => string.Equals(c.LoginName, loginName, StringComparison.OrdinalIgnoreCase)) is { } c
                ? DirectoryLookup<DirectoryCustomer>.Found(c)
                : DirectoryLookup<DirectoryCustomer>.NotFound);

    public Task<DirectoryLookup<DirectoryAgentSubtree>> GetAgentSubtreeAsync(int agentId, CancellationToken ct)
    {
        if (!Available) return Task.FromResult(DirectoryLookup<DirectoryAgentSubtree>.Unavailable);
        if (!_agentParents.ContainsKey(agentId)) return Task.FromResult(DirectoryLookup<DirectoryAgentSubtree>.NotFound);

        var subtree = new List<int>();
        var queue = new Queue<int>([agentId]);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            if (subtree.Contains(id)) continue;
            subtree.Add(id);
            foreach (var child in _agentParents.Where(p => p.Value == id).Select(p => p.Key)) queue.Enqueue(child);
        }
        return Task.FromResult(DirectoryLookup<DirectoryAgentSubtree>.Found(new DirectoryAgentSubtree(agentId, subtree)));
    }

    public Task<DirectoryLookup<DirectoryAgentAncestry>> GetAgentAncestryAsync(int agentId, CancellationToken ct)
    {
        if (!Available || !AncestryAvailable) return Task.FromResult(DirectoryLookup<DirectoryAgentAncestry>.Unavailable);
        if (!_agentParents.ContainsKey(agentId)) return Task.FromResult(DirectoryLookup<DirectoryAgentAncestry>.NotFound);

        var chain = new List<int> { agentId };
        while (_agentParents.TryGetValue(chain[^1], out var parent) && parent is { } id && !chain.Contains(id))
            chain.Add(id);
        return Task.FromResult(DirectoryLookup<DirectoryAgentAncestry>.Found(new DirectoryAgentAncestry(agentId, chain)));
    }
}
