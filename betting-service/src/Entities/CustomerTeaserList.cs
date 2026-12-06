namespace BettingService.Entities;

/// <summary>
/// The teasers one customer is offered, when it does not get the base offering (legacy
/// <c>CustTeaser</c>). A customer without a list is offered every teaser marked
/// <see cref="TeaserSpec.IsBaseOffering"/>; a customer with a list, even an empty one, is offered
/// only the teasers on it. A suspended teaser is never offered, whatever the list says.
/// <see cref="CustomerId"/> is an accounts-service customer id.
/// </summary>
public class CustomerTeaserList
{
    public int CustomerId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public string UpdatedBy { get; set; } = string.Empty;

    public ICollection<CustomerTeaser> Teasers { get; set; } = new List<CustomerTeaser>();
}

/// <summary>One teaser on a customer's list.</summary>
public class CustomerTeaser
{
    public int CustomerId { get; set; }
    public int TeaserSpecId { get; set; }

    public CustomerTeaserList List { get; set; } = null!;
    public TeaserSpec TeaserSpec { get; set; } = null!;
}
