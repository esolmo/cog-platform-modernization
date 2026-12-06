using BettingService.Entities;

namespace BettingService.Models.Responses;

public class TeaserResponse
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public TeaserTieRule Ties { get; set; }
    public int MinPicks { get; set; }
    public int MaxPicks { get; set; }
    public bool IsSuspended { get; set; }
    public bool IsBaseOffering { get; set; }
    public List<TeaserSportRuleResponse> SportRules { get; set; } = [];
    public List<TeaserPayCardEntryResponse> PayCard { get; set; } = [];
}

public class TeaserSportRuleResponse
{
    public int SportTypeId { get; set; }
    public WagerItemType ItemType { get; set; }
    public decimal Points { get; set; }
}

public class TeaserPayCardEntryResponse
{
    public int LegsPicked { get; set; }
    public int LegsWon { get; set; }
    public decimal Price { get; set; }
}

/// <summary>The teasers a customer is offered, and where they come from.</summary>
public class CustomerTeasersResponse
{
    public int CustomerId { get; set; }

    /// <summary>
    /// True: the customer is offered only <see cref="ListedTeaserIds"/>. False: it gets the base offering.
    /// </summary>
    public bool HasOwnList { get; set; }

    /// <summary>The customer's own list, suspended teasers included; empty without one.</summary>
    public List<int> ListedTeaserIds { get; set; } = [];

    /// <summary>What the customer can place now, by name.</summary>
    public List<TeaserResponse> Offered { get; set; } = [];
}

/// <summary>A teaser's terms as accepted with a wager: the price it pays by number of legs won.</summary>
public class TeaserTermsResponse
{
    public int? TeaserId { get; set; }
    public string? Name { get; set; }
    public TeaserTieRule Ties { get; set; }
    public List<TeaserPayoutResponse> PayCard { get; set; } = [];
}

public class TeaserPayoutResponse
{
    public int Legs { get; set; }
    public decimal Price { get; set; }
}
