using LotteryService.Combinatorics;
using LotteryService.Common;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using Cog.ServiceDefaults.Ledger;
using Microsoft.EntityFrameworkCore;

namespace LotteryService.Services;

/// <summary>
/// Lottery drawings and ticket sales. A purchase debits the customer's figure in
/// accounts-service (the ledger, which also performs the credit check) before the ticket is
/// stored; if storing fails the debit is reversed.
/// </summary>
public class LotteryGameService(
    LotteryDbContext db,
    IAccountsLedgerClient ledger,
    TimeProvider clock,
    ILogger<LotteryGameService> logger)
    : ILotteryService
{
    /// <summary>How many days ahead a ticket may be bought for.</summary>
    public const int MaxAdvancePlayDays = 7;
    public const int MaxPicksPerTicket  = 50;
    public const decimal MaxPickAmount  = 1_000m;
    public const int MaxTicketsPerQuery = 500;

    /// <summary>
    /// The drawings a ticket can be bought for right now: active, sales not yet closed, and no
    /// more than <see cref="MaxAdvancePlayDays"/> days ahead (the same rules as a purchase).
    /// </summary>
    public async Task<List<DrawingDetailDto>> GetAvailableDrawingsAsync(int gameId, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var horizon = now.Date.AddDays(MaxAdvancePlayDays + 1); // first day that is too far ahead
        return await db.DrawingDetails
            .Include(d => d.LotteryGame)
            .Where(d => d.LotteryGameId == gameId && d.IsActive
                        && d.DrawingDate.AddMinutes(-d.MinutesToDraw) > now // still on sale
                        && d.DrawingDate < horizon)
            .OrderBy(d => d.DrawingDate)
            .Select(d => new DrawingDetailDto(
                d.Id,
                d.LotteryGameId,
                d.LotteryGame.Name,
                d.Name,
                d.DrawingDate,
                d.TimeZoneId,
                d.MinutesToDraw))
            .ToListAsync(ct);
    }

    public async Task<Result<TicketDto>> PurchaseTicketAsync(
        int customerId, int agentId, PurchaseRequest request, CancellationToken ct = default)
    {
        var validationError = Validate(request);
        if (validationError is not null)
            return Result<TicketDto>.Failure(validationError, "INVALID_REQUEST");

        var drawing = await db.DrawingDetails
            .Include(d => d.LotteryGame)
            .FirstOrDefaultAsync(d => d.Id == request.DrawingDetailId && d.IsActive, ct);

        if (drawing is null)
            return Result<TicketDto>.Failure("Drawing not found or no longer available.", "DRAWING_NOT_FOUND");

        var now = clock.GetUtcNow().UtcDateTime;
        if (drawing.DrawingDate <= now)
            return Result<TicketDto>.Failure("Drawing has already occurred.", "DRAWING_EXPIRED");

        // Each DrawingDetail is one dated draw (UTC), so the ticket plays on that draw's own day.
        // A different DateToPlay would store a ticket whose play date names another draw.
        // A date sent with an offset arrives converted to server-local time; compare it in UTC.
        var drawingDay = drawing.DrawingDate.Date;
        var requestedDay = (request.DateToPlay.Kind == DateTimeKind.Local
            ? request.DateToPlay.ToUniversalTime() : request.DateToPlay).Date;
        if (requestedDay != drawingDay)
            return Result<TicketDto>.Failure(
                $"Drawing {drawing.Name} takes place on {drawingDay:yyyy-MM-dd} (UTC); DateToPlay must be that date.",
                "PLAY_DATE_MISMATCH");

        var eventDate = DateTime.SpecifyKind(drawing.DrawingDate, DateTimeKind.Utc);
        if (drawingDay > now.Date.AddDays(MaxAdvancePlayDays))
            return Result<TicketDto>.Failure(
                $"Tickets can be bought at most {MaxAdvancePlayDays} days ahead.", "DATE_OUT_OF_RANGE");
        if (eventDate.AddMinutes(-drawing.MinutesToDraw) <= now)
            return Result<TicketDto>.Failure(
                $"Sales for this drawing closed {drawing.MinutesToDraw} minutes before the draw.", "SALES_CLOSED");

        var gameType = drawing.LotteryGame.GameType;
        if (ValidateForGame(request, gameType) is { } gameError)
            return Result<TicketDto>.Failure(gameError, "INVALID_REQUEST");

        // The prize is fixed at purchase: a later change of the game's multipliers does not touch sold tickets.
        var expandedPicks = ExpandPicks(request, gameType, drawing.LotteryGame.PrizeMultiplierFor(request.PickType));
        // A boxed pick's amount is split over its permutations (1.00 / 6 = 0.1666...), so the
        // unrounded sum can carry more than 2 decimals, which the ledger refuses. The customer
        // pays the amounts they entered: round the sum, not each permutation.
        var total = decimal.Round(expandedPicks.Sum(p => p.Cost), 2, MidpointRounding.AwayFromZero);

        var descParts = expandedPicks.Select(p => BuildDescription(p, gameType, drawing.Name, drawingDay));
        var description = string.Join("; ", descParts.Distinct());

        // 1) Take the money (accounts-service checks available credit).
        var reference = $"lottery:ticket:{Guid.NewGuid():N}";
        var debit = await ledger.DebitAsync(reference, LedgerCustomer.ById(customerId), total,
            LedgerEntryType.ManualCorrection, $"Lottery {drawing.Name} {drawingDay:yyyy-MM-dd}", ct);
        if (!debit.IsSuccess)
        {
            return debit.Outcome switch
            {
                LedgerOutcome.InsufficientCredit => Result<TicketDto>.Failure(
                    $"Insufficient balance. Required: {total:F2}. {debit.Error}", "INSUFFICIENT_BALANCE"),
                LedgerOutcome.Unavailable => Result<TicketDto>.Failure(
                    "The ticket could not be purchased right now; please retry.", "ACCOUNTS_UNAVAILABLE"),
                _ => Result<TicketDto>.Failure(debit.Error ?? "The purchase was refused.", "LEDGER_REJECTED")
            };
        }

        var ticket = new LotteryTicket
        {
            DrawingDetailId = drawing.Id,
            CustomerId = customerId,
            AgentId = agentId,
            DateToPlay = drawingDay,
            EventDate = eventDate,
            Total = total,
            Description = description,
            PurchasedAt = now,
            Picks = expandedPicks.Select(p => new LotteryPickEntry
            {
                Number1 = p.Number1,
                Number2 = p.Number2,
                Number3 = p.Number3,
                Number4 = p.Number4,
                PickType = p.PickType,
                LotteryGameType = drawing.LotteryGame.GameType,
                PlayCount = p.PlayCount,
                Amount = p.Amount,
                Cost = p.Cost,
                Prize = p.Prize
            }).ToList()
        };

        // 2) Store the ticket; give the money back if that fails.
        db.LotteryTickets.Add(ticket);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            var refund = await ledger.CreditAsync($"{reference}:refund", LedgerCustomer.ById(customerId), total,
                LedgerEntryType.ManualCorrection, "Lottery purchase reversed", CancellationToken.None);
            logger.LogError(ex, "Storing lottery ticket {Reference} failed; refund {Outcome}", reference, refund.Outcome);
            throw;
        }

        logger.LogInformation(
            "Lottery ticket {TicketId} ({Reference}) purchased by customer {CustomerId}, total {Total:F2}",
            ticket.Id, reference, customerId, total);

        return Result<TicketDto>.Success(MapToDto(ticket, drawing));
    }

    /// <summary>A Pick 3 pick has three numbers: a fourth is refused rather than ignored.</summary>
    internal static string? ValidateForGame(PurchaseRequest request, LotteryGameType gameType) =>
        gameType == LotteryGameType.Pick3 && request.Picks.Any(p => p.Number4 != 0)
            ? "Pick 3 picks have three numbers; Number4 must be 0."
            : null;

    public async Task<Result<List<PickEntryDto>>> PreviewPicksAsync(PurchaseRequest request, CancellationToken ct = default)
    {
        if (Validate(request) is { } error)
            return Result<List<PickEntryDto>>.Failure(error, "INVALID_REQUEST");

        var game = await db.DrawingDetails
            .Where(d => d.Id == request.DrawingDetailId && d.IsActive)
            .Select(d => d.LotteryGame)
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);
        if (game is null)
            return Result<List<PickEntryDto>>.Failure("Drawing not found or no longer available.", "DRAWING_NOT_FOUND");
        if (ValidateForGame(request, game.GameType) is { } gameError)
            return Result<List<PickEntryDto>>.Failure(gameError, "INVALID_REQUEST");

        return Result<List<PickEntryDto>>.Success(ExpandPicks(request, game.GameType, game.PrizeMultiplierFor(request.PickType)));
    }

    /// <summary>Returns an error message, or null when the request is well-formed.</summary>
    internal static string? Validate(PurchaseRequest request)
    {
        if (request.DrawingDetailId <= 0)
            return "DrawingDetailId is required.";
        if (!Enum.IsDefined(request.PickType))
            return "Unknown pick type.";
        if (request.Picks is null || request.Picks.Count == 0)
            return "At least one pick is required.";
        if (request.Picks.Any(p => p is null))
            return "A pick cannot be empty.";
        if (request.Picks.Count > MaxPicksPerTicket)
            return $"A ticket can have at most {MaxPicksPerTicket} picks.";
        foreach (var pick in request.Picks)
        {
            if (pick.Amount <= 0 || pick.Amount > MaxPickAmount || decimal.Round(pick.Amount, 2) != pick.Amount)
                return $"Each pick amount must be greater than 0 and at most {MaxPickAmount:F2}.";
            if (new[] { pick.Number1, pick.Number2, pick.Number3, pick.Number4 }.Any(n => n is < 0 or > 9))
                return "Pick numbers must be single digits (0-9).";
        }
        return null;
    }

    public async Task<List<TicketDto>> GetCustomerTicketsAsync(
        int customerId, DateTime? from, DateTime? to, CancellationToken ct = default)
    {
        var query = db.LotteryTickets
            .Include(t => t.DrawingDetail).ThenInclude(d => d.LotteryGame)
            .Include(t => t.Picks)
            .Where(t => t.CustomerId == customerId);

        // PurchasedAt is UTC; a bound sent with an offset arrives as server-local time.
        if (from.HasValue) { var fromUtc = ToUtc(from.Value); query = query.Where(t => t.PurchasedAt >= fromUtc); }
        if (to.HasValue)   { var toUtc   = ToUtc(to.Value);   query = query.Where(t => t.PurchasedAt <= toUtc); }

        var tickets = await query.AsNoTracking()
            .OrderByDescending(t => t.PurchasedAt)
            .Take(MaxTicketsPerQuery)
            .ToListAsync(ct);
        return tickets.Select(t => MapToDto(t, t.DrawingDetail)).ToList();
    }

    public async Task<TicketDto?> GetTicketAsync(long ticketId, int? ownerCustomerId, CancellationToken ct = default)
    {
        var ticket = await db.LotteryTickets
            .Where(t => ownerCustomerId == null || t.CustomerId == ownerCustomerId)
            .Include(t => t.DrawingDetail).ThenInclude(d => d.LotteryGame)
            .Include(t => t.Picks)
            .FirstOrDefaultAsync(t => t.Id == ticketId, ct);

        return ticket is null ? null : MapToDto(ticket, ticket.DrawingDetail);
    }

    /// <summary>
    /// Expands user-selected picks into all permutations for Boxed type.
    /// For Straight picks, one entry per pick is returned unchanged.
    /// This preserves the original LotteryBusiness combinatorial math. The game decides how many
    /// numbers a pick has: a Pick 4 boxed pick ending in 0 still has four.
    /// </summary>
    public List<PickEntryDto> ExpandPicks(PurchaseRequest request, LotteryGameType gameType, decimal prizeMultiplier)
    {
        var result = new List<PickEntryDto>();

        foreach (var pick in request.Picks)
        {
            if (request.PickType == PickType.Straight)
            {
                var prize = prizeMultiplier * pick.Amount;
                result.Add(new PickEntryDto(
                    pick.Number1, pick.Number2, pick.Number3, pick.Number4,
                    PickType.Straight, 1, pick.Amount, pick.Amount, prize));
            }
            else // Boxed — generate all permutations
            {
                var numbers = new List<int> { pick.Number1, pick.Number2, pick.Number3 };
                if (gameType == LotteryGameType.Pick4) numbers.Add(pick.Number4);

                var perms = new Permutations<int>(numbers, GenerateOption.WithoutRepetition);
                int permCount = (int)perms.Count;
                decimal splitAmount = pick.Amount / permCount;
                decimal prize = prizeMultiplier * splitAmount;

                foreach (var p in perms)
                {
                    result.Add(new PickEntryDto(
                        p[0], p[1], p[2], p.Count > 3 ? p[3] : 0,
                        PickType.Boxed, permCount, splitAmount, splitAmount, prize));
                }
            }
        }

        return result;
    }

    /// <summary>A time with an offset (Local) is converted; one without is taken as UTC.</summary>
    internal static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string BuildDescription(PickEntryDto pick, LotteryGameType gameType, string drawingName, DateTime dateToPlay)
    {
        var pickStr = gameType == LotteryGameType.Pick4
            ? $"{pick.Number1}-{pick.Number2}-{pick.Number3}-{pick.Number4}"
            : $"{pick.Number1}-{pick.Number2}-{pick.Number3}";
        var typeStr = pick.PickType == PickType.Boxed ? "BOX" : "STR";
        return $"{dateToPlay:MMM-dd} {drawingName} {typeStr} {pickStr}";
    }

    private static TicketDto MapToDto(LotteryTicket ticket, DrawingDetail drawing) =>
        new(
            ticket.Id,
            ticket.DrawingDetailId,
            drawing.Name,
            ticket.DateToPlay,
            ticket.EventDate,
            ticket.Total,
            ticket.Description,
            ticket.PurchasedAt,
            ticket.Picks.Select(p => new PickEntryDto(
                p.Number1, p.Number2, p.Number3, p.Number4,
                p.PickType, p.PlayCount, p.Amount, p.Cost, p.Prize)).ToList(),
            ticket.Status,
            ticket.Payout,
            ticket.GradedAt,
            drawing.WinningNumbers,
            drawing.LotteryGame.GameType);
}
