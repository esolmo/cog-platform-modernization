namespace LotteryService.Entities;

public enum LotteryGameType
{
    Pick3 = 1,
    Pick4 = 2
}

public enum PickType
{
    Straight = 1,
    Boxed = 2
}

/// <summary>Bounds of a game's prize multipliers.</summary>
public static class LotteryPrizes
{
    public const decimal DefaultMultiplier = 100m;
    public const decimal MinMultiplier = 1m;
    public const decimal MaxMultiplier = 10_000m;
}

public class LotteryGame
{
    public int Id { get; set; }
    public LotteryGameType GameType { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    /// <summary>Prize per unit staked on a straight pick (legacy default 100).</summary>
    public decimal StraightPrizeMultiplier { get; set; } = LotteryPrizes.DefaultMultiplier;

    /// <summary>
    /// Prize per unit staked on each permutation of a boxed pick: the stake is split over the
    /// permutations, so a boxed winner gets this times its share (legacy default 100).
    /// </summary>
    public decimal BoxedPrizeMultiplier { get; set; } = LotteryPrizes.DefaultMultiplier;

    /// <summary>When the multipliers last changed (null: never since the defaults).</summary>
    public DateTime? PrizesUpdatedAt { get; set; }

    /// <summary>Who last changed the multipliers.</summary>
    public string? PrizesUpdatedBy { get; set; }

    /// <summary>The multiplier a purchase of <paramref name="pickType"/> uses.</summary>
    public decimal PrizeMultiplierFor(PickType pickType) =>
        pickType == PickType.Boxed ? BoxedPrizeMultiplier : StraightPrizeMultiplier;

    public ICollection<DrawingDetail> Drawings { get; set; } = new List<DrawingDetail>();
}
