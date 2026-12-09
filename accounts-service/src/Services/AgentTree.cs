namespace AccountsService.Services;

/// <summary>An agent and its parent, the only part of an agent the hierarchy walk needs.</summary>
public readonly record struct AgentEdge(int Id, int? ParentAgentId);

/// <summary>Walks the agent hierarchy (replaces the legacy fn_GetSubAgentHierarchyByID).</summary>
public static class AgentTree
{
    /// <summary>
    /// <paramref name="rootAgentId"/> and every agent below it, breadth first. A corrupt cyclic
    /// hierarchy is walked once.
    /// </summary>
    public static IReadOnlyList<int> Subtree(IEnumerable<AgentEdge> edges, int rootAgentId)
    {
        var childrenByParent = edges
            .Where(e => e.ParentAgentId.HasValue)
            .ToLookup(e => e.ParentAgentId!.Value, e => e.Id);
        var seen = new HashSet<int>();
        var order = new List<int>();
        var queue = new Queue<int>([rootAgentId]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!seen.Add(current)) continue;
            order.Add(current);
            foreach (var child in childrenByParent[current])
                queue.Enqueue(child);
        }
        return order;
    }
}
