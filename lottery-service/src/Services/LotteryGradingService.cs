using Cog.ServiceDefaults.Ledger;
using LotteryService.Common;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using Microsoft.EntityFrameworkCore;

namespace LotteryService.Services;

public interface ILotteryGradingService
{
    /// <summary>
    /// Records a drawing's result and grades its tickets. Posting the same result again only
    /// grades again (a retry); a different result is refused: a posted result never changes.
    /// </summary>
    Task<Result<GradingSummaryDto>> PostResultAsync(long drawingId, string? winningNumbers, string postedBy, CancellationToken ct);

    /// <summary>Grades the drawing's pending tickets against its posted result (retries unpaid winners).</summary>
    Task<Result<GradingSummaryDto>> GradeDrawingAsync(long drawingId, CancellationToken ct);

    /// <summary>
    /// Drawings held in the last <paramref name="days"/> days, newest first, with their results and
    /// how many of their tickets are still pending.
    /// </summary>
    Task<List<DrawingResultDto>> GetRecentDrawingsAsync(int days, CancellationToken ct);
}

/// <summary>
/// Grades lottery tickets once their drawing's result is posted. A pick wins when its numbers
/// equal the drawn digits in order; boxed picks were expanded into one straight entry per
/// permutation at purchase, so the same rule grades them. A winning ticket is paid the sum of its
/// winning picks' prizes, credited through accounts-service with the reference
/// <c>lottery:ticket:{id}:payout</c>, so grading can run again after any failure without paying
/// twice. A ticket is marked won only after its payout was accepted.
/// </summary>
public sealed class LotteryGradingService(
    LotteryDbContext db,
    IAccountsLedgerClient ledger,
    TimeProvider clock,
    ILogger<LotteryGradingService> logger) : ILotteryGradingService
{
    /// <summary>Tickets loaded per round trip while grading.</summary>
    public const int GradingBatchSize = 500;

    /// <summary>The longest look-back for <see cref="GetRecentDrawingsAsync"/>, and the most drawings it returns.</summary>
    public const int MaxRecentDays = 31, MaxRecentDrawings = 200;

    public static string PayoutReference(long ticketId) => $"lottery:ticket:{ticketId}:payout";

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
        var drawing = await db.DrawingDetails.Include(d => d.LotteryGame).FirstOrDefaultAsync(d => d.Id == drawingId, ct);
        if (drawing is null)
            return Failure("Drawing not found.", "NOT_FOUND");

        var digits = DigitCount(drawing.LotteryGame.GameType);
        if (winningNumbers is null || winningNumbers.Length != digits || !winningNumbers.All(char.IsAsciiDigit))
            return Failure($"A {drawing.LotteryGame.Name} result is {digits} digits (0-9), e.g. \"{new string('7', digits)}\".", "INVALID_REQUEST");

        var now = clock.GetUtcNow().UtcDateTime;
        if (drawing.DrawingDate > now)
            return Failure($"Drawing {drawing.Name} takes place at {drawing.DrawingDate:yyyy-MM-dd HH:mm} UTC; post its result after that.", "DRAWING_NOT_HELD");

        if (drawing.WinningNumbers is null)
        {
            drawing.WinningNumbers = winningNumbers;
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
            return Failure($"The result {drawing.WinningNumbers} is already posted for drawing {drawing.Name}; a posted result is not changed.",
                "RESULT_ALREADY_POSTED");
        }

        return Result<GradingSummaryDto>.Success(await GradeAsync(drawing, ct));
    }

    public async Task<Result<GradingSummaryDto>> GradeDrawingAsync(long drawingId, CancellationToken ct)
    {
        var drawing = await db.DrawingDetails.Include(d => d.LotteryGame).FirstOrDefaultAsync(d => d.Id == drawingId, ct);
        if (drawing is null)
            return Failure("Drawing not found.", "NOT_FOUND");
        if (drawing.WinningNumbers is null)
            return Failure($"No result is posted for drawing {drawing.Name}.", "RESULT_NOT_POSTED");

        return Result<GradingSummaryDto>.Success(await GradeAsync(drawing, ct));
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
                d.Tickets.Count(t => t.Status == TicketStatus.Pending)))
            .ToListAsync(ct);
    }

    private async Task<GradingSummaryDto> GradeAsync(DrawingDetail drawing, CancellationToken ct)
    {
        var winningNumbers = drawing.WinningNumbers!;
        int graded = 0, winners = 0, awaitingPayout = 0;
        decimal totalPaid = 0;
        long afterTicketId = 0;

        while (true)
        {
            // Keyset paging: a winner left pending (payout refused) is not read again in this run.
            var batch = await db.LotteryTickets
                .Include(t => t.Picks)
                .Where(t => t.DrawingDetailId == drawing.Id && t.Status == TicketStatus.Pending && t.Id > afterTicketId)
                .OrderBy(t => t.Id)
                .Take(GradingBatchSize)
                .ToListAsync(ct);
            if (batch.Count == 0) break;
            afterTicketId = batch[^1].Id;

            foreach (var ticket in batch)
            {
                var payout = TicketPayout(ticket.Picks, winningNumbers);
                if (payout > 0)
                {
                    var credit = await ledger.CreditAsync(PayoutReference(ticket.Id), LedgerCustomer.ById(ticket.CustomerId),
                        payout, LedgerEntryType.WagerSettlement,
                        $"Lottery {drawing.Name} {drawing.DrawingDate:yyyy-MM-dd} win, ticket {ticket.Id}", ct);
                    if (!credit.IsSuccess)
                    {
                        awaitingPayout++;
                        logger.LogWarning(
                            "Lottery ticket {TicketId} won {Payout:F2} but the payout was not accepted ({Outcome}: {Error}); it stays pending",
                            ticket.Id, payout, credit.Outcome, credit.Error);
                        continue;
                    }
                    winners++;
                    totalPaid += payout;
                }

                ticket.Status = payout > 0 ? TicketStatus.Won : TicketStatus.Lost;
                ticket.Payout = payout;
                ticket.GradedAt = clock.GetUtcNow().UtcDateTime;
                graded++;

                // Save each winner as soon as it is paid; losers are saved with the batch.
                if (payout > 0) await db.SaveChangesAsync(ct);
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        logger.LogInformation(
            "Lottery drawing {DrawingId} graded against {WinningNumbers}: {Graded} tickets, {Winners} winners, {TotalPaid:F2} paid, {AwaitingPayout} awaiting payout",
            drawing.Id, winningNumbers, graded, winners, totalPaid, awaitingPayout);

        return new GradingSummaryDto(drawing.Id, winningNumbers, graded, winners, totalPaid, awaitingPayout);
    }

    private static Result<GradingSummaryDto> Failure(string error, string code) => Result<GradingSummaryDto>.Failure(error, code);
}
