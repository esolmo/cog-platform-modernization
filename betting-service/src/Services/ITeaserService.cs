using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;

namespace BettingService.Services;

public interface ITeaserService
{
    /// <summary>The teasers, by name: only those offered unless <paramref name="includeSuspended"/>.</summary>
    Task<IReadOnlyList<TeaserResponse>> GetTeasersAsync(bool includeSuspended, CancellationToken ct);
    Task<Result<TeaserResponse>> GetTeaserAsync(int id, CancellationToken ct);
    Task<Result<TeaserResponse>> CreateTeaserAsync(CreateTeaserRequest request, CancellationToken ct);

    /// <summary>Suspends or offers a teaser again. Wagers already accepted keep their terms.</summary>
    Task<Result<TeaserResponse>> SetSuspendedAsync(int id, bool suspended, CancellationToken ct);
}
