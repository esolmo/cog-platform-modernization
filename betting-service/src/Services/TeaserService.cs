using AutoMapper;
using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

/// <summary>
/// The teasers customers can be offered (legacy LinesManager teaser setup), and which ones each
/// customer gets (legacy <c>CustTeaser</c>, see <see cref="TeaserOffering"/>). Changing a teaser
/// never changes a wager already accepted: placement copies its tie rule and pay card into the wager.
/// </summary>
public class TeaserService(
    BettingDbContext db,
    IMapper mapper,
    ICurrentPrincipalAccessor principalAccessor,
    IBettingAccessService access,
    IAccountsDirectoryClient directory,
    ILogger<TeaserService> logger) : ITeaserService
{
    private CogPrincipal Caller => principalAccessor.Current;

    public async Task<IReadOnlyList<TeaserResponse>> GetTeasersAsync(bool includeSuspended, CancellationToken ct)
    {
        // A customer sees only the teasers it can place.
        var teasers = await (Caller.CustomerId is { } ownCustomerId
                ? db.OfferedTo(ownCustomerId).AsNoTracking().Include(t => t.SportRules).Include(t => t.PayCard)
                : WithDetails().Where(t => includeSuspended || !t.IsSuspended))
            .OrderBy(t => t.Name)
            .ToListAsync(ct);
        return mapper.Map<List<TeaserResponse>>(teasers);
    }

    public async Task<Result<TeaserResponse>> GetTeaserAsync(int id, CancellationToken ct)
    {
        var teaser = await WithDetails().FirstOrDefaultAsync(t => t.Id == id, ct);
        return teaser is null
            ? Result<TeaserResponse>.Failure("Teaser not found", "NOT_FOUND")
            : Result<TeaserResponse>.Success(mapper.Map<TeaserResponse>(teaser));
    }

    public async Task<Result<TeaserResponse>> CreateTeaserAsync(CreateTeaserRequest request, CancellationToken ct)
    {
        var sportTypeIds = request.SportRules.Select(r => r.SportTypeId).Distinct().ToList();
        var known = await db.SportTypes.CountAsync(s => sportTypeIds.Contains(s.Id), ct);
        if (known != sportTypeIds.Count)
            return Result<TeaserResponse>.Failure("One or more sport types do not exist.", "INVALID_SPORT");

        var name = request.Name.Trim();
        if (await db.TeaserSpecs.AnyAsync(t => t.Name == name, ct))
            return DuplicateName(name);

        var teaser = new TeaserSpec
        {
            Name        = name,
            Description = request.Description,
            Ties        = request.Ties,
            MinPicks    = request.MinPicks,
            MaxPicks    = request.MaxPicks,
            IsBaseOffering = request.IsBaseOffering,
            SportRules  = request.SportRules.Select(r => new TeaserSportRule
            {
                SportTypeId = r.SportTypeId, ItemType = r.ItemType, Points = r.Points
            }).ToList(),
            PayCard = request.PayCard.Select(p => new TeaserPayCardEntry
            {
                LegsPicked = p.LegsPicked, LegsWon = p.LegsWon, Price = p.Price
            }).ToList()
        };
        db.TeaserSpecs.Add(teaser);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return DuplicateName(name);   // created by a concurrent request since the check above
        }

        logger.LogInformation("Teaser {TeaserId} {Name} ({MinPicks}–{MaxPicks} legs, ties {Ties}) created by {Caller}",
            teaser.Id, teaser.Name, teaser.MinPicks, teaser.MaxPicks, teaser.Ties, principalAccessor.Current.AuditName);
        return Result<TeaserResponse>.Success(mapper.Map<TeaserResponse>(teaser));
    }

    public async Task<Result<TeaserResponse>> SetSuspendedAsync(int id, bool suspended, CancellationToken ct)
    {
        var teaser = await WithDetails(tracked: true).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (teaser is null)
            return Result<TeaserResponse>.Failure("Teaser not found", "NOT_FOUND");

        if (teaser.IsSuspended != suspended)
        {
            teaser.IsSuspended = suspended;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Teaser {TeaserId} {Action} by {Caller}",
                id, suspended ? "suspended" : "offered again", principalAccessor.Current.AuditName);
        }
        return Result<TeaserResponse>.Success(mapper.Map<TeaserResponse>(teaser));
    }

    public async Task<Result<TeaserResponse>> SetBaseOfferingAsync(int id, bool baseOffering, CancellationToken ct)
    {
        var teaser = await WithDetails(tracked: true).FirstOrDefaultAsync(t => t.Id == id, ct);
        if (teaser is null)
            return Result<TeaserResponse>.Failure("Teaser not found", "NOT_FOUND");

        if (teaser.IsBaseOffering != baseOffering)
        {
            teaser.IsBaseOffering = baseOffering;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Teaser {TeaserId} {Action} the base offering by {Caller}",
                id, baseOffering ? "added to" : "removed from", Caller.AuditName);
        }
        return Result<TeaserResponse>.Success(mapper.Map<TeaserResponse>(teaser));
    }

    public async Task<Result<CustomerTeasersResponse>> GetCustomerTeasersAsync(int customerId, CancellationToken ct)
    {
        var found = await FindCustomerAsync(customerId, toChange: false, ct);
        return found.IsSuccess
            ? Result<CustomerTeasersResponse>.Success(await DescribeCustomerAsync(customerId, ct))
            : Result<CustomerTeasersResponse>.Failure(found.Error!, found.ErrorCode);
    }

    public async Task<Result<CustomerTeasersResponse>> SetCustomerTeasersAsync(
        int customerId, SetCustomerTeasersRequest request, CancellationToken ct)
    {
        var found = await FindCustomerAsync(customerId, toChange: true, ct);
        if (!found.IsSuccess)
            return Result<CustomerTeasersResponse>.Failure(found.Error!, found.ErrorCode);

        var requested = request.TeaserIds.Distinct().ToList();
        var known = await db.TeaserSpecs.Where(t => requested.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
        var unknown = requested.Except(known).Order().ToList();
        if (unknown.Count > 0)
            return Result<CustomerTeasersResponse>.Failure(
                $"Teasers not found: {string.Join(", ", unknown)}", "UNKNOWN_TEASER");

        var list = await db.CustomerTeaserLists.Include(l => l.Teasers).FirstOrDefaultAsync(l => l.CustomerId == customerId, ct);
        if (list is null)
        {
            list = new CustomerTeaserList { CustomerId = customerId };
            db.CustomerTeaserLists.Add(list);
        }
        list.UpdatedAt = DateTime.UtcNow;
        list.UpdatedBy = Caller.AuditName;
        foreach (var removed in list.Teasers.Where(t => !requested.Contains(t.TeaserSpecId)).ToList())
            list.Teasers.Remove(removed);
        foreach (var added in requested.Where(id => list.Teasers.All(t => t.TeaserSpecId != id)))
            list.Teasers.Add(new CustomerTeaser { CustomerId = customerId, TeaserSpecId = added });

        if (!await TrySaveAsync(ct))
            return ListChangedConcurrently(customerId);

        logger.LogInformation("Customer {CustomerId} teaser list set to [{TeaserIds}] by {Caller}",
            customerId, string.Join(", ", requested.Order()), Caller.AuditName);
        return Result<CustomerTeasersResponse>.Success(await DescribeCustomerAsync(customerId, ct));
    }

    public async Task<Result<CustomerTeasersResponse>> ClearCustomerTeasersAsync(int customerId, CancellationToken ct)
    {
        var found = await FindCustomerAsync(customerId, toChange: true, ct);
        if (!found.IsSuccess)
            return Result<CustomerTeasersResponse>.Failure(found.Error!, found.ErrorCode);

        var list = await db.CustomerTeaserLists.Include(l => l.Teasers).FirstOrDefaultAsync(l => l.CustomerId == customerId, ct);
        if (list is not null)
        {
            db.CustomerTeaserLists.Remove(list);
            if (!await TrySaveAsync(ct))
                return ListChangedConcurrently(customerId);
            logger.LogInformation("Customer {CustomerId} teaser list removed (base offering) by {Caller}", customerId, Caller.AuditName);
        }
        return Result<CustomerTeasersResponse>.Success(await DescribeCustomerAsync(customerId, ct));
    }

    private async Task<CustomerTeasersResponse> DescribeCustomerAsync(int customerId, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var list = await db.CustomerTeaserLists.AsNoTracking().Include(l => l.Teasers)
            .FirstOrDefaultAsync(l => l.CustomerId == customerId, ct);
        var offered = await db.OfferedTo(customerId).AsNoTracking()
            .Include(t => t.SportRules).Include(t => t.PayCard)
            .OrderBy(t => t.Name)
            .ToListAsync(ct);
        return new CustomerTeasersResponse
        {
            CustomerId      = customerId,
            HasOwnList      = list is not null,
            ListedTeaserIds = list?.Teasers.Select(t => t.TeaserSpecId).Order().ToList() ?? [],
            Offered         = mapper.Map<List<TeaserResponse>>(offered)
        };
    }

    /// <summary>
    /// The customer, if the caller may see it (NOT_FOUND otherwise, as for an unknown customer, so
    /// ids cannot be probed). To change its teasers the caller must be Admin or one of the
    /// customer's agents: a customer may look at its own teasers but not change them (FORBIDDEN).
    /// </summary>
    private async Task<Result<DirectoryCustomer>> FindCustomerAsync(int customerId, bool toChange, CancellationToken ct)
    {
        var lookup = await directory.GetCustomerAsync(customerId, ct);
        if (lookup.Outcome == DirectoryOutcome.Unavailable)
            return AccountsUnavailable();
        if (lookup.Outcome == DirectoryOutcome.NotFound)
            return Result<DirectoryCustomer>.Failure("Customer not found", "NOT_FOUND");
        var customer = lookup.Value!;

        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable();
        if (!scope.CanSeeCustomer(customer.Id, customer.AgentId))
            return Result<DirectoryCustomer>.Failure("Customer not found", "NOT_FOUND");
        if (toChange && !scope.CanSeeAgent(customer.AgentId))
        {
            logger.LogWarning("{Caller} may not change the teasers of customer {CustomerId}", Caller.AuditName, customerId);
            return Result<DirectoryCustomer>.Failure("Only the customer's agent or an administrator can change its teasers.", "FORBIDDEN");
        }
        return Result<DirectoryCustomer>.Success(customer);
    }

    /// <summary>False when another request created or removed the same list meanwhile.</summary>
    private async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 or 547 })
        {
            return false;
        }
    }

    private static Result<CustomerTeasersResponse> ListChangedConcurrently(int customerId) =>
        Result<CustomerTeasersResponse>.Failure(
            $"The teasers of customer {customerId} were changed by another request; reload them and try again.", "CONFLICT");

    private static Result<DirectoryCustomer> AccountsUnavailable() =>
        Result<DirectoryCustomer>.Failure("accounts-service is unavailable; please retry.", "ACCOUNTS_UNAVAILABLE");

    private IQueryable<TeaserSpec> WithDetails(bool tracked = false)
    {
        var query = db.TeaserSpecs.Include(t => t.SportRules).Include(t => t.PayCard);
        return tracked ? query : query.AsNoTracking();
    }

    private static Result<TeaserResponse> DuplicateName(string name) =>
        Result<TeaserResponse>.Failure($"A teaser named {name} already exists.", "DUPLICATE_NAME");
}
