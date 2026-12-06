using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;

namespace BettingService.Services;

public interface ITeaserService
{
    /// <summary>
    /// The teasers, by name: only those not suspended unless <paramref name="includeSuspended"/>.
    /// A customer gets only the teasers offered to it.
    /// </summary>
    Task<IReadOnlyList<TeaserResponse>> GetTeasersAsync(bool includeSuspended, CancellationToken ct);
    Task<Result<TeaserResponse>> GetTeaserAsync(int id, CancellationToken ct);
    Task<Result<TeaserResponse>> CreateTeaserAsync(CreateTeaserRequest request, CancellationToken ct);

    /// <summary>Suspends or offers a teaser again. Wagers already accepted keep their terms.</summary>
    Task<Result<TeaserResponse>> SetSuspendedAsync(int id, bool suspended, CancellationToken ct);

    /// <summary>Puts a teaser in or out of the base offering (customers without a list of their own).</summary>
    Task<Result<TeaserResponse>> SetBaseOfferingAsync(int id, bool baseOffering, CancellationToken ct);

    /// <summary>The teasers a customer is offered. The customer itself, its agents and Admin may look.</summary>
    Task<Result<CustomerTeasersResponse>> GetCustomerTeasersAsync(int customerId, CancellationToken ct);

    /// <summary>Gives a customer its own teaser list. Its agents and Admin only.</summary>
    Task<Result<CustomerTeasersResponse>> SetCustomerTeasersAsync(int customerId, SetCustomerTeasersRequest request, CancellationToken ct);

    /// <summary>Removes a customer's own list: it gets the base offering again. Its agents and Admin only.</summary>
    Task<Result<CustomerTeasersResponse>> ClearCustomerTeasersAsync(int customerId, CancellationToken ct);
}
