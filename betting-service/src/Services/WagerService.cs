using System.Security.Cryptography;
using System.Text;
using AutoMapper;
using BettingService.Data;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using Cog.Domain.Common;
using BettingService.Entities;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Ledger;
using Cog.ServiceDefaults.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BettingService.Services;

/// <summary>
/// Wager placement, grading and cancellation.
/// <para>
/// Customers, their status and wager limits, and the agent tree belong to accounts-service and
/// are read through its directory (review finding #20): every customer and agent id here is an
/// accounts-service id. If accounts-service cannot answer, the request fails with
/// <c>ACCOUNTS_UNAVAILABLE</c> (503); nothing is guessed.
/// </para>
/// <para>
/// Money: placement puts a hold on the customer's funds in accounts-service (credit check
/// included), grading settles the hold with the net result, cancellation releases it. The
/// ledger reference is derived from the wager's ticket number, so every call is idempotent.
/// </para>
/// </summary>
public class WagerService(
    BettingDbContext db,
    IMapper mapper,
    ICurrentPrincipalAccessor principalAccessor,
    IBettingAccessService access,
    IAccountsLedgerClient ledger,
    IAccountsDirectoryClient directory,
    TimeProvider clock,
    ILogger<WagerService> logger) : IWagerService
{
    private CogPrincipal Caller => principalAccessor.Current;

    public async Task<Result<WagerResponse>> CreateWagerAsync(
        CreateWagerRequest request, CancellationToken ct)
    {
        if (!WagerPricing.SupportedWagerTypes.Contains(request.WagerType))
            return Fail("NOT_SUPPORTED", $"{request.WagerType} wagers are not available yet.");

        var found = await FindCustomerForCallerAsync(request.CustomerId, ct);
        if (!found.IsSuccess)
            return Fail(found.ErrorCode!, found.Error!);
        var customer = found.Value!;

        // Idempotent replay (only ever for the same customer).
        if (request.IdempotencyKey is not null)
        {
            var existing = await FindByIdempotencyKeyAsync(request.IdempotencyKey, ct);
            if (existing is not null)
                return existing.CustomerId == request.CustomerId
                    ? Result<WagerResponse>.Success(mapper.Map<WagerResponse>(existing))
                    : Fail("IDEMPOTENCY_KEY_REUSED", "This idempotency key was used for another customer.");
        }

        var priced = await PriceAsync(request, customer, ct);
        if (!priced.IsSuccess)
            return Fail(priced.ErrorCode!, priced.Error!);
        var (periods, legs, winAmount, holdAmount, teaserTerms) = priced.Value!;

        var ticketNumber = CreateTicketNumber(customer.Id, request.IdempotencyKey);
        var reference    = LedgerReference(ticketNumber);

        // 1) Reserve the money. accounts-service performs the authoritative credit check.
        var hold = await ledger.HoldAsync(reference, LedgerCustomer.ById(customer.Id),
            holdAmount, $"Wager {ticketNumber}", ct);
        if (!hold.IsSuccess)
        {
            return hold.Outcome switch
            {
                LedgerOutcome.InsufficientCredit => Fail("INSUFFICIENT_CREDIT", hold.Error ?? "Insufficient credit."),
                LedgerOutcome.Unavailable        => Fail("ACCOUNTS_UNAVAILABLE", "The wager could not be placed right now; please retry."),
                _                                => Fail("LEDGER_REJECTED", hold.Error ?? "The wager was refused by accounts.")
            };
        }

        // 2) Record the wager. If that fails, give the money back.
        var wager = new Wager
        {
            CustomerId        = customer.Id,
            AgentId           = customer.AgentId,      // the customer's agent at placement
            CustomerLoginName = customer.LoginName,
            WagerType      = request.WagerType,
            RiskAmount     = holdAmount,               // a reverse risks the stake on each of its if-bets
            WinAmount      = winAmount,
            IdempotencyKey = request.IdempotencyKey,
            TicketNumber   = ticketNumber,
            Teaser         = teaserTerms,
            ContinueOnPush = ContinuesOnPush(request),
            PlacedBy       = Caller.AuditName,
            Items = request.Items.Select((item, index) => new WagerItem
            {
                GamePeriodId        = item.GamePeriodId,
                ItemType            = item.ItemType,
                Side                = item.Side,
                LegNumber           = index + 1,
                LineAtTimeOfWager   = legs[index].Line,
                PointsAtTimeOfWager = legs[index].Points,
                RiskAmount          = legs[index].RiskAmount,
                WinAmount           = legs[index].WinAmount
            }).ToList()
        };

        db.Wagers.Add(wager);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (request.IdempotencyKey is not null && IsUniqueConstraintViolation(ex))
        {
            // A concurrent request with the same key won the race. Its hold used the same
            // reference, so the money was reserved once; return the winner's wager.
            db.ChangeTracker.Clear();
            var winner = await FindByIdempotencyKeyAsync(request.IdempotencyKey, ct);
            if (winner is null) throw;
            return Result<WagerResponse>.Success(mapper.Map<WagerResponse>(winner));
        }
        catch
        {
            var release = await ledger.ReleaseAsync(reference, CancellationToken.None);
            logger.LogError("Saving wager {Ticket} failed; hold release {Outcome}", ticketNumber, release.Outcome);
            throw;
        }

        logger.LogInformation(
            "Wager {WagerId} ({Ticket}) {WagerType} risk {Risk:F2} to win {Win:F2} placed by {Caller} for customer {CustomerId}",
            wager.Id, ticketNumber, wager.WagerType, wager.RiskAmount, wager.WinAmount, Caller.AuditName, customer.Id);

        foreach (var item in wager.Items)
            item.GamePeriod = periods[item.GamePeriodId];
        return Result<WagerResponse>.Success(mapper.Map<WagerResponse>(wager));
    }

    public async Task<Result<WagerQuoteResponse>> QuoteWagerAsync(CreateWagerRequest request, CancellationToken ct)
    {
        if (!WagerPricing.SupportedWagerTypes.Contains(request.WagerType))
            return Result<WagerQuoteResponse>.Failure($"{request.WagerType} wagers are not available yet.", "NOT_SUPPORTED");

        var found = await FindCustomerForCallerAsync(request.CustomerId, ct);
        if (!found.IsSuccess)
            return Result<WagerQuoteResponse>.Failure(found.Error!, found.ErrorCode);

        var priced = await PriceAsync(request, found.Value!, ct);
        if (!priced.IsSuccess)
            return Result<WagerQuoteResponse>.Failure(priced.Error!, priced.ErrorCode);
        var (_, legs, winAmount, holdAmount, teaserTerms) = priced.Value!;

        return Result<WagerQuoteResponse>.Success(new WagerQuoteResponse
        {
            CustomerId     = request.CustomerId,
            WagerType      = request.WagerType,
            RiskAmount     = holdAmount,
            WinAmount      = winAmount,
            Teaser         = teaserTerms is null ? null : mapper.Map<TeaserTermsResponse>(teaserTerms),
            ContinueOnPush = ContinuesOnPush(request),
            Items = request.Items.Select((item, index) => new WagerQuoteItemResponse
            {
                GamePeriodId        = item.GamePeriodId,
                ItemType            = item.ItemType,
                Side                = item.Side,
                LineAtTimeOfWager   = legs[index].Line,
                PointsAtTimeOfWager = legs[index].Points,
                RiskAmount          = legs[index].RiskAmount,
                WinAmount           = legs[index].WinAmount
            }).ToList()
        });
    }

    /// <summary>The customer, if it exists and the caller may wager for it (an unknown and a hidden customer both answer NOT_FOUND).</summary>
    private async Task<Result<DirectoryCustomer>> FindCustomerForCallerAsync(int customerId, CancellationToken ct)
    {
        var lookup = await directory.GetCustomerAsync(customerId, ct);
        if (lookup.Outcome == DirectoryOutcome.Unavailable)
            return AccountsUnavailable<DirectoryCustomer>();
        if (lookup.Outcome == DirectoryOutcome.NotFound)
            return Result<DirectoryCustomer>.Failure("Customer not found", "NOT_FOUND");
        var customer = lookup.Value!;

        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable<DirectoryCustomer>();
        if (!scope.CanWagerFor(customer.Id, customer.AgentId))
        {
            // Same answer as an unknown customer, so callers cannot probe which customer ids exist.
            // Staff who only view wagers (Wagers.Read) land here too: they place none.
            logger.LogWarning("Wager refused: {Caller} may not wager for customer {CustomerId}", Caller.AuditName, customer.Id);
            return Result<DirectoryCustomer>.Failure("Customer not found", "NOT_FOUND");
        }
        return Result<DirectoryCustomer>.Success(customer);
    }

    /// <summary>A leg as accepted: its price, its points (teased for a teaser), and for an if-bet its own amounts.</summary>
    /// <param name="Line">Null only for a teaser leg on a market with no posted price.</param>
    private sealed record PricedLeg(decimal? Line, decimal? Points, decimal? RiskAmount, decimal? WinAmount);

    /// <param name="HoldAmount">What placement holds and the wager risks: the stake, or for a reverse the stake on each of its if-bets.</param>
    private sealed record PricedWager(
        Dictionary<int, GamePeriod> Periods, List<PricedLeg> Legs, decimal WinAmount, decimal HoldAmount, TeaserTerms? Teaser);

    /// <summary>An action reverse always continues on a push or no action; an if-bet and a win reverse choose.</summary>
    private static bool ContinuesOnPush(CreateWagerRequest request) => request.WagerType switch
    {
        WagerType.ActionReverse                 => true,
        WagerType.IfBet or WagerType.Reverse    => request.ContinueOnPush,
        _                                       => false
    };

    /// <summary>
    /// Every check placement makes before money moves, and the price: each leg at the lines the
    /// customer's agent offers (its shade, if any). Placing and quoting share it, so a quote is
    /// exactly what placing the same wager now would accept.
    /// <list type="bullet">
    ///   <item>Teaser: the teaser must be offered to this customer (<see cref="TeaserOffering"/>) and take this many legs; each leg's sport and
    ///         market must be teasable; its points are teased; the price is the pay card's for all
    ///         legs winning, and the card for this many legs is recorded with the wager.</item>
    ///   <item>If-bet: every leg risks the stake and wins its straight price. The stake is also
    ///         the most the chain can lose (a loss ends it; a win before a loss only offsets it),
    ///         so it is what placement holds.</item>
    ///   <item>Reverse: every ordered pair of legs is a two-leg if-bet risking the stake, so the
    ///         wager risks and holds the stake times n·(n−1); each leg records its straight amounts.</item>
    /// </list>
    /// </summary>
    private async Task<Result<PricedWager>> PriceAsync(CreateWagerRequest request, DirectoryCustomer customer, CancellationToken ct)
    {
        static Result<PricedWager> Refuse(string code, string message) => Result<PricedWager>.Failure(message, code);

        if (!customer.CanWager)
            return Refuse("CUSTOMER_INACTIVE", "Customer account is not active");

        var limitCheck = ValidateWagerLimits(customer.WagerLimits, request);
        if (!limitCheck.IsSuccess)
            return Refuse(limitCheck.ErrorCode!, limitCheck.Error!);

        if (request.Items.Select(i => i.GamePeriodId).Distinct().Count() != request.Items.Count)
            return Refuse("DUPLICATE_LEG", "A wager cannot contain the same game period twice.");

        // The customer's agent and the agents above it: the nearest one's shade prices the customer.
        var agentChain = await AgentChainAsync(directory, customer.AgentId, ct);
        if (agentChain is null)
            return Refuse("ACCOUNTS_UNAVAILABLE", "accounts-service is unavailable; please retry.");

        var periodIds = request.Items.Select(i => i.GamePeriodId).ToList();
        var periods = await db.GamePeriods
            .Include(gp => gp.LineSet)
                .ThenInclude(l => l!.Shades.Where(s => agentChain.Contains(s.AgentId)))
            .Include(gp => gp.Game)
            .Where(gp => periodIds.Contains(gp.Id))
            .ToDictionaryAsync(gp => gp.Id, ct);

        if (periods.Count != periodIds.Count)
            return Refuse("GAME_NOT_FOUND", "One or more games not found");

        var now = clock.GetUtcNow().UtcDateTime;
        if (periods.Values.Any(p => p.LineSet is null || p.Game.Status != GameStatus.Upcoming))
            return Refuse("GAME_OFFLINE", "One or more games are not available for wagering");
        if (periods.Values.Any(p => p.Game.GameDate <= now))
            return Refuse("GAME_STARTED", "One or more games have already started.");

        // Legacy refused reverse plays that rely on the same event (two periods of one game).
        if (WagerPricing.IsReverse(request.WagerType) && periods.Values.GroupBy(p => p.GameId).Any(g => g.Count() > 1))
            return Refuse("SAME_GAME", "A reverse cannot have two plays on the same game.");

        TeaserSpec? teaser = null;
        if (request.WagerType == WagerType.Teaser)
        {
            var legCount = request.Items.Count;
            // Unknown, suspended, and not offered to this customer all answer the same.
            teaser = await db.OfferedTo(customer.Id).AsNoTracking()
                .Include(t => t.SportRules)
                .Include(t => t.PayCard.Where(p => p.LegsPicked == legCount))
                .FirstOrDefaultAsync(t => t.Id == request.TeaserId, ct);
            if (teaser is null)
                return Refuse("TEASER_NOT_OFFERED", "This teaser is not offered to this customer.");
            if (legCount < teaser.MinPicks || legCount > teaser.MaxPicks)
                return Refuse("TEASER_LEG_COUNT", $"The {teaser.Name} teaser takes {teaser.MinPicks}–{teaser.MaxPicks} legs.");
        }

        var offeredLines = periods.ToDictionary(p => p.Key, p => WagerPricing.ForAgent(p.Value.LineSet!, agentChain));
        var legs = new List<PricedLeg>(request.Items.Count);
        foreach (var item in request.Items)
        {
            var offered = offeredLines[item.GamePeriodId];
            // A teaser pays from its pay card, so its legs need points but not a price.
            var (line, error) = WagerPricing.GetLine(offered, item.ItemType, item.Side, requirePrice: teaser is null);
            if (error is not null)
                return Refuse("MARKET_NOT_OFFERED", error);
            var points = WagerPricing.GetPoints(offered, item.ItemType);

            if (teaser is not null)
            {
                var sportTypeId = periods[item.GamePeriodId].Game.SportTypeId;
                var rule = teaser.SportRules.FirstOrDefault(r => r.SportTypeId == sportTypeId && r.ItemType == item.ItemType);
                if (rule is null || points is null)
                    return Refuse("TEASER_LEG_NOT_ALLOWED", $"{item.ItemType} legs on this sport cannot be teased with {teaser.Name}.");
                points = WagerPricing.TeasePoints(points.Value, item.Side, rule.Points);
            }

            legs.Add(request.WagerType == WagerType.IfBet || WagerPricing.IsReverse(request.WagerType)
                ? new PricedLeg(line!.Value, points, request.RiskAmount, WagerPricing.StraightWinAmount(request.RiskAmount, line.Value))
                : new PricedLeg(line, points, null, null));
        }

        if (teaser is not null)
        {
            // The card for this many legs, by legs won; a price that is not American odds is never offered.
            var payCard = teaser.PayCard
                .Where(p => WagerPricing.IsValidAmericanOdds(p.Price))
                .OrderBy(p => p.LegsWon)
                .Select(p => new TeaserPayout { Legs = p.LegsWon, Price = p.Price })
                .ToList();
            var allWin = payCard.FirstOrDefault(p => p.Legs == legs.Count);
            if (allWin is null)
                return Refuse("TEASER_NOT_OFFERED", $"The {teaser.Name} teaser has no price for {legs.Count} legs.");

            var terms = new TeaserTerms { TeaserSpecId = teaser.Id, Name = teaser.Name, Ties = teaser.Ties, PayCard = payCard };
            return Result<PricedWager>.Success(new PricedWager(periods, legs,
                WagerPricing.CalculateTeaserWinAmount(request.RiskAmount, allWin.Price), request.RiskAmount, terms));
        }

        if (WagerPricing.IsReverse(request.WagerType))
        {
            var ifBets = WagerPricing.ReverseIfBetCount(legs.Count);
            return Result<PricedWager>.Success(new PricedWager(periods, legs,
                WagerPricing.CalculateReverseWinAmount(request.RiskAmount, legs.Select(l => l.Line!.Value).ToList()),
                request.RiskAmount * ifBets, null));
        }

        var winAmount = CapParlayWin(customer.WagerLimits, request.WagerType,
            WagerPricing.CalculateWinAmount(request.WagerType, request.RiskAmount, legs.Select(l => l.Line!.Value).ToList()));
        return Result<PricedWager>.Success(new PricedWager(periods, legs, winAmount, request.RiskAmount, null));
    }

    public async Task<Result<WagerResponse>> GetWagerByIdAsync(int id, CancellationToken ct)
    {
        var wager = await WagersWithDetails().FirstOrDefaultAsync(w => w.Id == id, ct);
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable<WagerResponse>();

        if (wager is null)
            return Result<WagerResponse>.Failure("Not found", "NOT_FOUND");
        return await CheckCustomerAccessAsync(scope, wager.CustomerId, ct) switch
        {
            CustomerAccess.Unavailable => AccountsUnavailable<WagerResponse>(),
            CustomerAccess.Hidden      => Result<WagerResponse>.Failure("Not found", "NOT_FOUND"),
            _                          => Result<WagerResponse>.Success(mapper.Map<WagerResponse>(wager))
        };
    }

    public async Task<Result<PagedResult<WagerResponse>>> GetWagersByCustomerAsync(
        int customerId, WagerListFilter filter, int page, int pageSize, CancellationToken ct)
    {
        if (filter.Problem is { } problem)
            return Result<PagedResult<WagerResponse>>.Failure(problem, "VALIDATION");

        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable<PagedResult<WagerResponse>>();

        // A customer reading its own wagers needs no lookup; anyone else must be allowed to see
        // the customer, which depends on the customer's current agent.
        if (scope.OwnCustomerId != customerId)
        {
            var lookup = await directory.GetCustomerAsync(customerId, ct);
            if (lookup.Outcome == DirectoryOutcome.Unavailable)
                return AccountsUnavailable<PagedResult<WagerResponse>>();
            if (lookup.Outcome == DirectoryOutcome.NotFound || !scope.CanSeeCustomer(customerId, lookup.Value!.AgentId))
                return Result<PagedResult<WagerResponse>>.Failure("Not found", "NOT_FOUND");
        }

        var query = WagersWithDetails().Where(w => w.CustomerId == customerId);
        query = filter.Status switch
        {
            WagerListStatus.Open    => query.Where(w => w.Status == WagerStatus.Pending),
            WagerListStatus.Settled => query.Where(w => w.Status == WagerStatus.Won || w.Status == WagerStatus.Lost
                                                     || w.Status == WagerStatus.Push || w.Status == WagerStatus.NoAction),
            _                       => query
        };

        // Settled wagers are dated by when they were graded (the day's figure), the rest by when placed.
        var bySettlement = filter.Status == WagerListStatus.Settled;
        if (filter.From is { } from)
        {
            var fromUtc = from.UtcDateTime;
            query = bySettlement ? query.Where(w => w.GradedAt >= fromUtc) : query.Where(w => w.CreatedAt >= fromUtc);
        }
        if (filter.To is { } to)
        {
            var toUtc = to.UtcDateTime;
            query = bySettlement ? query.Where(w => w.GradedAt < toUtc) : query.Where(w => w.CreatedAt < toUtc);
        }

        var ordered = bySettlement
            ? query.OrderByDescending(w => w.GradedAt).ThenByDescending(w => w.Id)
            : query.OrderByDescending(w => w.CreatedAt).ThenByDescending(w => w.Id);
        return Result<PagedResult<WagerResponse>>.Success(await ToPagedResultAsync(ordered, page, pageSize, ct));
    }

    public async Task<Result<PagedResult<WagerResponse>>> GetPendingWagersByAgentAsync(
        int agentId, int page, int pageSize, CancellationToken ct)
    {
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable<PagedResult<WagerResponse>>();
        if (!scope.CanViewAgentWagers(agentId))
            return Result<PagedResult<WagerResponse>>.Failure("You may not view this agent's wagers.", "FORBIDDEN");

        var query = WagersWithDetails()
            .Where(w => w.AgentId == agentId && w.Status == WagerStatus.Pending)
            .OrderByDescending(w => w.CreatedAt);

        return Result<PagedResult<WagerResponse>>.Success(await ToPagedResultAsync(query, page, pageSize, ct));
    }

    public async Task<Result<GradeGameResponse>> GradeGameAsync(
        int gameId, GradeGameRequest request, CancellationToken ct)
    {
        var game = await db.Games
            .Include(g => g.Periods)
            .FirstOrDefaultAsync(g => g.Id == gameId, ct);

        if (game is null)
            return Result<GradeGameResponse>.Failure("Game not found", "NOT_FOUND");

        if (game.Status == GameStatus.Final)
            return Result<GradeGameResponse>.Failure("Game has already been graded", "ALREADY_GRADED");

        if (game.Status == GameStatus.Cancelled)
            return Result<GradeGameResponse>.Failure("Cannot grade a cancelled game", "INVALID_STATE");

        var validPeriodIds = game.Periods.Select(p => p.Id).ToHashSet();
        var badIds = request.PeriodScores.Where(s => !validPeriodIds.Contains(s.PeriodId)).Select(s => s.PeriodId).ToList();
        if (badIds.Count > 0)
            return Result<GradeGameResponse>.Failure(
                $"Period IDs not in game: {string.Join(", ", badIds)}", "INVALID_PERIOD");

        var duplicateIds = request.PeriodScores.GroupBy(s => s.PeriodId).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicateIds.Count > 0)
            return Result<GradeGameResponse>.Failure(
                $"Period IDs scored more than once: {string.Join(", ", duplicateIds)}", "INVALID_PERIOD");

        var badScores = request.PeriodScores.Where(s => s.Problem is not null)
            .Select(s => $"period {s.PeriodId}: {s.Problem}").ToList();
        if (badScores.Count > 0)
            return Result<GradeGameResponse>.Failure(string.Join("; ", badScores), "INVALID_SCORE");

        var scoreMap  = request.PeriodScores.ToDictionary(s => s.PeriodId);
        var periodIds = game.Periods.Select(p => p.Id).ToList();

        // Load pending items for this game's periods
        var wagerItems = await db.WagerItems
            .Include(i => i.GamePeriod)
            .Where(i => periodIds.Contains(i.GamePeriodId) && i.Status == WagerItemStatus.Pending)
            .ToListAsync(ct);

        // The game becomes Final below and cannot be graded again, so every period with a pending
        // leg needs its score now (or NoAction if it was not played); otherwise those wagers
        // would stay pending for ever.
        var unscoredIds = wagerItems.Select(i => i.GamePeriodId).Distinct()
            .Where(id => !scoreMap.ContainsKey(id)).Order().ToList();
        if (unscoredIds.Count > 0)
            return Result<GradeGameResponse>.Failure(
                $"Scores are missing for periods with pending wagers: {string.Join(", ", unscoredIds)}. " +
                "Send each period's score, or NoAction for a period that was not played.", "MISSING_SCORES");

        // Grade each leg against the points it was accepted at, not the game's current line.
        foreach (var item in wagerItems)
        {
            var score = scoreMap[item.GamePeriodId];
            if (score.NoAction)
            {
                item.Status = WagerItemStatus.NoAction;
                continue;
            }

            item.HomeScore = score.HomeScore;
            item.AwayScore = score.AwayScore;
            item.Status    = WagerGradingEngine.GradeItem(
                item.ItemType, item.Side, score.HomeScore!.Value, score.AwayScore!.Value, item.PointsAtTimeOfWager);
            if (item.Status == WagerItemStatus.NoAction)
                logger.LogWarning("Wager item {ItemId} ({ItemType}) has no recorded points; graded no action", item.Id, item.ItemType);
        }

        // Load parent wagers (include ALL their items — multi-game parlays stay pending if unresolved)
        var wagerIds = wagerItems.Select(i => i.WagerId).Distinct().ToList();
        var wagers = await db.Wagers
            .Include(w => w.Items)
            .Where(w => wagerIds.Contains(w.Id) && w.Status == WagerStatus.Pending)
            .ToListAsync(ct);

        var gradedBy = Caller.AuditName;
        var gradedAt = DateTime.UtcNow;
        int won = 0, lost = 0, pushed = 0, noAction = 0;
        decimal totalPayout = 0;

        // Grades the wagers whose result is known; wagers still waiting on another game (a parlay
        // leg, an if-bet leg the chain reaches) are left pending. Returns how many were graded.
        int GradeDecided(IEnumerable<Wager> candidates)
        {
            var graded = 0;
            foreach (var wager in candidates)
            {
                if (wager.Status != WagerStatus.Pending || !WagerGradingEngine.IsDecided(wager)) continue;

                var (status, payout) = WagerGradingEngine.GradeWager(wager);
                wager.Status       = status;
                wager.ActualPayout = payout;
                wager.GradedAt     = gradedAt;
                wager.GradedBy     = gradedBy;
                graded++;

                totalPayout += payout ?? 0;
                switch (status)
                {
                    case WagerStatus.Won:  won++;      break;
                    case WagerStatus.Push: pushed++;   break;
                    case WagerStatus.Lost: lost++;     break;
                    default:               noAction++; break;
                }
            }
            return graded;
        }

        GradeDecided(wagers);

        game.Status    = GameStatus.Final;
        game.UpdatedAt = DateTime.UtcNow;

        // Game.Status is a concurrency token: if another request graded (or changed) the game since
        // it was read, nothing here is saved and nothing is settled, so the stored results always
        // match the money moved.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            logger.LogWarning("Game {GameId} changed while it was being graded; this grading was discarded", gameId);
            return Result<GradeGameResponse>.Failure(
                "The game was graded or changed by another request; reload it before grading again", "CONFLICT");
        }

        // Second pass. When two games of one wager are graded at the same time, each request can
        // read the other game's leg as still pending and skip the wager, which would then stay
        // pending for ever. Re-read the wagers still waiting now that this grading is saved: the
        // request that saved last sees every leg. If both grade a wager they compute the same
        // result, and settlement is idempotent by the wager's ledger reference.
        var waiting = wagers.Where(w => w.Status == WagerStatus.Pending).ToList();
        if (waiting.Count > 0)
        {
            foreach (var wager in waiting)
            {
                await db.Entry(wager).ReloadAsync(ct);
                foreach (var item in wager.Items)
                    await db.Entry(item).ReloadAsync(ct);
            }
            if (GradeDecided(waiting) > 0)
                await db.SaveChangesAsync(ct);
        }

        // Move the money. Each settlement is idempotent by the wager's ledger reference, so a
        // failure here can be retried (POST /api/wagers/{id}/settle) without double-paying.
        var settlementFailures = 0;
        foreach (var wager in wagers.Where(w => w.GradedAt == gradedAt))
        {
            if (!(await SettleLedgerAsync(wager, ct)).IsSuccess)
                settlementFailures++;
        }

        logger.LogInformation(
            "Game {GameId} graded by {GradedBy}: {Won} won, {Lost} lost, {Pushed} pushed, {NoAction} no action, payout {Payout:F2}, {Failures} ledger settlement failure(s)",
            gameId, gradedBy, won, lost, pushed, noAction, totalPayout, settlementFailures);

        return Result<GradeGameResponse>.Success(new GradeGameResponse
        {
            GameId       = gameId,
            WagersGraded   = won + lost + pushed + noAction,
            WagersWon      = won,
            WagersLost     = lost,
            WagersPushed   = pushed,
            WagersNoAction = noAction,
            TotalPayout  = totalPayout,
            LedgerSettlementFailures = settlementFailures
        });
    }

    public async Task<Result<PagedResult<WagerResponse>>> GetGradedWagersAsync(
        int? agentId, int? gameId, int page, int pageSize, CancellationToken ct)
    {
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return AccountsUnavailable<PagedResult<WagerResponse>>();
        if (agentId is { } requested && !scope.CanViewAgentWagers(requested))
            return Result<PagedResult<WagerResponse>>.Failure("You may not view this agent's wagers.", "FORBIDDEN");

        var query = WagersWithDetails()
            .Where(w => w.Status == WagerStatus.Won
                     || w.Status == WagerStatus.Lost
                     || w.Status == WagerStatus.Push);

        if (agentId.HasValue)
            query = query.Where(w => w.AgentId == agentId.Value);
        else if (!scope.ViewsAllWagers)
        {
            var agentIds = scope.AgentIds.ToList();
            var ownCustomerId = scope.OwnCustomerId;
            query = query.Where(w => agentIds.Contains(w.AgentId) || w.CustomerId == ownCustomerId);
        }

        if (gameId.HasValue)
            query = query.Where(w => w.Items.Any(i => i.GamePeriod.GameId == gameId.Value));

        query = query.OrderByDescending(w => w.GradedAt);
        return Result<PagedResult<WagerResponse>>.Success(await ToPagedResultAsync(query, page, pageSize, ct));
    }

    public async Task<Result> CancelWagerAsync(int id, CancellationToken ct)
    {
        var wager = await db.Wagers.FirstOrDefaultAsync(w => w.Id == id, ct);
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return Result.Failure("The wager could not be cancelled right now; please retry.", "ACCOUNTS_UNAVAILABLE");
        if (wager is null)
            return Result.Failure("Not found", "NOT_FOUND");
        switch (await CheckCustomerAccessAsync(scope, wager.CustomerId, ct))
        {
            case CustomerAccess.Unavailable:
                return Result.Failure("The wager could not be cancelled right now; please retry.", "ACCOUNTS_UNAVAILABLE");
            case CustomerAccess.Hidden:
                return Result.Failure("Not found", "NOT_FOUND");
            case CustomerAccess.OwnWager or CustomerAccess.ViewOnly:
                return Result.Failure("Only the customer's agent or an administrator can cancel a wager.", "FORBIDDEN");
        }
        if (wager.Status != WagerStatus.Pending)
            return Result.Failure("Only pending wagers can be cancelled", "INVALID_STATE");

        if (wager.TicketNumber is not null)
        {
            var release = await ledger.ReleaseAsync(LedgerReference(wager.TicketNumber), ct);
            if (release.Outcome == LedgerOutcome.Unavailable)
                return Result.Failure("The wager could not be cancelled right now; please retry.", "ACCOUNTS_UNAVAILABLE");
            if (!release.IsSuccess && release.ErrorCode != "NOT_FOUND")
                return Result.Failure(release.Error ?? "The hold could not be released.", "LEDGER_REJECTED");
        }

        wager.Status = WagerStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Wager {WagerId} cancelled by {Caller}", id, Caller.AuditName);
        return Result.Success();
    }

    /// <summary>Re-sends the ledger settlement of a graded wager (idempotent).</summary>
    public async Task<Result> RetrySettlementAsync(int id, CancellationToken ct)
    {
        var wager = await db.Wagers.FirstOrDefaultAsync(w => w.Id == id, ct);
        if (wager is null) return Result.Failure("Not found", "NOT_FOUND");
        if (wager.Status is not (WagerStatus.Won or WagerStatus.Lost or WagerStatus.Push or WagerStatus.NoAction))
            return Result.Failure("Only graded wagers can be settled.", "INVALID_STATE");

        var result = await SettleLedgerAsync(wager, ct);
        return result.IsSuccess
            ? Result.Success()
            : Result.Failure(result.Error ?? "Settlement failed.", result.Outcome == LedgerOutcome.Unavailable ? "ACCOUNTS_UNAVAILABLE" : "LEDGER_REJECTED");
    }

    private async Task<LedgerResult> SettleLedgerAsync(Wager wager, CancellationToken ct)
    {
        if (wager.TicketNumber is null)
        {
            logger.LogWarning("Wager {WagerId} has no ticket number (placed before the ledger existed); not settled in accounts", wager.Id);
            return LedgerResult.Ok;
        }

        var reference = LedgerReference(wager.TicketNumber);
        var result = wager.Status == WagerStatus.NoAction || wager.ActualPayout is null
            ? await ledger.ReleaseAsync(reference, ct)
            : await ledger.SettleAsync(reference, wager.ActualPayout.Value - wager.RiskAmount, ct);

        if (!result.IsSuccess)
            logger.LogError("Ledger settlement of wager {WagerId} ({Reference}) failed: {Outcome} {Error}",
                wager.Id, reference, result.Outcome, result.Error);
        return result;
    }

    private IQueryable<Wager> WagersWithDetails() => db.Wagers
        .Include(w => w.Items).ThenInclude(i => i.GamePeriod).ThenInclude(gp => gp.Game);

    private Task<Wager?> FindByIdempotencyKeyAsync(string key, CancellationToken ct) =>
        WagersWithDetails().FirstOrDefaultAsync(w => w.IdempotencyKey == key, ct);

    /// <summary>
    /// 32-char ticket number. Derived from the idempotency key when present, so a retried
    /// request maps to the same ledger hold.
    /// </summary>
    internal static string CreateTicketNumber(int customerId, string? idempotencyKey) =>
        idempotencyKey is null
            ? Guid.NewGuid().ToString("N").ToUpperInvariant()
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{customerId}:{idempotencyKey}")))[..32];

    internal static string LedgerReference(string ticketNumber) => $"betting:wager:{ticketNumber}";

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

    private static Result<WagerResponse> Fail(string code, string message) => Result<WagerResponse>.Failure(message, code);

    /// <summary>
    /// The agent and the agents above it, nearest first (null: accounts-service could not answer).
    /// An agent accounts-service does not know is priced from its own shade only.
    /// </summary>
    internal static async Task<List<int>?> AgentChainAsync(IAccountsDirectoryClient directory, int agentId, CancellationToken ct)
    {
        var ancestry = await directory.GetAgentAncestryAsync(agentId, ct);
        return ancestry.Outcome switch
        {
            DirectoryOutcome.Found       => [.. ancestry.Value!.AgentIds],
            DirectoryOutcome.NotFound    => [agentId],
            _                            => null
        };
    }

    private static Result<T> AccountsUnavailable<T>() =>
        Result<T>.Failure("accounts-service is unavailable; please retry.", "ACCOUNTS_UNAVAILABLE");

    /// <summary>
    /// accounts-service limits, with betting's long-standing meaning: no limits configured
    /// (<c>null</c>) means no restriction, and a maximum of 0 means no limit for that type.
    /// The amounts are the stake: for a reverse, the stake on each of its if-bets, so a reverse is
    /// held to the if-bet maximum (accounts-service has no reverse limit of its own).
    /// </summary>
    internal static Result<WagerResponse> ValidateWagerLimits(DirectoryWagerLimits? limits, CreateWagerRequest request)
    {
        if (limits is null) return Result<WagerResponse>.Success(null!);

        var max = request.WagerType switch
        {
            WagerType.Straight => limits.MaxStraight,
            WagerType.Parlay   => limits.MaxParlay,
            WagerType.Teaser   => limits.MaxTeaser,
            WagerType.IfBet or WagerType.Reverse or WagerType.ActionReverse => limits.MaxIfBet,
            _                  => 0m
        };

        if (max > 0 && request.RiskAmount > max)
            return Fail("LIMIT_EXCEEDED", $"Wager amount exceeds limit of {max}");

        if (request.WagerType == WagerType.Parlay && limits.MaxParlayLegs > 0 && request.Items.Count > limits.MaxParlayLegs)
            return Fail("LIMIT_EXCEEDED", $"A parlay may have at most {limits.MaxParlayLegs} legs");

        if (request.RiskAmount < limits.MinWager)
            return Fail("BELOW_MINIMUM", $"Wager amount is below minimum of {limits.MinWager}");

        return Result<WagerResponse>.Success(null!);
    }

    /// <summary>
    /// The customer's maximum parlay payout caps the to-win amount; the wager is still accepted.
    /// This is legacy BetMaker's rule (<c>TUtilities.CalculateParlayToWin</c>). 0 means no cap.
    /// </summary>
    internal static decimal CapParlayWin(DirectoryWagerLimits? limits, WagerType type, decimal winAmount) =>
        type == WagerType.Parlay && limits is { MaxParlayPayout: > 0 } && winAmount > limits.MaxParlayPayout
            ? limits.MaxParlayPayout
            : winAmount;

    /// <summary><see cref="ViewOnly"/>: staff who see any customer's wagers (ticket writers, viewers) but cancel none.</summary>
    private enum CustomerAccess { Allowed, OwnWager, ViewOnly, Hidden, Unavailable }

    /// <summary>
    /// Whether the caller may see a customer's wagers. Agents are judged by the customer's
    /// <b>current</b> agent in accounts-service, not by <c>Wager.AgentId</c> (the agent at placement),
    /// so an agent that loses a customer loses access to that customer's wagers, and the new agent
    /// gains it. <see cref="CustomerAccess.OwnWager"/>: a customer looking at its own wagers.
    /// </summary>
    private async Task<CustomerAccess> CheckCustomerAccessAsync(BettingScope scope, int customerId, CancellationToken ct)
    {
        if (scope.IsUnrestricted || scope.CancelsAnyWager) return CustomerAccess.Allowed;
        if (scope.OwnCustomerId == customerId) return CustomerAccess.OwnWager;
        if (scope.ActsForAnyCustomer || scope.ViewsAnyCustomer) return CustomerAccess.ViewOnly;
        if (scope.AgentIds.Count == 0) return CustomerAccess.Hidden;

        var lookup = await directory.GetCustomerAsync(customerId, ct);
        return lookup.Outcome switch
        {
            DirectoryOutcome.Unavailable => CustomerAccess.Unavailable,
            DirectoryOutcome.Found when scope.CanSeeAgent(lookup.Value!.AgentId) => CustomerAccess.Allowed,
            _ => CustomerAccess.Hidden
        };
    }

    private async Task<PagedResult<WagerResponse>> ToPagedResultAsync(
        IQueryable<Wager> query, int page, int pageSize, CancellationToken ct)
    {
        var paging = PageRequest.Normalize(page, pageSize);
        var total = await query.CountAsync(ct);
        var items = await query.AsNoTracking().Skip(paging.Skip).Take(paging.PageSize).ToListAsync(ct);
        return new PagedResult<WagerResponse>
        {
            Items = mapper.Map<List<WagerResponse>>(items),
            TotalCount = total,
            Page = paging.Page,
            PageSize = paging.PageSize
        };
    }
}
