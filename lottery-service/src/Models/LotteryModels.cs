using LotteryService.Entities;

namespace LotteryService.Models;

public record LotteryGameDto(int Id, string Name, LotteryGameType GameType, bool IsActive);

public record DrawingDetailDto(
    long Id,
    int LotteryGameId,
    string GameName,
    string Name,
    DateTime DrawingDate,
    string TimeZoneId,
    int MinutesToDraw);

public record PickRequest(int Number1, int Number2, int Number3, int Number4, decimal Amount);

public record PurchaseRequest(
    long DrawingDetailId,
    DateTime DateToPlay,
    PickType PickType,
    List<PickRequest> Picks);

public record PickEntryDto(
    int Number1,
    int Number2,
    int Number3,
    int Number4,
    PickType PickType,
    int PlayCount,
    decimal Amount,
    decimal Cost,
    decimal Prize);

public record TicketDto(
    long Id,
    long DrawingDetailId,
    string DrawingName,
    DateTime DateToPlay,
    DateTime EventDate,
    decimal Total,
    string Description,
    DateTime PurchasedAt,
    List<PickEntryDto> Picks,
    TicketStatus Status,
    decimal? Payout,
    DateTime? GradedAt,
    string? WinningNumbers,
    LotteryGameType GameType);

/// <summary>A drawing's result: the drawn digits in order, "123" (Pick 3) or "1234" (Pick 4).</summary>
public record PostResultRequest(string WinningNumbers);

/// <summary>What a grading run did.</summary>
/// <param name="TicketsGraded">Tickets graded by this run (won or lost).</param>
/// <param name="TicketsAwaitingPayout">
/// Winning tickets left pending because accounts-service did not accept the payout; grade the
/// drawing again to retry them (the payout reference makes a retry safe).
/// </param>
public record GradingSummaryDto(
    long DrawingId,
    string WinningNumbers,
    int TicketsGraded,
    int Winners,
    decimal TotalPaid,
    int TicketsAwaitingPayout);

/// <summary>A drawing that has taken place, with its result (if posted) and its tickets' grading.</summary>
public record DrawingResultDto(
    long Id,
    string GameName,
    LotteryGameType GameType,
    string Name,
    DateTime DrawingDate,
    string? WinningNumbers,
    DateTime? ResultPostedAt,
    string? ResultPostedBy,
    int TicketCount,
    int PendingTicketCount);

public record PurchaseSummaryDto(
    string User,
    DateTime StartDate,
    DateTime EndDate,
    int TotalTickets,
    decimal TotalCost,
    decimal TotalPrize);

public record BalanceValidationResult(bool Sufficient, decimal Available, decimal Required);
