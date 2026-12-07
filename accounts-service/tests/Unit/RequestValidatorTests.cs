using AccountsService.Entities;
using AccountsService.Models.Requests;
using FluentAssertions;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>
/// Agent and customer request bodies: an empty or malformed login name used to be stored
/// (an agent with no login, whose sign-in could not be provisioned).
/// </summary>
public class RequestValidatorTests
{
    private readonly CreateAgentRequestValidator _agents = new();
    private readonly CreateCustomerRequestValidator _customers = new();

    private static CreateAgentRequest Agent(string loginName = "agent01") =>
        new() { LoginName = loginName, CreditLimitMax = 1000m, WagerLimitMax = 100m };

    private static CreateCustomerRequest Customer(string loginName = "player01") =>
        new() { LoginName = loginName, AgentId = 1, CreditLimit = 500m };

    [Theory]
    [InlineData("abc")]
    [InlineData("demomaster")]
    [InlineData("ag_1.b-2")]
    public void ValidLoginNames_AreAccepted(string loginName)
    {
        _agents.Validate(Agent(loginName)).IsValid.Should().BeTrue();
        _customers.Validate(Customer(loginName)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]               // the empty body that created an agent with no login
    [InlineData("   ")]
    [InlineData("ab")]             // shorter than auth-service's minimum
    [InlineData("elevenchars")]    // wider than the 10-character column
    [InlineData("has space")]
    [InlineData("bad;name")]
    public void InvalidLoginNames_AreRefused(string loginName)
    {
        _agents.Validate(Agent(loginName)).Errors.Should().ContainSingle(e => e.PropertyName == nameof(CreateAgentRequest.LoginName));
        _customers.Validate(Customer(loginName)).Errors.Should().ContainSingle(e => e.PropertyName == nameof(CreateCustomerRequest.LoginName));
    }

    [Fact]
    public void EmptyAgentBody_IsRefused()
    {
        _agents.Validate(new CreateAgentRequest()).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AgentNumbersAndEnums_AreChecked()
    {
        var request = Agent();
        request.ParentAgentId = 0;
        request.AgentType = (AgentType)99;
        request.CreditLimitMax = -1m;
        request.WagerLimitMax = -1m;
        request.CommissionType = (CommissionType)99;
        request.CommissionRate = 101m;

        _agents.Validate(request).Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(
        [
            nameof(CreateAgentRequest.ParentAgentId), nameof(CreateAgentRequest.AgentType),
            nameof(CreateAgentRequest.CreditLimitMax), nameof(CreateAgentRequest.WagerLimitMax),
            nameof(CreateAgentRequest.CommissionType), nameof(CreateAgentRequest.CommissionRate),
        ]);
    }

    [Fact]
    public void TopLevelAgent_HasNoParent()
    {
        _agents.Validate(Agent()).IsValid.Should().BeTrue();
    }

    [Fact]
    public void CustomerFields_AreChecked()
    {
        var request = Customer();
        request.AgentId = 0;
        request.Email = "not-an-email";
        request.Phone = new string('1', 51);
        request.AlternateLoginName = new string('a', 21);
        request.OddsFormat = (OddsFormat)99;
        request.CreditLimit = -1m;
        request.MaxParlayPayout = -1m;

        _customers.Validate(request).Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(
        [
            nameof(CreateCustomerRequest.AgentId), nameof(CreateCustomerRequest.Email),
            nameof(CreateCustomerRequest.Phone), nameof(CreateCustomerRequest.AlternateLoginName),
            nameof(CreateCustomerRequest.OddsFormat), nameof(CreateCustomerRequest.CreditLimit),
            nameof(CreateCustomerRequest.MaxParlayPayout),
        ]);
    }

    [Fact]
    public void BlankCustomerEmail_IsAllowed()
    {
        var request = Customer();
        request.Email = "";

        _customers.Validate(request).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AgentUpdates_AreChecked_OnlyForTheFieldsSent()
    {
        var validator = new UpdateAgentRequestValidator();

        validator.Validate(new UpdateAgentRequest()).IsValid.Should().BeTrue();
        validator.Validate(new UpdateAgentRequest
        {
            Name = new string('n', 101), CreditLimitMax = -1m, WagerLimitMax = -1m,
            CommissionType = (CommissionType)99, CommissionRate = 500m,
        }).Errors.Should().HaveCount(5);
    }

    [Fact]
    public void LimitsAndMoves_RefuseNegativesAndMissingParents()
    {
        new UpdateAgentCreditLimitsRequestValidator().Validate(new UpdateAgentCreditLimitsRequest { CreditLimitMax = -1m })
            .IsValid.Should().BeFalse();
        new UpdateCreditLimitRequestValidator().Validate(new UpdateCreditLimitRequest { HardCreditLimit = -1m })
            .IsValid.Should().BeFalse();
        new MoveAgentRequestValidator().Validate(new MoveAgentRequest()).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CustomerUpdates_RefuseValuesTheColumnsCannotHold()
    {
        var validator = new UpdateCustomerRequestValidator();

        validator.Validate(new UpdateCustomerRequest { Email = "" }).IsValid.Should().BeTrue();
        validator.Validate(new UpdateCustomerRequest
        {
            AlternateLoginName = new string('a', 21), Email = "nope", Phone = new string('1', 51), OddsFormat = (OddsFormat)99,
        }).Errors.Should().HaveCount(4);
    }
}
