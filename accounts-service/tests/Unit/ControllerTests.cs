using System.Security.Claims;
using AccountsService.Common;
using AccountsService.Controllers;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Models.Responses;
using AccountsService.Services;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using NSubstitute;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>Signed-in callers for controller tests (access decisions themselves are stubbed).</summary>
internal static class ControllerCallers
{
    public static ClaimsPrincipal Of(CogUserType type, string login = "caller", int? domainId = null, params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(CogClaimTypes.Subject,   "1"),
            new(CogClaimTypes.LoginName, login),
            new(CogClaimTypes.UserType,  ((int)type).ToString()),
        };
        if (domainId is not null) claims.Add(new Claim(CogClaimTypes.DomainId, domainId.Value.ToString()));
        claims.AddRange(roles.Select(r => new Claim(CogClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    public static ClaimsPrincipal Agent    => Of(CogUserType.Agent, "agent01", 1, CogRoles.Agent);
    public static ClaimsPrincipal Customer => Of(CogUserType.Customer, "player01", 10, CogRoles.CustomerWeb);
    public static ClaimsPrincipal Service  => Of(CogUserType.Service, "betting-service", null, CogRoles.Service);

    public static T On<T>(this T controller, ClaimsPrincipal user) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } };
        return controller;
    }

    public static int? StatusOf(this IActionResult result) => result switch
    {
        ForbidResult           => StatusCodes.Status403Forbidden,
        IStatusCodeActionResult s => s.StatusCode,
        _                      => null,
    };

    public static object? ValueOf(this IActionResult result) => (result as ObjectResult)?.Value;
}

// ─── Agents ──────────────────────────────────────────────────────────────────

public class AgentsControllerTests
{
    private static readonly DateTime Week = new(2026, 11, 28);

    private readonly IAgentService         _agents = Substitute.For<IAgentService>();
    private readonly IAccountAccessService _access = Substitute.For<IAccountAccessService>();
    private readonly AgentsController      _sut;

