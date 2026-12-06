namespace BettingService.Entities;

public class WagerItem
{
    public int Id { get; set; }
    public int WagerId { get; set; }
    public int GamePeriodId { get; set; }
    public WagerItemType ItemType { get; set; }
    public WagerSide Side { get; set; }
    /// <summary>The price (American odds) the leg was accepted at.</summary>
    public decimal LineAtTimeOfWager { get; set; }

    /// <summary>
    /// The points the leg was accepted at: the home team's spread for a spread leg, the total for
    /// a total leg, null for a moneyline. Grading uses these, never the game's current line,
    /// which can move after the wager is placed.
    /// </summary>
    public decimal? PointsAtTimeOfWager { get; set; }
    public WagerItemStatus Status { get; set; } = WagerItemStatus.Pending;
    public int? HomeScore { get; set; }
    public int? AwayScore { get; set; }

    public Wager Wager { get; set; } = null!;
    public GamePeriod GamePeriod { get; set; } = null!;
}

public enum WagerItemType
{
    Spread = 1,
    MoneyLine = 2,
    Total = 3,
    TeamTotal = 4
}

public enum WagerSide
{
    Home = 1,
    Away = 2,
    Over = 3,
    Under = 4
}

public enum WagerItemStatus
{
    Pending = 1,
    Won = 2,
    Lost = 3,
    Push = 4,
    NoAction = 5
}
