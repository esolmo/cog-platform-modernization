using LotteryService.Common;
using LotteryService.Data;
using LotteryService.Entities;
using LotteryService.Models;
using Microsoft.EntityFrameworkCore;

namespace LotteryService.Services;

/// <summary>What each game pays per unit staked (the legacy Parameters table's prize, per game).</summary>
public interface ILotteryPrizeService
{
    /// <summary>Every game, active or not, with its multipliers and who changed them last.</summary>
    Task<List<GamePrizesDto>> GetPrizesAsync(CancellationToken ct);

    /// <summary>
    /// Sets the game's straight and boxed multipliers. Sold tickets keep the prize stored at
    /// purchase; only tickets bought afterwards pay the new multipliers.
    /// </summary>
    Task<Result<GamePrizesDto>> UpdatePrizesAsync(int gameId, UpdatePrizesRequest request, string updatedBy, CancellationToken ct);
}

public class LotteryPrizeService(
    LotteryDbContext db,
    TimeProvider clock,
    ILogger<LotteryPrizeService> logger) : ILotteryPrizeService
{
    public async Task<List<GamePrizesDto>> GetPrizesAsync(CancellationToken ct) =>
        await db.LotteryGames.AsNoTracking()
            .OrderBy(g => g.Id)
            .Select(g => new GamePrizesDto(g.Id, g.Name, g.GameType, g.IsActive,
                g.StraightPrizeMultiplier, g.BoxedPrizeMultiplier, g.PrizesUpdatedAt, g.PrizesUpdatedBy))
            .ToListAsync(ct);

    public async Task<Result<GamePrizesDto>> UpdatePrizesAsync(
        int gameId, UpdatePrizesRequest request, string updatedBy, CancellationToken ct)
    {
        if ((Validate(request.StraightPrizeMultiplier, "Straight") ?? Validate(request.BoxedPrizeMultiplier, "Boxed")) is { } error)
            return Result<GamePrizesDto>.Failure(error, "INVALID_REQUEST");

        var game = await db.LotteryGames.FirstOrDefaultAsync(g => g.Id == gameId, ct);
        if (game is null)
            return Result<GamePrizesDto>.Failure($"Game {gameId} not found.", "NOT_FOUND");

        var previousStraight = game.StraightPrizeMultiplier;
        var previousBoxed = game.BoxedPrizeMultiplier;
        game.StraightPrizeMultiplier = request.StraightPrizeMultiplier;
        game.BoxedPrizeMultiplier = request.BoxedPrizeMultiplier;
        game.PrizesUpdatedAt = clock.GetUtcNow().UtcDateTime;
        game.PrizesUpdatedBy = updatedBy;
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Lottery game {GameId} ({GameName}) prizes changed by {UpdatedBy}: straight {PreviousStraight}x -> {Straight}x, boxed {PreviousBoxed}x -> {Boxed}x",
            game.Id, game.Name, updatedBy, previousStraight, game.StraightPrizeMultiplier, previousBoxed, game.BoxedPrizeMultiplier);

        return Result<GamePrizesDto>.Success(new GamePrizesDto(game.Id, game.Name, game.GameType, game.IsActive,
            game.StraightPrizeMultiplier, game.BoxedPrizeMultiplier, game.PrizesUpdatedAt, game.PrizesUpdatedBy));
    }

    /// <summary>Why <paramref name="multiplier"/> cannot be set (null: it can).</summary>
    public static string? Validate(decimal multiplier, string pickType)
    {
        if (multiplier < LotteryPrizes.MinMultiplier || multiplier > LotteryPrizes.MaxMultiplier)
            return $"{pickType} prize multiplier must be between {LotteryPrizes.MinMultiplier:0} and {LotteryPrizes.MaxMultiplier:0}.";
        if (decimal.Round(multiplier, 2) != multiplier)
            return $"{pickType} prize multiplier can have at most 2 decimals.";
        return null;
    }
}