    public AgentsControllerTests()
    {
        _sut = new AgentsController(_agents, _access).On(ControllerCallers.Agent);
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    private void Deny(int agentId) =>
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), agentId, Arg.Any<CancellationToken>()).Returns(false);

    private static Result<T> Fail<T>(string code) => Result<T>.Failure("nope", code);
    private static AgentResponse Agent(int id) => new() { Id = id, LoginName = $"agent{id}" };

    public static TheoryData<string> GuardedRoutes =>
    [
        "get", "sub-agents", "hierarchy", "all-ids", "update", "credit-limits", "deactivate",
        "position", "figures", "makeup", "distribution", "history", "calculate", "confirm",
    ];

    private Task<IActionResult> Call(string route) => route switch
    {
        "get"           => _sut.GetAgent(5, default),
        "sub-agents"    => _sut.GetSubAgents(5, default),
        "hierarchy"     => _sut.GetHierarchy(5, default),
        "all-ids"       => _sut.GetAllSubAgentIds(5, default),
        "update"        => _sut.UpdateAgent(5, new UpdateAgentRequest(), default),
        "credit-limits" => _sut.UpdateCreditLimits(5, new UpdateAgentCreditLimitsRequest(), default),
        "deactivate"    => _sut.DeactivateAgent(5, "boss", default),
        "position"      => _sut.GetPosition(5, default),
        "figures"       => _sut.GetFigures(5, null, null, default),
        "makeup"        => _sut.GetMakeup(5, default),
        "distribution"  => _sut.GetDistribution(5, Week, default),
        "history"       => _sut.GetDistributionHistory(5),
        "calculate"     => _sut.CalculateDistribution(5, Week, "boss", default),
        "confirm"       => _sut.ConfirmDistribution(5, Week, "boss", default),
        _               => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    [Theory]
    [MemberData(nameof(GuardedRoutes))]
    public async Task EveryAgentRoute_OutsideTheCallersTree_IsForbiddenWithoutTouchingTheService(string route)
    {
        Deny(5);

        (await Call(route)).StatusOf().Should().Be(403);
        _agents.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task ListAgents_IsFilteredToTheCallersScope()
    {
        _agents.ListAllAsync(default).Returns(Result<IReadOnlyList<AgentResponse>>.Success([Agent(1), Agent(2), Agent(3)]));
        _access.GetAccessibleAgentIdsAsync(Arg.Any<CogPrincipal>(), default).Returns(new HashSet<int> { 2, 3 });

        var result = await _sut.ListAgents(default);

        result.ValueOf().Should().BeAssignableTo<IEnumerable<AgentResponse>>()
            .Which.Select(a => a.Id).Should().Equal(2, 3);
    }

    [Fact]
    public async Task ListAgents_WithUnrestrictedScope_ReturnsEveryone()
    {
        _agents.ListAllAsync(default).Returns(Result<IReadOnlyList<AgentResponse>>.Success([Agent(1), Agent(2)]));
        _access.GetAccessibleAgentIdsAsync(Arg.Any<CogPrincipal>(), default).Returns((IReadOnlySet<int>?)null);

        var result = await _sut.ListAgents(default);

        result.ValueOf().Should().BeAssignableTo<IEnumerable<AgentResponse>>().Which.Should().HaveCount(2);
    }

    [Fact]
    public async Task PositionSummary_IsFilteredToTheCallersScope()
    {
        _agents.GetPositionSummaryAsync(default).Returns(Result<IReadOnlyList<AgentPositionSummaryResponse>>.Success(
            [new() { AgentId = 1 }, new() { AgentId = 2 }]));
        _access.GetAccessibleAgentIdsAsync(Arg.Any<CogPrincipal>(), default).Returns(new HashSet<int> { 1 });

        var scoped = await _sut.GetPositionSummary(default);

        scoped.ValueOf().Should().BeAssignableTo<IEnumerable<AgentPositionSummaryResponse>>()
            .Which.Select(a => a.AgentId).Should().Equal(1);

        _access.GetAccessibleAgentIdsAsync(Arg.Any<CogPrincipal>(), default).Returns((IReadOnlySet<int>?)null);
        (await _sut.GetPositionSummary(default)).ValueOf()
            .Should().BeAssignableTo<IEnumerable<AgentPositionSummaryResponse>>().Which.Should().HaveCount(2);
    }

    [Fact]
    public async Task ReadRoutes_AnswerOkOrNotFound()
    {
        _agents.GetAgentByIdAsync(5, default).Returns(Result<AgentResponse>.Success(Agent(5)));
        _agents.GetSubAgentsAsync(5, default).Returns(Result<IReadOnlyList<AgentResponse>>.Success([]));
        _agents.GetHierarchyAsync(5, default).Returns(Fail<AgentHierarchyNode>("NOT_FOUND"));
        _agents.GetAllSubAgentIdsAsync(5, default).Returns(Result<IReadOnlyList<int>>.Success([5]));
        _agents.GetPositionAsync(5, default).Returns(Fail<AgentPositionResponse>("NOT_FOUND"));
        _agents.GetMakeupAsync(5, default).Returns(Fail<AgentMakeupResponse>("NOT_FOUND"));
        _agents.GetDistributionAsync(5, Week, default).Returns(Fail<AgentDistributionResponse>("NOT_FOUND"));
        _agents.GetDistributionHistoryAsync(5, 12, default)
            .Returns(Fail<IReadOnlyList<AgentDistributionResponse>>("NOT_FOUND"));

        (await Call("get")).StatusOf().Should().Be(200);
        (await Call("sub-agents")).StatusOf().Should().Be(200);
        (await Call("hierarchy")).StatusOf().Should().Be(404);
        (await Call("all-ids")).StatusOf().Should().Be(200);
        (await Call("position")).StatusOf().Should().Be(404);
        (await Call("makeup")).StatusOf().Should().Be(404);
        (await Call("distribution")).StatusOf().Should().Be(404);
        (await Call("history")).StatusOf().Should().Be(404);
    }

    [Fact]
    public async Task ReadRoutes_ForAKnownAgent_AnswerOk()
    {
        _agents.GetAgentByIdAsync(5, default).Returns(Fail<AgentResponse>("NOT_FOUND"));
        _agents.GetHierarchyAsync(5, default).Returns(Result<AgentHierarchyNode>.Success(new AgentHierarchyNode()));
        _agents.GetPositionAsync(5, default).Returns(Result<AgentPositionResponse>.Success(new AgentPositionResponse()));
        _agents.GetMakeupAsync(5, default).Returns(Result<AgentMakeupResponse>.Success(new AgentMakeupResponse()));
        _agents.GetDistributionAsync(5, Week, default).Returns(Result<AgentDistributionResponse>.Success(new AgentDistributionResponse()));
        _agents.GetDistributionHistoryAsync(5, 12, default)
            .Returns(Result<IReadOnlyList<AgentDistributionResponse>>.Success([]));

        (await Call("get")).StatusOf().Should().Be(404);
        (await Call("hierarchy")).StatusOf().Should().Be(200);
        (await Call("position")).StatusOf().Should().Be(200);
        (await Call("makeup")).StatusOf().Should().Be(200);
        (await Call("distribution")).StatusOf().Should().Be(200);
        (await Call("history")).StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task Figures_DefaultToMondayOfThisWeekThroughToday()
    {
        _agents.GetFiguresAsync(5, Arg.Any<DateTime>(), Arg.Any<DateTime>(), default)
            .Returns(Result<AgentFiguresResponse>.Success(new AgentFiguresResponse()));

        (await _sut.GetFigures(5, null, null, default)).StatusOf().Should().Be(200);

        var call  = _agents.ReceivedCalls().Single().GetArguments();
        var from  = (DateTime)call[1]!;
        var to    = (DateTime)call[2]!;
        var today = DateTime.UtcNow.Date;
        from.DayOfWeek.Should().Be(DayOfWeek.Monday);
        from.Should().BeOnOrBefore(today).And.BeAfter(today.AddDays(-7));
        to.Should().Be(today);
    }

    [Fact]
    public async Task Figures_UseTheDatesGivenWithoutTheirTime()
    {
        _agents.GetFiguresAsync(5, new DateTime(2026, 11, 1), new DateTime(2026, 11, 7), default)
            .Returns(Fail<AgentFiguresResponse>("NOT_FOUND"));

        var result = await _sut.GetFigures(5, new DateTime(2026, 11, 1, 13, 0, 0), new DateTime(2026, 11, 7, 23, 0, 0), default);

        result.StatusOf().Should().Be(404);
    }

    [Theory]
    [InlineData(null, "DUPLICATE_LOGIN", 409)]
    [InlineData(null, "PARENT_NOT_FOUND", 404)]
    [InlineData(null, "CREDIT_LIMIT_EXCEEDS_PARENT", 400)]
    [InlineData(null, "SOMETHING_ELSE", 400)]
    [InlineData(null, null, 201)]
    public async Task CreateAgent_MapsTheOutcome(int? parentId, string? errorCode, int status)
    {
        _access.CanCreateTopLevelAgent(Arg.Any<CogPrincipal>()).Returns(true);
        _agents.CreateAgentAsync(Arg.Any<CreateAgentRequest>(), default)
            .Returns(errorCode is null ? Result<AgentResponse>.Success(Agent(9)) : Fail<AgentResponse>(errorCode));

        var result = await _sut.CreateAgent(new CreateAgentRequest { ParentAgentId = parentId }, default);

        result.StatusOf().Should().Be(status);
        if (status == 201) result.Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(9);
    }

    [Fact]
    public async Task CreateAgent_TopLevelWithoutTheRight_IsForbidden()
    {
        _access.CanCreateTopLevelAgent(Arg.Any<CogPrincipal>()).Returns(false);

        (await _sut.CreateAgent(new CreateAgentRequest(), default)).StatusOf().Should().Be(403);
        await _agents.DidNotReceiveWithAnyArgs().CreateAgentAsync(default!, default);
    }

    [Fact]
    public async Task CreateAgent_UnderAnAgentOutsideTheTree_IsForbidden()
    {
        Deny(7);

        (await _sut.CreateAgent(new CreateAgentRequest { ParentAgentId = 7 }, default)).StatusOf().Should().Be(403);
        _access.DidNotReceive().CanCreateTopLevelAgent(Arg.Any<CogPrincipal>());
    }

    [Fact]
    public async Task CreateAgent_UnderAnAgentInsideTheTree_GoesThrough()
    {
        _agents.CreateAgentAsync(Arg.Any<CreateAgentRequest>(), default).Returns(Result<AgentResponse>.Success(Agent(9)));

        (await _sut.CreateAgent(new CreateAgentRequest { ParentAgentId = 7 }, default)).StatusOf().Should().Be(201);
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    public async Task UpdateAgent_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.UpdateAgentAsync(5, Arg.Any<UpdateAgentRequest>(), default)
            .Returns(errorCode is null ? Result<AgentResponse>.Success(Agent(5)) : Fail<AgentResponse>(errorCode));

        (await Call("update")).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("CREDIT_LIMIT_EXCEEDS_PARENT", 400)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task UpdateCreditLimits_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.UpdateCreditLimitsAsync(5, Arg.Any<UpdateAgentCreditLimitsRequest>(), default)
            .Returns(errorCode is null ? Result<AgentResponse>.Success(Agent(5)) : Fail<AgentResponse>(errorCode));

        (await Call("credit-limits")).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("PARENT_NOT_FOUND", 404)]
    [InlineData("CIRCULAR_HIERARCHY", 400)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task MoveAgent_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.MoveAgentAsync(5, Arg.Any<MoveAgentRequest>(), default)
            .Returns(errorCode is null ? Result<AgentResponse>.Success(Agent(5)) : Fail<AgentResponse>(errorCode));

        (await _sut.MoveAgent(5, new MoveAgentRequest { NewParentAgentId = 6 }, default)).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public async Task MoveAgent_WhenEitherEndIsOutsideTheTree_IsForbidden(int deniedAgentId)
    {
        Deny(deniedAgentId);

        (await _sut.MoveAgent(5, new MoveAgentRequest { NewParentAgentId = 6 }, default)).StatusOf().Should().Be(403);
        await _agents.DidNotReceiveWithAnyArgs().MoveAgentAsync(default, default!, default);
    }

    [Theory]
    [InlineData(null, 204)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("HAS_ACTIVE_CUSTOMERS", 409)]
    [InlineData("HAS_ACTIVE_SUBAGENTS", 409)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task DeactivateAgent_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.DeactivateAgentAsync(5, "boss", default)
            .Returns(errorCode is null ? Result.Success() : Result.Failure("nope", errorCode));

        (await Call("deactivate")).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("ALREADY_CONFIRMED", 409)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task CalculateDistribution_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.CalculateDistributionAsync(5, Week, "boss", default).Returns(errorCode is null
            ? Result<AgentDistributionResponse>.Success(new AgentDistributionResponse())
            : Fail<AgentDistributionResponse>(errorCode));

        (await Call("calculate")).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("NOT_CALCULATED", 400)]
    [InlineData("ALREADY_CONFIRMED", 409)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task ConfirmDistribution_MapsTheOutcome(string? errorCode, int status)
    {
        _agents.ConfirmDistributionAsync(5, Week, "boss", default).Returns(errorCode is null
            ? Result<AgentDistributionResponse>.Success(new AgentDistributionResponse())
            : Fail<AgentDistributionResponse>(errorCode));

        (await Call("confirm")).StatusOf().Should().Be(status);
    }
}

// ─── Customers ───────────────────────────────────────────────────────────────

public class CustomersControllerTests
{
    private readonly ICustomerService      _customers = Substitute.For<ICustomerService>();
    private readonly IAccountAccessService _access    = Substitute.For<IAccountAccessService>();
    private readonly CustomersController   _sut;

    public CustomersControllerTests()
    {
        _sut = new CustomersController(_customers, _access).On(ControllerCallers.Agent);
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
        _access.CanAccessCustomersAsync(Arg.Any<CogPrincipal>(), Arg.Any<IEnumerable<int>>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private void DenyCustomer(int id) =>
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), id, Arg.Any<CancellationToken>()).Returns(false);

    private static Result<T> Fail<T>(string code) => Result<T>.Failure("nope", code);
    private static CustomerResponse Customer(int id) => new() { Id = id, LoginName = $"player{id}" };

    public static TheoryData<string> GuardedRoutes =>
    [
        "get", "balance", "update", "credit-limits", "suspend", "activate", "permissions", "update-permissions",
        "wager-limits", "casino-limits", "get-wager-limits", "get-casino-limits", "settle-figure", "reassign", "award-free-play", "free-play",
        "add-comment", "comments",
    ];

    private Task<IActionResult> Call(string route) => route switch
    {
        "get"                => _sut.GetCustomer(10, default),
        "balance"            => _sut.GetBalance(10, default),
        "update"             => _sut.UpdateCustomer(10, new UpdateCustomerRequest(), default),
        "credit-limits"      => _sut.UpdateCreditLimits(10, new UpdateCreditLimitRequest(), default),
        "suspend"            => _sut.SuspendCustomer(10, "boss", default),
        "activate"           => _sut.ActivateCustomer(10, "boss", default),
        "permissions"        => _sut.GetPermissions(10, default),
        "update-permissions" => _sut.UpdatePermissions(10, new UpdateCustomerPermissionsRequest(), default),
        "wager-limits"       => _sut.UpdateWagerLimits(10, new UpdateCustomerWagerLimitsRequest(), default),
        "casino-limits"      => _sut.UpdateCasinoLimits(10, new UpdateCustomerCasinoLimitsRequest(), default),
        "get-wager-limits"   => _sut.GetWagerLimits(10, default),
        "get-casino-limits"  => _sut.GetCasinoLimits(10, default),
        "settle-figure"      => _sut.SetSettleFigure(10, new UpdateCustomerSettleFigureRequest(), default),
        "reassign"           => _sut.ReassignAgent(10, new ReassignCustomerAgentRequest { NewAgentId = 2 }, default),
        "award-free-play"    => _sut.AwardFreePlay(10, new AwardFreePlayRequest(), default),
        "free-play"          => _sut.GetFreePlayHistory(10, default),
        "add-comment"        => _sut.AddComment(10, new AddCustomerCommentRequest(), default),
        "comments"           => _sut.GetComments(10),
        _                    => throw new ArgumentOutOfRangeException(nameof(route)),
    };

    [Theory]
    [MemberData(nameof(GuardedRoutes))]
    public async Task EveryCustomerRoute_OutsideTheCallersReach_IsForbiddenWithoutTouchingTheService(string route)
    {
        DenyCustomer(10);

        (await Call(route)).StatusOf().Should().Be(403);
        _customers.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(GuardedRoutes))]
    public async Task EveryCustomerRoute_ForAMissingCustomer_IsNotFound(string route)
    {
        _customers.GetCustomerByIdAsync(10, default).Returns(Fail<CustomerResponse>("NOT_FOUND"));
        _customers.GetBalanceAsync(10, default).Returns(Fail<CustomerBalanceResponse>("NOT_FOUND"));
        _customers.UpdateCustomerAsync(10, Arg.Any<UpdateCustomerRequest>(), default).Returns(Fail<CustomerResponse>("NOT_FOUND"));
        _customers.UpdateCreditLimitsAsync(10, Arg.Any<UpdateCreditLimitRequest>(), default).Returns(Fail<CustomerResponse>("NOT_FOUND"));
        _customers.SuspendCustomerAsync(10, "boss", default).Returns(Result.Failure("nope", "NOT_FOUND"));
        _customers.ActivateCustomerAsync(10, "boss", default).Returns(Result.Failure("nope", "NOT_FOUND"));
        _customers.GetPermissionsAsync(10, default).Returns(Fail<CustomerPermissionsResponse>("NOT_FOUND"));
        _customers.UpdatePermissionsAsync(10, Arg.Any<UpdateCustomerPermissionsRequest>(), default)
            .Returns(Fail<CustomerPermissionsResponse>("NOT_FOUND"));
        _customers.UpdateWagerLimitsAsync(10, Arg.Any<UpdateCustomerWagerLimitsRequest>(), default)
            .Returns(Fail<CustomerWagerLimitsResponse>("NOT_FOUND"));
        _customers.UpdateCasinoLimitsAsync(10, Arg.Any<UpdateCustomerCasinoLimitsRequest>(), default)
            .Returns(Fail<CustomerCasinoLimitsResponse>("NOT_FOUND"));
        _customers.GetWagerLimitsAsync(10, default).Returns(Fail<CustomerWagerLimitsResponse>("NOT_FOUND"));
        _customers.GetCasinoLimitsAsync(10, default).Returns(Fail<CustomerCasinoLimitsResponse>("NOT_FOUND"));
        _customers.SetSettleFigureAsync(10, Arg.Any<UpdateCustomerSettleFigureRequest>(), default)
            .Returns(Result.Failure("nope", "NOT_FOUND"));
        _customers.ReassignAgentAsync(10, Arg.Any<ReassignCustomerAgentRequest>(), default).Returns(Fail<CustomerResponse>("NOT_FOUND"));
        _customers.AwardFreePlayAsync(10, Arg.Any<AwardFreePlayRequest>(), default).Returns(Fail<CustomerFreePlayResponse>("NOT_FOUND"));
        _customers.GetFreePlayHistoryAsync(10, default).Returns(Fail<List<CustomerFreePlayResponse>>("NOT_FOUND"));
        _customers.AddCommentAsync(10, Arg.Any<AddCustomerCommentRequest>(), default).Returns(Fail<CustomerCommentResponse>("NOT_FOUND"));
        _customers.GetCommentsAsync(10, Arg.Any<bool>(), default).Returns(Fail<List<CustomerCommentResponse>>("NOT_FOUND"));

        (await Call(route)).StatusOf().Should().Be(404);
    }

    [Theory]
    [MemberData(nameof(GuardedRoutes))]
    public async Task EveryCustomerRoute_OnSuccess_AnswersItsSuccessStatus(string route)
    {
        _customers.GetCustomerByIdAsync(10, default).Returns(Result<CustomerResponse>.Success(Customer(10)));
        _customers.GetBalanceAsync(10, default).Returns(Result<CustomerBalanceResponse>.Success(new(1m, 2m, 3m)));
        _customers.UpdateCustomerAsync(10, Arg.Any<UpdateCustomerRequest>(), default).Returns(Result<CustomerResponse>.Success(Customer(10)));
        _customers.UpdateCreditLimitsAsync(10, Arg.Any<UpdateCreditLimitRequest>(), default)
            .Returns(Result<CustomerResponse>.Success(Customer(10)));
        _customers.SuspendCustomerAsync(10, "boss", default).Returns(Result.Success());
        _customers.ActivateCustomerAsync(10, "boss", default).Returns(Result.Success());
        _customers.GetPermissionsAsync(10, default).Returns(Result<CustomerPermissionsResponse>.Success(new()));
        _customers.UpdatePermissionsAsync(10, Arg.Any<UpdateCustomerPermissionsRequest>(), default)
            .Returns(Result<CustomerPermissionsResponse>.Success(new()));
        _customers.UpdateWagerLimitsAsync(10, Arg.Any<UpdateCustomerWagerLimitsRequest>(), default)
            .Returns(Result<CustomerWagerLimitsResponse>.Success(new()));
        _customers.UpdateCasinoLimitsAsync(10, Arg.Any<UpdateCustomerCasinoLimitsRequest>(), default)
            .Returns(Result<CustomerCasinoLimitsResponse>.Success(new()));
        _customers.GetWagerLimitsAsync(10, default).Returns(Result<CustomerWagerLimitsResponse>.Success(new()));
        _customers.GetCasinoLimitsAsync(10, default).Returns(Result<CustomerCasinoLimitsResponse>.Success(new()));
        _customers.SetSettleFigureAsync(10, Arg.Any<UpdateCustomerSettleFigureRequest>(), default).Returns(Result.Success());
        _customers.ReassignAgentAsync(10, Arg.Any<ReassignCustomerAgentRequest>(), default)
            .Returns(Result<CustomerResponse>.Success(Customer(10)));
        _customers.AwardFreePlayAsync(10, Arg.Any<AwardFreePlayRequest>(), default)
            .Returns(Result<CustomerFreePlayResponse>.Success(new()));
        _customers.GetFreePlayHistoryAsync(10, default).Returns(Result<List<CustomerFreePlayResponse>>.Success([]));
        _customers.AddCommentAsync(10, Arg.Any<AddCustomerCommentRequest>(), default)
            .Returns(Result<CustomerCommentResponse>.Success(new()));
        _customers.GetCommentsAsync(10, Arg.Any<bool>(), default).Returns(Result<List<CustomerCommentResponse>>.Success([]));

        var expected = route switch
        {
            "suspend" or "activate" or "settle-figure" => 204,
            "award-free-play" or "add-comment"         => 201,
            _                                          => 200,
        };
        (await Call(route)).StatusOf().Should().Be(expected);
    }

    [Theory]
    [InlineData("DUPLICATE_LOGIN", 409)]
    [InlineData("AGENT_NOT_FOUND", 404)]
    [InlineData("CREDIT_LIMIT_EXCEEDS_AGENT_MAX", 400)]
    [InlineData("SOMETHING_ELSE", 400)]
    [InlineData(null, 201)]
    public async Task CreateCustomer_MapsTheOutcome(string? errorCode, int status)
    {
        _customers.CreateCustomerAsync(Arg.Any<CreateCustomerRequest>(), default)
            .Returns(errorCode is null ? Result<CustomerResponse>.Success(Customer(11)) : Fail<CustomerResponse>(errorCode));

        (await _sut.CreateCustomer(new CreateCustomerRequest { AgentId = 1 }, default)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task CreateCustomer_UnderAnAgentOutsideTheTree_IsForbidden()
    {
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 3, Arg.Any<CancellationToken>()).Returns(false);

        (await _sut.CreateCustomer(new CreateCustomerRequest { AgentId = 3 }, default)).StatusOf().Should().Be(403);
        _customers.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task GetCustomers_PassesTheCallersScopeToTheSearch()
    {
        var scope = new HashSet<int> { 1, 2 };
        _access.GetAccessibleAgentIdsAsync(Arg.Any<CogPrincipal>(), default).Returns(scope);
        _customers.GetCustomersAsync("smi", 2, 10, default, scope)
            .Returns(Result<PagedResult<CustomerResponse>>.Success(new PagedResult<CustomerResponse>()));

        (await _sut.GetCustomers("smi", 2, 10, default)).StatusOf().Should().Be(200);
        await _customers.Received(1).GetCustomersAsync("smi", 2, 10, default, scope);
    }

    [Fact]
    public async Task GetCustomerByLogin_AnswersNotFoundAlikeForMissingAndForeignCustomers()
    {
        _customers.GetCustomerByLoginAsync("ghost", default).Returns(Fail<CustomerResponse>("NOT_FOUND"));
        _customers.GetCustomerByLoginAsync("theirs", default).Returns(Result<CustomerResponse>.Success(Customer(20)));
        _customers.GetCustomerByLoginAsync("mine", default).Returns(Result<CustomerResponse>.Success(Customer(10)));
        DenyCustomer(20);

        var missing = await _sut.GetCustomerByLogin("ghost", default);
        var foreign = await _sut.GetCustomerByLogin("theirs", default);
        var mine    = await _sut.GetCustomerByLogin("mine", default);

        missing.StatusOf().Should().Be(404);
        foreign.StatusOf().Should().Be(404);
        foreign.ValueOf().Should().BeEquivalentTo(new { ErrorCode = "NOT_FOUND" }, o => o.ExcludingMissingMembers(),
            "a foreign login must look exactly like a missing one");
        mine.StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task GetCustomersByAgent_ChecksTheAgent()
    {
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 3, Arg.Any<CancellationToken>()).Returns(false);
        _customers.GetCustomersByAgentAsync(1, 1, 25, default)
            .Returns(Result<PagedResult<CustomerResponse>>.Success(new PagedResult<CustomerResponse>()));

        (await _sut.GetCustomersByAgent(3)).StatusOf().Should().Be(403);
        (await _sut.GetCustomersByAgent(1)).StatusOf().Should().Be(200);
    }

    [Theory]
    [InlineData("CREDIT_LIMIT_EXCEEDS_AGENT_MAX", 400)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task UpdateCreditLimits_MapsRefusals(string errorCode, int status)
    {
        _customers.UpdateCreditLimitsAsync(10, Arg.Any<UpdateCreditLimitRequest>(), default).Returns(Fail<CustomerResponse>(errorCode));

        (await Call("credit-limits")).StatusOf().Should().Be(status);
    }

    [Theory]
    [InlineData("AGENT_NOT_FOUND", 404)]
    [InlineData("CREDIT_LIMIT_EXCEEDS_AGENT_MAX", 400)]
    [InlineData("SOMETHING_ELSE", 400)]
    public async Task ReassignAgent_MapsRefusals(string errorCode, int status)
    {
        _customers.ReassignAgentAsync(10, Arg.Any<ReassignCustomerAgentRequest>(), default).Returns(Fail<CustomerResponse>(errorCode));

        (await Call("reassign")).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task ReassignAgent_IntoAnAgentOutsideTheTree_IsForbidden()
    {
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 2, Arg.Any<CancellationToken>()).Returns(false);

        (await Call("reassign")).StatusOf().Should().Be(403);
        _customers.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task GetComments_ForStaffAndAgents_ReturnsWhatWasAskedFor()
    {
        _customers.GetCommentsAsync(10, false, default).Returns(Result<List<CustomerCommentResponse>>.Success(
            [new() { Body = "agent note" }]));

        var result = await _sut.GetComments(10, includeCustomerVisible: false);

        result.ValueOf().Should().BeAssignableTo<IEnumerable<CustomerCommentResponse>>().Which.Should().ContainSingle();
    }

    [Fact]
    public async Task GetComments_ForTheCustomer_ShowsOnlyCommentsMarkedVisibleToThem()
    {
        var sut = new CustomersController(_customers, _access).On(ControllerCallers.Customer);
        _customers.GetCommentsAsync(10, true, default).Returns(Result<List<CustomerCommentResponse>>.Success(
        [
            new() { Body = "internal", VisibleToCustomer = false },
            new() { Body = "hello",    VisibleToCustomer = true },
        ]));

        var result = await sut.GetComments(10, includeCustomerVisible: false);

        result.ValueOf().Should().BeAssignableTo<IEnumerable<CustomerCommentResponse>>()
            .Which.Select(c => c.Body).Should().Equal("hello");
    }

    [Theory]
    [InlineData("EMPTY_BATCH", 400)]
    [InlineData("CUSTOMERS_NOT_FOUND", 404)]
    [InlineData("INVALID_TYPE", 400)]
    [InlineData("INVALID_AMOUNT", 400)]
    [InlineData(null, 200)]
    public async Task BatchTransactions_MapsTheOutcome(string? errorCode, int status)
    {
        _customers.BatchTransactionAsync(Arg.Any<BatchTransactionRequest>(), default)
            .Returns(errorCode is null ? Result<int>.Success(2) : Fail<int>(errorCode));

        var result = await _sut.BatchTransactions(new BatchTransactionRequest
        {
            Transactions = [new() { CustomerId = 10, Type = "Credit", Amount = 1m }],
        }, default);

        result.StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task BatchTransactions_WithAForeignCustomer_IsForbidden()
    {
        _access.CanAccessCustomersAsync(Arg.Any<CogPrincipal>(), Arg.Any<IEnumerable<int>>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var result = await _sut.BatchTransactions(new BatchTransactionRequest
        {
            Transactions = [new() { CustomerId = 10, Type = "Credit", Amount = 1m }],
        }, default);

        result.StatusOf().Should().Be(403);
        _customers.ReceivedCalls().Should().BeEmpty();
    }
}

// ─── Transactions ────────────────────────────────────────────────────────────

public class TransactionsControllerTests
{
    private readonly ITransactionService    _transactions = Substitute.For<ITransactionService>();
    private readonly IAccountAccessService  _access       = Substitute.For<IAccountAccessService>();
    private readonly TransactionsController _sut;

    public TransactionsControllerTests()
    {
        _sut = new TransactionsController(_transactions, _access).On(ControllerCallers.Agent);
        _access.CanPostTransaction(Arg.Any<CogPrincipal>(), Arg.Any<TransactionCode>(), Arg.Any<TransactionType>()).Returns(true);
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(true);
        _access.CanAccessCustomersAsync(Arg.Any<CogPrincipal>(), Arg.Any<IEnumerable<int>>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private static Result<TransactionResponse> Txn(int customerId = 10) =>
        Result<TransactionResponse>.Success(new TransactionResponse { Id = 1, CustomerId = customerId });

    private static Result<TransactionResponse> Fail(string code) => Result<TransactionResponse>.Failure("nope", code);

    [Theory]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("CUSTOMER_INACTIVE", 422)]
    [InlineData("INSUFFICIENT_CREDIT", 422)]
    [InlineData("INVALID_REQUEST", 400)]
    [InlineData(null, 201)]
    public async Task CreateTransaction_MapsTheOutcome(string? errorCode, int status)
    {
        _transactions.CreateTransactionAsync(Arg.Any<CreateTransactionRequest>(), default)
            .Returns(errorCode is null ? Txn() : Fail(errorCode));

        (await _sut.CreateTransaction(new CreateTransactionRequest { CustomerId = 10 }, default)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task CreateTransaction_OfAKindTheCallerMayNotPost_IsForbidden()
    {
        _access.CanPostTransaction(Arg.Any<CogPrincipal>(), TransactionCode.Credit, TransactionType.CreditAdjustment).Returns(false);

        var result = await _sut.CreateTransaction(new CreateTransactionRequest
        {
            CustomerId = 10, Code = TransactionCode.Credit, Type = TransactionType.CreditAdjustment,
        }, default);

        result.StatusOf().Should().Be(403);
        _transactions.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateTransaction_ForAForeignCustomer_IsForbidden()
    {
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), 20, Arg.Any<CancellationToken>()).Returns(false);

        (await _sut.CreateTransaction(new CreateTransactionRequest { CustomerId = 20 }, default)).StatusOf().Should().Be(403);
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(201, 400)]
    [InlineData(200, 200)]
    [InlineData(1, 200)]
    public async Task CreateBatch_HoldsBetweenOneAndTwoHundredLines(int lines, int status)
    {
        _transactions.CreateBatchAsync(Arg.Any<BatchCreateTransactionRequest>(), default).Returns(new BatchTransactionResponse());
        var request = new BatchCreateTransactionRequest
        {
            Transactions = Enumerable.Range(1, lines).Select(_ => new CreateTransactionRequest { CustomerId = 10 }).ToList(),
        };

        (await _sut.CreateBatch(request, default)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task CreateBatch_WithOneLineTheCallerMayNotPost_IsForbidden()
    {
        _access.CanPostTransaction(Arg.Any<CogPrincipal>(), TransactionCode.Credit, TransactionType.CreditAdjustment).Returns(false);
        var request = new BatchCreateTransactionRequest
        {
            Transactions =
            [
                new() { CustomerId = 10, Code = TransactionCode.Credit, Type = TransactionType.Cash },
                new() { CustomerId = 10, Code = TransactionCode.Credit, Type = TransactionType.CreditAdjustment },
            ],
        };

        (await _sut.CreateBatch(request, default)).StatusOf().Should().Be(403);
        _transactions.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task CreateBatch_WithAForeignCustomer_IsForbidden()
    {
        _access.CanAccessCustomersAsync(Arg.Any<CogPrincipal>(), Arg.Any<IEnumerable<int>>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var request = new BatchCreateTransactionRequest { Transactions = [new() { CustomerId = 20 }] };

        (await _sut.CreateBatch(request, default)).StatusOf().Should().Be(403);
    }

    [Fact]
    public async Task GetTransaction_AnswersNotFoundAlikeForMissingAndForeignTransactions()
    {
        _transactions.GetTransactionByIdAsync(1, default).Returns(Fail("NOT_FOUND"));
        _transactions.GetTransactionByIdAsync(2, default).Returns(Txn(customerId: 20));
        _transactions.GetTransactionByIdAsync(3, default).Returns(Txn(customerId: 10));
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), 20, Arg.Any<CancellationToken>()).Returns(false);

        (await _sut.GetTransaction(1, default)).StatusOf().Should().Be(404);
        (await _sut.GetTransaction(2, default)).StatusOf().Should().Be(404);
        (await _sut.GetTransaction(3, default)).StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task GetCustomerTransactions_ChecksTheCustomer()
    {
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), 20, Arg.Any<CancellationToken>()).Returns(false);
        _transactions.GetTransactionsAsync(10, TransactionListFilter.All, 1, 25, default)
            .Returns(Result<PagedResult<TransactionResponse>>.Success(new PagedResult<TransactionResponse>()));

        (await _sut.GetCustomerTransactions(20)).StatusOf().Should().Be(403);
        (await _sut.GetCustomerTransactions(10)).StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task GetCustomerTransactions_PassesTheFilterAndRefusesABadPeriod()
    {
        var from = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        var to   = from.AddDays(7);
        _transactions.GetTransactionsAsync(10, new TransactionListFilter(from, to, true), 1, 25, default)
            .Returns(Result<PagedResult<TransactionResponse>>.Success(new PagedResult<TransactionResponse>()));
        _transactions.GetTransactionsAsync(10, new TransactionListFilter(to, from, false), 1, 25, default)
            .Returns(Result<PagedResult<TransactionResponse>>.Failure("'to' must be after 'from'.", "INVALID_REQUEST"));

        (await _sut.GetCustomerTransactions(10, from, to, excludeWagers: true)).StatusOf().Should().Be(200);
        (await _sut.GetCustomerTransactions(10, to, from)).StatusOf().Should().Be(400);
    }

    [Fact]
    public async Task GetAgentTransactions_ChecksTheAgent_ParsesCategories_AndMapsFailures()
    {
        var from = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        var to   = from.AddDays(7);
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 3, Arg.Any<CancellationToken>()).Returns(true);
        _access.CanAccessAgentAsync(Arg.Any<CogPrincipal>(), 404, Arg.Any<CancellationToken>()).Returns(true);
        _transactions.GetAgentTransactionsAsync(3, Arg.Is<AgentTransactionFilter>(f =>
                f.From == from && f.To == to && f.CustomerId == 11 && f.Categories!.SequenceEqual(new[] { TransactionCategory.Deposit })),
                2, 50, default)
            .Returns(Result<AgentTransactionsResponse>.Success(new AgentTransactionsResponse()));
        _transactions.GetAgentTransactionsAsync(3, Arg.Is<AgentTransactionFilter>(f => f.From == to), 1, 50, default)
            .Returns(Result<AgentTransactionsResponse>.Failure("'to' must be after 'from'.", "INVALID_REQUEST"));
        _transactions.GetAgentTransactionsAsync(404, Arg.Any<AgentTransactionFilter>(), 1, 50, default)
            .Returns(Result<AgentTransactionsResponse>.Failure("Agent 404 not found.", "NOT_FOUND"));

        (await _sut.GetAgentTransactions(3, from, to, 11, "deposit", page: 2)).StatusOf().Should().Be(200);
        (await _sut.GetAgentTransactions(3, to, from)).StatusOf().Should().Be(400);
        (await _sut.GetAgentTransactions(404, from, to)).StatusOf().Should().Be(404);
        (await _sut.GetAgentTransactions(3, from, to, categories: "Bribe")).StatusOf().Should().Be(400);
        (await _sut.GetAgentTransactions(9, from, to)).StatusOf().Should().Be(403);
    }

    [Theory]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("ALREADY_VERIFIED", 409)]
    [InlineData("SOMETHING_ELSE", 400)]
    [InlineData(null, 200)]
    public async Task VerifyTransaction_MapsTheOutcome(string? errorCode, int status)
    {
        _transactions.GetTransactionByIdAsync(1, default).Returns(errorCode == "NOT_FOUND" ? Fail("NOT_FOUND") : Txn());
        _transactions.VerifyTransactionAsync(1, "boss", default).Returns(errorCode is null ? Txn() : Fail(errorCode));

        (await _sut.VerifyTransaction(1, "boss", default)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task VerifyTransaction_OfAForeignCustomer_IsForbidden()
    {
        _transactions.GetTransactionByIdAsync(2, default).Returns(Txn(customerId: 20));
        _access.CanAccessCustomerAsync(Arg.Any<CogPrincipal>(), 20, Arg.Any<CancellationToken>()).Returns(false);

        (await _sut.VerifyTransaction(2, "boss", default)).StatusOf().Should().Be(403);
        await _transactions.DidNotReceiveWithAnyArgs().VerifyTransactionAsync(default, default!, default);
    }
}

// ─── Ledger and directory (service callers) ──────────────────────────────────

public class LedgerControllerTests
{
    private readonly ILedgerService   _ledger = Substitute.For<ILedgerService>();
    private readonly LedgerController _sut;

    public LedgerControllerTests() => _sut = new LedgerController(_ledger).On(ControllerCallers.Service);

    private static Result<LedgerOperationResponse> Outcome(string? code) => code is null
        ? Result<LedgerOperationResponse>.Success(new LedgerOperationResponse())
        : Result<LedgerOperationResponse>.Failure("nope", code);

    [Theory]
    [InlineData(null, 200)]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("INSUFFICIENT_CREDIT", 422)]
    [InlineData("CUSTOMER_INACTIVE", 422)]
    [InlineData("REFERENCE_CONFLICT", 409)]
    [InlineData("INVALID_STATE", 409)]
    [InlineData("INVALID_REQUEST", 400)]
    public async Task EveryLedgerRoute_MapsTheOutcomeTheSameWay(string? code, int status)
    {
        _ledger.CreateHoldAsync(Arg.Any<CreateHoldRequest>(), Arg.Any<string>(), default).Returns(Outcome(code));
        _ledger.SettleHoldAsync("r1", Arg.Any<SettleHoldRequest>(), Arg.Any<string>(), default).Returns(Outcome(code));
        _ledger.ReleaseHoldAsync("r1", Arg.Any<string>(), default).Returns(Outcome(code));
        _ledger.PostDebitAsync(Arg.Any<PostLedgerEntryRequest>(), Arg.Any<string>(), default).Returns(Outcome(code));
        _ledger.PostCreditAsync(Arg.Any<PostLedgerEntryRequest>(), Arg.Any<string>(), default).Returns(Outcome(code));
        _ledger.GetByReferenceAsync("r1", default).Returns(Outcome(code));

        (await _sut.CreateHold(new CreateHoldRequest(), default)).StatusOf().Should().Be(status);
        (await _sut.SettleHold("r1", new SettleHoldRequest(), default)).StatusOf().Should().Be(status);
        (await _sut.ReleaseHold("r1", default)).StatusOf().Should().Be(status);
        (await _sut.PostDebit(new PostLedgerEntryRequest(), default)).StatusOf().Should().Be(status);
        (await _sut.PostCredit(new PostLedgerEntryRequest(), default)).StatusOf().Should().Be(status);
        (await _sut.GetByReference("r1", default)).StatusOf().Should().Be(status);
    }

    [Fact]
    public async Task LedgerWrites_AreAttributedToTheCallingService()
    {
        _ledger.CreateHoldAsync(Arg.Any<CreateHoldRequest>(), Arg.Any<string>(), default).Returns(Outcome(null));

        await _sut.CreateHold(new CreateHoldRequest(), default);

        await _ledger.Received(1).CreateHoldAsync(Arg.Any<CreateHoldRequest>(), "betting-service", default);
    }
}

public class DirectoryControllerTests
{
    private readonly IDirectoryService   _directory = Substitute.For<IDirectoryService>();
    private readonly DirectoryController _sut;

    public DirectoryControllerTests() => _sut = new DirectoryController(_directory).On(ControllerCallers.Service);

    [Fact]
    public async Task KnownEntries_AreReturned()
    {
        var customer = new DirectoryCustomer(10, "player10", 1, "Active", true, null);
        _directory.GetCustomerAsync(10, default).Returns(customer);
        _directory.GetCustomerByLoginAsync("player10", default).Returns(customer);
        _directory.GetAgentSubtreeAsync(1, default).Returns(new DirectoryAgentSubtree(1, [1, 2]));
        _directory.GetAgentAncestryAsync(2, default).Returns(new DirectoryAgentAncestry(2, [2, 1]));

        (await _sut.GetCustomer(10, default)).ValueOf().Should().Be(customer);
        (await _sut.GetCustomerByLogin("player10", default)).ValueOf().Should().Be(customer);
        (await _sut.GetAgentSubtree(1, default)).StatusOf().Should().Be(200);
        (await _sut.GetAgentAncestry(2, default)).StatusOf().Should().Be(200);
    }

    [Fact]
    public async Task UnknownEntries_AnswerTheDirectorysOwnNotFoundProblem()
    {
        var results = new[]
        {
            await _sut.GetCustomer(99, default),
            await _sut.GetCustomerByLogin("ghost", default),
            await _sut.GetAgentSubtree(99, default),
            await _sut.GetAgentAncestry(99, default),
        };

        results.Should().OnlyContain(r => r.StatusOf() == 404);
        results.Select(r => r.ValueOf()).Should().AllBeOfType<ProblemDetails>()
            .Which.Should().OnlyContain(p => p.Type == DirectoryProblemTypes.NotFound);
    }
}
