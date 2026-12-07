using Cog.ServiceDefaults.Ledger;
using LotteryService.Common;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LotteryService.Services;

public interface ILotteryGradingService
{
    /// <summary>
    /// Records a drawing's result and grades its tickets. Posting the same result again only
    /// grades again (a retry); a different result is refused: use <see cref="CorrectResultAsync"/>.
    /// </summary>
    Task<Result<GradingSummaryDto>> PostResultAsync(long drawingId, string? winningNumbers, string postedBy, CancellationToken ct);

    /// <summary>
    /// Replaces a posted result (Admin): records the correction, then re-grades every ticket of the
    /// drawing, crediting or taking back the difference in each ticket's payout.
    /// </summary>
    Task<Result<GradingSummaryDto>> CorrectResultAsync(long drawingId, string? winningNumbers, string? reason, string correctedBy, CancellationToken ct);

    /// <summary>
    /// Grades the drawing's pending tickets, and re-grades tickets graded under an earlier result,
    /// against its current result (retries payouts and adjustments that were not accepted).
    /// </summary>
    Task<Result<GradingSummaryDto>> GradeDrawingAsync(long drawingId, CancellationToken ct);

    /// <summary>
    /// Drawings held in the last <paramref name="days"/> days, newest first, with their results,
    /// corrections and how many of their tickets still need grading.
    /// </summary>
    Task<List<DrawingResultDto>> GetRecentDrawingsAsync(int days, CancellationToken ct);

    /// <summary>
    /// Grades, without a ticket limit, up to <paramref name="maxDrawings"/> drawings with an id
    /// above <paramref name="afterDrawingId"/> that have a result and tickets still to grade or
    /// re-grade (the background worker's round).
    /// </summary>
    /// <returns>The ids of the drawings graded, ascending.</returns>
    Task<IReadOnlyList<long>> GradeOutstandingDrawingsAsync(int maxDrawings, long afterDrawingId, CancellationToken ct);
}

