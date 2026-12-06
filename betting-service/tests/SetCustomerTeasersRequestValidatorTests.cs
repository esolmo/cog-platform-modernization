using BettingService.Models.Requests;
using FluentAssertions;

namespace BettingService.Tests;

public class SetCustomerTeasersRequestValidatorTests
{
    private readonly SetCustomerTeasersRequestValidator _validator = new();

    [Fact]
    public void AnEmptyList_IsValid() =>
        _validator.Validate(new SetCustomerTeasersRequest()).IsValid.Should().BeTrue();

    [Fact]
    public void ANullList_IsRefused_WithoutThrowing() =>
        _validator.Validate(new SetCustomerTeasersRequest { TeaserIds = null! }).IsValid.Should().BeFalse();

    [Fact]
    public void ATeaserListedTwice_IsRefused() =>
        _validator.Validate(new SetCustomerTeasersRequest { TeaserIds = [1, 2, 1] }).IsValid.Should().BeFalse();

    [Fact]
    public void ANonPositiveId_IsRefused() =>
        _validator.Validate(new SetCustomerTeasersRequest { TeaserIds = [0] }).IsValid.Should().BeFalse();

    [Fact]
    public void MoreThanTheMaximum_IsRefused() =>
        _validator.Validate(new SetCustomerTeasersRequest
        {
            TeaserIds = [.. Enumerable.Range(1, SetCustomerTeasersRequestValidator.MaxTeasers + 1)]
        }).IsValid.Should().BeFalse();
}
