using BettingService.Data;
using BettingService.Entities;

namespace BettingService.Services;

/// <summary>Which teasers a customer is offered: the one rule placement and the teaser listings share.</summary>
public static class TeaserOffering
{
    /// <summary>
    /// The teasers <paramref name="customerId"/> may place: never a suspended one; from the
    /// customer's own list if it has one (even an empty list), otherwise the base offering.
    /// </summary>
    public static IQueryable<TeaserSpec> OfferedTo(this BettingDbContext db, int customerId) =>
        db.TeaserSpecs.Where(t => !t.IsSuspended
            && (db.CustomerTeaserLists.Any(l => l.CustomerId == customerId)
                ? db.CustomerTeasers.Any(c => c.CustomerId == customerId && c.TeaserSpecId == t.Id)
                : t.IsBaseOffering));
}
