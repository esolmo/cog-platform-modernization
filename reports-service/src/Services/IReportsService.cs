using ReportsService.Models;

namespace ReportsService.Services;

public interface IReportsService
{
    Task<List<WagerActivityRow>> GetWagerActivityAsync(WagerActivityRequest request, CancellationToken ct = default);
    Task<List<ChangedTransactionRow>> GetChangedTransactionsAsync(ChangedTransactionsRequest request, CancellationToken ct = default);
    Task<List<AgentRow>> SearchAgentsAsync(AgentSearchRequest request, CancellationToken ct = default);
    Task<List<CustomerRow>> SearchCustomersAsync(AgentSearchRequest request, CancellationToken ct = default);
    Task<List<PackageTrackerRow>> GetPackageTrackerAsync(PackageTrackerRequest request, CancellationToken ct = default);

    /// <summary>True when <paramref name="agentId"/> is <paramref name="rootAgentId"/> or one of its sub-agents.</summary>
    Task<bool> IsAgentInHierarchyAsync(int rootAgentId, int agentId, CancellationToken ct = default);

    /// <summary>True when the customer belongs to an agent in <paramref name="rootAgentId"/>'s hierarchy.</summary>
    Task<bool> IsCustomerInHierarchyAsync(int rootAgentId, int customerId, CancellationToken ct = default);
}