/// <summary>
/// Grades lottery tickets once their drawing's result is posted. A pick wins when its numbers
/// equal the drawn digits in order; boxed picks were expanded into one straight entry per
/// permutation at purchase, so the same rule grades them. A winning ticket is paid the sum of its
/// winning picks' prizes, credited through accounts-service with the reference
/// <c>lottery:ticket:{id}:payout</c>, so grading can run again after any failure without paying
/// twice. A ticket is marked won only after its payout was accepted.
/// <para>
/// A correction gives the drawing a new result version. Tickets graded under an older version are
/// re-graded: the difference between the new and the old payout is credited or debited with the
/// reference <c>lottery:ticket:{id}:correction:v{version}</c>, and the ticket changes only once
/// the ledger accepted it.
/// </para>
/// </summary>
public sealed class LotteryGradingService(
    LotteryDbContext db,
    IAccountsLedgerClient ledger,
    TimeProvider clock,
    ILogger<LotteryGradingService> logger,
    IOptions<LotteryGradingOptions>? options = null) : ILotteryGradingService
{
    private readonly int _maxTicketsPerRequest = Math.Max(1, (options?.Value ?? new LotteryGradingOptions()).MaxTicketsPerRequest);

    /// <summary>Tickets loaded per round trip while grading.</summary>
    public const int GradingBatchSize = 500;

    /// <summary>The longest look-back for <see cref="GetRecentDrawingsAsync"/>, and the most drawings it returns.</summary>
    public const int MaxRecentDays = 31, MaxRecentDrawings = 200;

    public const int MaxReasonLength = 500;

    public static string PayoutReference(long ticketId) => $"lottery:ticket:{ticketId}:payout";

    public static string CorrectionReference(long ticketId, int resultVersion) => $"lottery:ticket:{ticketId}:correction:v{resultVersion}";

    public static int DigitCount(LotteryGameType gameType) => gameType == LotteryGameType.Pick4 ? 4 : 3;

    /// <summary>Whether the pick's numbers equal the drawn digits, in order.</summary>
    public static bool IsWinningPick(LotteryPickEntry pick, string winningNumbers) =>
        pick.Number1 == winningNumbers[0] - '0'
        && pick.Number2 == winningNumbers[1] - '0'
        && pick.Number3 == winningNumbers[2] - '0'
        && (winningNumbers.Length == 3 || pick.Number4 == winningNumbers[3] - '0');

    /// <summary>The sum of the winning picks' prizes, to the cent (0 when none won).</summary>
    public static decimal TicketPayout(IEnumerable<LotteryPickEntry> picks, string winningNumbers) =>
        decimal.Round(picks.Where(p => IsWinningPick(p, winningNumbers)).Sum(p => p.Prize), 2, MidpointRounding.AwayFromZero);

    public async Task<Result<GradingSummaryDto>> PostResultAsync(
        long drawingId, string? winningNumbers, string postedBy, CancellationToken ct)
    {
        var drawing = await LoadDrawingAsync(drawingId, ct);
        if (drawing is null)
            return Failure("Drawing not found.", "NOT_FOUND");
        if (ValidateNumbers(drawing, winningNumbers) is { } invalid)
            return Failure(invalid, "INVALID_REQUEST");

        var now = clock.GetUtcNow().UtcDateTime;
        if (drawing.DrawingDate > now)
            return Failure($"Drawing {drawing.Name} takes place at {drawing.DrawingDate:yyyy-MM-dd HH:mm} UTC; post its result after that.", "DRAWING_NOT_HELD");

        if (drawing.WinningNumbers is null)
        {
            drawing.WinningNumbers = winningNumbers;
            drawing.ResultVersion = 1;
            drawing.ResultPostedAt = now;
            drawing.ResultPostedBy = postedBy;
            try
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Lottery drawing {DrawingId} ({DrawingName}) result {WinningNumbers} posted by {PostedBy}",
                    drawing.Id, drawing.Name, winningNumbers, postedBy);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another result was posted at the same time: compare with the one that was saved.
                await db.Entry(drawing).ReloadAsync(ct);
            }
        }

        if (drawing.WinningNumbers != winningNumbers)
        {
            logger.LogWarning("Lottery drawing {DrawingId}: {PostedBy} posted {Attempted}, but {WinningNumbers} is already posted",
                drawing.Id, postedBy, winningNumbers, drawing.WinningNumbers);
            return Failure($"The result {drawing.WinningNumbers} is already posted for drawing {drawing.Name}; an Admin can correct it.",
                "RESULT_ALREADY_POSTED");
        }

        return Result<GradingSummaryDto>.Success(await GradeAsync(drawing, _maxTicketsPerRequest, ct));
    }

    public async Task<Result<GradingSummaryDto>> CorrectResultAsync(
        long drawingId, string? winningNumbers, string? reason, string correctedBy, CancellationToken ct)
    {
        var drawing = await LoadDrawingAsync(drawingId, ct);
        if (drawing is null)
            return Failure("Drawing not found.", "NOT_FOUND");
        if (ValidateNumbers(drawing, winningNumbers) is { } invalid)
            return Failure(invalid, "INVALID_REQUEST");
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength)
            return Failure($"A reason is required (at most {MaxReasonLength} characters).", "INVALID_REQUEST");
        if (drawing.WinningNumbers is null)
            return Failure($"No result is posted for drawing {drawing.Name}; post it instead.", "RESULT_NOT_POSTED");
        if (drawing.WinningNumbers == winningNumbers)
            return Failure($"{winningNumbers} is already the result of drawing {drawing.Name}.", "INVALID_REQUEST");

        var previous = drawing.WinningNumbers;
        var now = clock.GetUtcNow().UtcDateTime;
        drawing.WinningNumbers = winningNumbers;
        drawing.ResultVersion++;
        db.DrawingResultCorrections.Add(new DrawingResultCorrection
        {
            DrawingDetailId = drawing.Id,
            ResultVersion = drawing.ResultVersion,
            PreviousNumbers = previous,
            NewNumbers = winningNumbers!,
            Reason = reason,
            CorrectedBy = correctedBy,
            CorrectedAt = now
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another correction (or the first post) changed the result meanwhile; nothing was saved.
            db.ChangeTracker.Clear();
            return Failure($"The result of drawing {drawing.Name} changed meanwhile; reload and try again.", "CONFLICT");
        }

        logger.LogWarning(
            "Lottery drawing {DrawingId} ({DrawingName}) result corrected from {Previous} to {WinningNumbers} (version {Version}) by {CorrectedBy}: {Reason}",
            drawing.Id, drawing.Name, previous, winningNumbers, drawing.ResultVersion, correctedBy, reason);

        return Result<GradingSummaryDto>.Success(await GradeAsync(drawing, _maxTicketsPerRequest, ct));
    }

    public async Task<Result<GradingSummaryDto>> GradeDrawingAsync(long drawingId, CancellationToken ct)
    {
        var drawing = await LoadDrawingAsync(drawingId, ct);
        if (drawing is null)
            return Failure("Drawing not found.", "NOT_FOUND");
        if (drawing.WinningNumbers is null)
            return Failure($"No result is posted for drawing {drawing.Name}.", "RESULT_NOT_POSTED");

        return Result<GradingSummaryDto>.Success(await GradeAsync(drawing, _maxTicketsPerRequest, ct));
    }

    public async Task<IReadOnlyList<long>> GradeOutstandingDrawingsAsync(int maxDrawings, long afterDrawingId, CancellationToken ct)
    {
        var drawingIds = await db.DrawingDetails.AsNoTracking()
            .Where(d => d.Id > afterDrawingId
                        && d.WinningNumbers != null
                        && d.Tickets.Any(t => t.Status == TicketStatus.Pending || t.GradedVersion < d.ResultVersion))
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .Take(Math.Max(1, maxDrawings))
            .ToListAsync(ct);

        foreach (var drawingId in drawingIds)
        {
            db.ChangeTracker.Clear();
            var drawing = await LoadDrawingAsync(drawingId, ct);
            if (drawing?.WinningNumbers is null) continue;
            await GradeAsync(drawing, maxTickets: null, ct);
        }
        return drawingIds;
    }

    public async Task<List<DrawingResultDto>> GetRecentDrawingsAsync(int days, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var since = now.AddDays(-Math.Clamp(days, 1, MaxRecentDays));

        return await db.DrawingDetails.AsNoTracking()
            .Where(d => d.DrawingDate <= now && d.DrawingDate >= since)
            .OrderByDescending(d => d.DrawingDate).ThenByDescending(d => d.Id)
            .Take(MaxRecentDrawings)
            .Select(d => new DrawingResultDto(
                d.Id, d.LotteryGame.Name, d.LotteryGame.GameType, d.Name, d.DrawingDate,
                d.WinningNumbers, d.ResultPostedAt, d.ResultPostedBy,
                d.Tickets.Count(),
                d.Tickets.Count(t => t.Status == TicketStatus.Pending || t.GradedVersion < d.ResultVersion),
                d.ResultVersion,
                d.Corrections.OrderBy(c => c.ResultVersion)
                    .Select(c => new ResultCorrectionDto(c.ResultVersion, c.PreviousNumbers, c.NewNumbers, c.Reason, c.CorrectedBy, c.CorrectedAt))
                    .ToList()))
            .ToListAsync(ct);
    }

    private Task<DrawingDetail?> LoadDrawingAsync(long drawingId, CancellationToken ct) =>
        db.DrawingDetails.Include(d => d.LotteryGame).FirstOrDefaultAsync(d => d.Id == drawingId, ct);

    private static string? ValidateNumbers(DrawingDetail drawing, string? winningNumbers)
    {
        var digits = DigitCount(drawing.LotteryGame.GameType);
        return winningNumbers is null || winningNumbers.Length != digits || !winningNumbers.All(char.IsAsciiDigit)
            ? $"A {drawing.LotteryGame.Name} result is {digits} digits (0-9), e.g. \"{new string('7', digits)}\"."
            : null;
    }

    /// <summary>
    /// Grades the drawing's outstanding tickets, at most <paramref name="maxTickets"/> of them
    /// (null: all); the summary counts what is left.
    /// </summary>
    private async Task<GradingSummaryDto> GradeAsync(DrawingDetail drawing, int? maxTickets, CancellationToken ct)
    {
        var winningNumbers = drawing.WinningNumbers!;
        var version = drawing.ResultVersion;
        var drawingId = drawing.Id;
        var tally = new GradingTally();
        long afterTicketId = 0;
        var processed = 0;

        while (maxTickets is null || processed < maxTickets)
        {
            // Keyset paging: a ticket left as it was (ledger refused) is not read again in this run.
            var take = maxTickets is null ? GradingBatchSize : Math.Min(GradingBatchSize, maxTickets.Value - processed);
            var batch = await Outstanding(drawingId, version)
                .Where(t => t.Id > afterTicketId)
                .Include(t => t.Picks)
                .OrderBy(t => t.Id)
                .Take(take)
                .ToListAsync(ct);
            if (batch.Count == 0) break;
            afterTicketId = batch[^1].Id;
            processed += batch.Count;

            foreach (var ticket in batch)
            {
                var (changed, moneyMoved) = ticket.Status == TicketStatus.Pending
                    ? await GradePendingAsync(ticket, drawing, winningNumbers, tally, ct)
                    : await RegradeAsync(ticket, drawing, winningNumbers, tally, ct);
                if (!changed) continue;

                ticket.GradedVersion = version;
                ticket.GradedAt = clock.GetUtcNow().UtcDateTime;
                // Save each ticket whose money moved as soon as the ledger accepted it; the rest with the batch.
                if (moneyMoved) await db.SaveChangesAsync(ct);
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        // Not read in this run: past the ticket limit (refused ones were read, and are counted apart).
        var remaining = await Outstanding(drawingId, version).CountAsync(t => t.Id > afterTicketId, ct);

        logger.LogInformation(
            "Lottery drawing {DrawingId} graded against {WinningNumbers} (version {Version}): {Graded} graded, {Winners} winners, {TotalPaid:F2} paid, " +
            "{AwaitingPayout} awaiting payout, {Regraded} re-graded, {NetAdjustment:F2} adjusted, {AwaitingAdjustment} awaiting adjustment, {Remaining} left for the worker",
            drawingId, winningNumbers, version, tally.Graded, tally.Winners, tally.TotalPaid,
            tally.AwaitingPayout, tally.Regraded, tally.NetAdjustment, tally.AwaitingAdjustment, remaining);

        return new GradingSummaryDto(drawingId, winningNumbers, tally.Graded, tally.Winners, tally.TotalPaid, tally.AwaitingPayout,
            version, tally.Regraded, tally.NetAdjustment, tally.AwaitingAdjustment, remaining);
    }

    /// <summary>The drawing's tickets still to grade (pending) or re-grade (graded under an older result).</summary>
    private IQueryable<LotteryTicket> Outstanding(long drawingId, int version) =>
        db.LotteryTickets.Where(t => t.DrawingDetailId == drawingId
                                     && (t.Status == TicketStatus.Pending || t.GradedVersion < version));

    /// <summary>A never-graded ticket: pay it if it won. Not changed when the payout was not accepted.</summary>
    private async Task<(bool Changed, bool MoneyMoved)> GradePendingAsync(
        LotteryTicket ticket, DrawingDetail drawing, string winningNumbers, GradingTally tally, CancellationToken ct)
    {
        var payout = TicketPayout(ticket.Picks, winningNumbers);
        if (payout > 0)
        {
            var credit = await ledger.CreditAsync(PayoutReference(ticket.Id), LedgerCustomer.ById(ticket.CustomerId),
                payout, LedgerEntryType.WagerSettlement,
                $"Lottery {drawing.Name} {drawing.DrawingDate:yyyy-MM-dd} win, ticket {ticket.Id}", ct);
            if (!credit.IsSuccess)
            {
                tally.AwaitingPayout++;
                logger.LogWarning(
                    "Lottery ticket {TicketId} won {Payout:F2} but the payout was not accepted ({Outcome}: {Error}); it stays pending",
                    ticket.Id, payout, credit.Outcome, credit.Error);
                return (false, false);
            }
            tally.Winners++;
            tally.TotalPaid += payout;
        }

        ticket.Status = payout > 0 ? TicketStatus.Won : TicketStatus.Lost;
        ticket.Payout = payout;
        tally.Graded++;
        return (true, payout > 0);
    }

    /// <summary>
    /// A ticket graded under an earlier result: move the difference between its new and its old
    /// payout. Not changed when the ledger did not accept the difference (it keeps its grading).
    /// </summary>
    private async Task<(bool Changed, bool MoneyMoved)> RegradeAsync(
        LotteryTicket ticket, DrawingDetail drawing, string winningNumbers, GradingTally tally, CancellationToken ct)
    {
        var oldPayout = ticket.Payout ?? 0;
        var newPayout = TicketPayout(ticket.Picks, winningNumbers);
        var difference = newPayout - oldPayout;

        if (difference != 0)
        {
            var reference = CorrectionReference(ticket.Id, drawing.ResultVersion);
            var description = $"Lottery {drawing.Name} {drawing.DrawingDate:yyyy-MM-dd} result corrected to {winningNumbers}, ticket {ticket.Id}";
            var customer = LedgerCustomer.ById(ticket.CustomerId);
            var entry = difference > 0
                ? await ledger.CreditAsync(reference, customer, difference, LedgerEntryType.WagerSettlement, description, ct)
                : await ledger.DebitAsync(reference, customer, -difference, LedgerEntryType.WagerSettlement, description, ct);
            if (!entry.IsSuccess)
            {
                tally.AwaitingAdjustment++;
                logger.LogWarning(
                    "Lottery ticket {TicketId}: the correction's {Difference:F2} was not accepted ({Outcome}: {Error}); it keeps its earlier grading",
                    ticket.Id, difference, entry.Outcome, entry.Error);
                return (false, false);
            }
            tally.NetAdjustment += difference;
        }

        var newStatus = newPayout > 0 ? TicketStatus.Won : TicketStatus.Lost;
        if (newStatus != ticket.Status || difference != 0) tally.Regraded++;
        ticket.Status = newStatus;
        ticket.Payout = newPayout;
        return (true, difference != 0);
    }

    private static Result<GradingSummaryDto> Failure(string error, string code) => Result<GradingSummaryDto>.Failure(error, code);

    private sealed class GradingTally
    {
        public int Graded, Winners, AwaitingPayout, Regraded, AwaitingAdjustment;
        public decimal TotalPaid, NetAdjustment;
    }
}
