using AutoMapper;
using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

/// <summary>
/// The teasers customers can be offered (legacy LinesManager teaser setup). Changing a teaser
/// never changes a wager already accepted: placement copies its tie rule and pay card into the wager.
/// </summary>
public class TeaserService(
    BettingDbContext db,
    IMapper mapper,
    ICurrentPrincipalAccessor principalAccessor,
    ILogger<TeaserService> logger) : ITeaserService
{
    public async Task<IReadOnlyList<TeaserResponse>> GetTeasersAsync(bool includeSuspended, CancellationToken ct)
    {
        var teasers = await WithDetails()
            .Where(t => includeSuspended || !t.IsSuspended)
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

    private IQueryable<TeaserSpec> WithDetails(bool tracked = false)
    {
        var query = db.TeaserSpecs.Include(t => t.SportRules).Include(t => t.PayCard);
        return tracked ? query : query.AsNoTracking();
    }

    private static Result<TeaserResponse> DuplicateName(string name) =>
        Result<TeaserResponse>.Failure($"A teaser named {name} already exists.", "DUPLICATE_NAME");
}
