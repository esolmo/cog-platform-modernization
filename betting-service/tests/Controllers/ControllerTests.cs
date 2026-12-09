using System.Security.Claims;
using BettingService.Controllers;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Models.Responses;
using BettingService.Services;
using Cog.Domain.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace BettingService.Tests.Controllers;

/// <summary>Puts a caller on a controller, with the services MVC's Problem() needs.</summary>
internal static class ControllerHarness
{
    private static readonly IServiceProvider MvcServices =
        new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider();

    public static T As<T>(this T controller, params string[] roles) where T : ControllerBase
    {
        var identity = new ClaimsIdentity(
            roles.Select(r => new Claim(ClaimTypes.Role, r)).Append(new Claim("login_name", "tester")), "Bearer");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity), RequestServices = MvcServices },
        };
        return controller;
    }

    /// <summary>The status and the ProblemDetails detail (the error code) of a failure.</summary>
    public static (int? Status, string? Code) Problem(this IActionResult result) =>
        result is ObjectResult { Value: ProblemDetails problem } objectResult
            ? (objectResult.StatusCode, problem.Detail)
            : (null, null);
}

public class ErrorCodeResultsTests
{
    [Theory]
    [InlineData("NOT_FOUND", 404)]
    [InlineData("FORBIDDEN", 403)]
    [InlineData("INSUFFICIENT_CREDIT", 422)]
    [InlineData("CUSTOMER_INACTIVE", 422)]
    [InlineData("LIMIT_EXCEEDED", 422)]
    [InlineData("BELOW_MINIMUM", 422)]
    [InlineData("TEASER_NOT_OFFERED", 422)]
    [InlineData("TEASER_LEG_COUNT", 422)]
    [InlineData("TEASER_LEG_NOT_ALLOWED", 422)]
    [InlineData("GAME_STARTED", 422)]
    [InlineData("GAME_OFFLINE", 422)]
    [InlineData("MARKET_NOT_OFFERED", 422)]
    [InlineData("LEDGER_REJECTED", 422)]
    [InlineData("AGENT_NOT_FOUND", 422)]
    [InlineData("SAME_GAME", 422)]
    [InlineData("HAS_WAGERS", 422)]
    [InlineData("MISSING_SCORES", 422)]
    [InlineData("IDEMPOTENCY_KEY_REUSED", 409)]
    [InlineData("INVALID_STATE", 409)]
    [InlineData("DUPLICATE_NAME", 409)]
    [InlineData("DUPLICATE_CODE", 409)]
    [InlineData("CONFLICT", 409)]
    [InlineData("ALREADY_GRADED", 409)]
    [InlineData("ACCOUNTS_UNAVAILABLE", 503)]
    [InlineData("VALIDATION_ERROR", 400)]
    [InlineData("not_found", 400)]
    [InlineData("", 400)]
    [InlineData(null, 400)]
    public void Each_error_code_has_one_status(string? code, int status) =>
        ErrorCodeResults.StatusFor(code).Should().Be(status);

    [Fact]
    public void The_answer_is_a_problem_with_the_message_as_title_and_the_code_as_detail()
    {
        var result = new GamesController(Substitute.For<IGameService>(), Substitute.For<IWagerService>()).As()
            .ErrorResult("Game not found.", "NOT_FOUND");

        var problem = result.Should().BeOfType<ObjectResult>().Which;
        problem.StatusCode.Should().Be(404);
        problem.Value.Should().BeOfType<ProblemDetails>().Which.Should().Match<ProblemDetails>(p =>
            p.Title == "Game not found." && p.Detail == "NOT_FOUND" && p.Status == 404);
    }
}

public class GamesControllerTests
{
    private readonly IGameService _games = Substitute.For<IGameService>();
    private readonly IWagerService _wagers = Substitute.For<IWagerService>();
    private GamesController Controller() => new GamesController(_games, _wagers).As("Admin");

    private static readonly GameResponse Game = new() { Id = 7 };

    [Fact]
    public async Task Listing_passes_every_filter_through_including_the_status()
    {
        var from = new DateTime(2026, 12, 1);
        var page = new PagedResult<GameResponse> { Items = [Game], TotalCount = 1, Page = 2, PageSize = 10 };
        _games.GetGamesAsync(3, from, null, GameStatus.Postponed, 2, 10, default).Returns(page);

        (await Controller().GetGames(3, from, null, GameStatus.Postponed, 2, 10))
            .Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(page);
    }

    [Fact]
    public async Task Sports_are_the_active_ones_unless_inactive_are_asked_for()
    {
        _games.GetActiveSportTypesAsync(default).Returns([new SportTypeResponse { Id = 1 }]);
        _games.GetAllSportTypesAsync(default).Returns([new SportTypeResponse { Id = 1 }, new SportTypeResponse { Id = 2 }]);

        ((await Controller().GetSportTypes()) as OkObjectResult)!.Value.As<IEnumerable<SportTypeResponse>>().Should().HaveCount(1);
        ((await Controller().GetSportTypes(includeInactive: true)) as OkObjectResult)!.Value.As<IEnumerable<SportTypeResponse>>().Should().HaveCount(2);
    }

    [Fact]
    public async Task Successful_mutations_answer_with_the_right_shape()
    {
        var create = new CreateGameRequest { HomeTeam = "A", AwayTeam = "B" };
        var update = new UpdateGameRequest { HomeTeam = "A", AwayTeam = "B" };
        var period = new CreateGamePeriodRequest { PeriodDescription = "1st Half", PeriodNumber = 1 };
        _games.GetGameByIdAsync(7, default).Returns(Result<GameResponse>.Success(Game));
        _games.CreateGameAsync(create, default).Returns(Result<GameResponse>.Success(Game));
        _games.UpdateGameAsync(7, update, default).Returns(Result<GameResponse>.Success(Game));
        _games.UpdateGameStatusAsync(7, Arg.Any<UpdateGameStatusRequest>(), default).Returns(Result<GameResponse>.Success(Game));
        _games.DeleteGameAsync(7, default).Returns(Result.Success());
        _games.AddPeriodAsync(7, period, default).Returns(Result<GamePeriodResponse>.Success(new GamePeriodResponse { Id = 70 }));
        _games.RemovePeriodAsync(7, 70, default).Returns(Result.Success());
        _games.CreateSportTypeAsync(Arg.Any<CreateSportTypeRequest>(), default).Returns(Result<SportTypeResponse>.Success(new SportTypeResponse { Id = 4 }));
        _games.UpdateSportTypeAsync(4, Arg.Any<UpdateSportTypeRequest>(), default).Returns(Result<SportTypeResponse>.Success(new SportTypeResponse { Id = 4 }));
        _wagers.GradeGameAsync(7, Arg.Any<GradeGameRequest>(), default).Returns(Result<GradeGameResponse>.Success(new GradeGameResponse()));
        var c = Controller();

        (await c.GetGame(7, default)).Should().BeOfType<OkObjectResult>();
        (await c.CreateGame(create, default)).Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(7);
        (await c.UpdateGame(7, update, default)).Should().BeOfType<OkObjectResult>();
        (await c.UpdateGameStatus(7, new UpdateGameStatusRequest { Status = GameStatus.Final }, default)).Should().BeOfType<OkObjectResult>();
        (await c.DeleteGame(7, default)).Should().BeOfType<NoContentResult>();
        var added = (await c.AddPeriod(7, period, default)).Should().BeOfType<CreatedAtActionResult>().Which;
        (added.ActionName, added.RouteValues!["id"]).Should().Be((nameof(GamesController.GetGame), 7));
        (await c.RemovePeriod(7, 70, default)).Should().BeOfType<NoContentResult>();
        (await c.GradeGame(7, new GradeGameRequest(), default)).Should().BeOfType<OkObjectResult>();
        (await c.CreateSportType(new CreateSportTypeRequest { Name = "Golf", Code = "GO" }, default)).Should().BeOfType<CreatedAtActionResult>();
        (await c.UpdateSportType(4, new UpdateSportTypeRequest { Name = "Golf", Code = "GO" }, default)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Every_mutation_answers_its_failure_as_a_problem()
    {
        _games.GetGameByIdAsync(default, default).ReturnsForAnyArgs(Result<GameResponse>.Failure("Game not found.", "NOT_FOUND"));
        _games.CreateGameAsync(default!, default).ReturnsForAnyArgs(Result<GameResponse>.Failure("Unknown sport.", "VALIDATION_ERROR"));
        _games.UpdateGameAsync(default, default!, default).ReturnsForAnyArgs(Result<GameResponse>.Failure("Game is final.", "INVALID_STATE"));
        _games.UpdateGameStatusAsync(default, default!, default).ReturnsForAnyArgs(Result<GameResponse>.Failure("Bad move.", "INVALID_STATE"));
        _games.DeleteGameAsync(default, default).ReturnsForAnyArgs(Result.Failure("Has wagers.", "HAS_WAGERS"));
        _games.AddPeriodAsync(default, default!, default).ReturnsForAnyArgs(Result<GamePeriodResponse>.Failure("Duplicate period.", "CONFLICT"));
        _games.RemovePeriodAsync(default, default, default).ReturnsForAnyArgs(Result.Failure("Has wagers.", "HAS_WAGERS"));
        _games.CreateSportTypeAsync(default!, default).ReturnsForAnyArgs(Result<SportTypeResponse>.Failure("Code taken.", "DUPLICATE_CODE"));
        _games.UpdateSportTypeAsync(default, default!, default).ReturnsForAnyArgs(Result<SportTypeResponse>.Failure("No sport.", "NOT_FOUND"));
        _wagers.GradeGameAsync(default, default!, default).ReturnsForAnyArgs(Result<GradeGameResponse>.Failure("Scores missing.", "MISSING_SCORES"));
        var c = Controller();

        (await c.GetGame(9, default)).Problem().Should().Be((404, "NOT_FOUND"));
        (await c.CreateGame(new CreateGameRequest { HomeTeam = "A", AwayTeam = "B" }, default)).Problem().Should().Be((400, "VALIDATION_ERROR"));
        (await c.UpdateGame(9, new UpdateGameRequest { HomeTeam = "A", AwayTeam = "B" }, default)).Problem().Should().Be((409, "INVALID_STATE"));
        (await c.UpdateGameStatus(9, new UpdateGameStatusRequest(), default)).Problem().Should().Be((409, "INVALID_STATE"));
        (await c.DeleteGame(9, default)).Problem().Should().Be((422, "HAS_WAGERS"));
        (await c.AddPeriod(9, new CreateGamePeriodRequest { PeriodDescription = "x" }, default)).Problem().Should().Be((409, "CONFLICT"));
        (await c.RemovePeriod(9, 1, default)).Problem().Should().Be((422, "HAS_WAGERS"));
        (await c.GradeGame(9, new GradeGameRequest(), default)).Problem().Should().Be((422, "MISSING_SCORES"));
        (await c.CreateSportType(new CreateSportTypeRequest { Name = "x", Code = "x" }, default)).Problem().Should().Be((409, "DUPLICATE_CODE"));
        (await c.UpdateSportType(9, new UpdateSportTypeRequest { Name = "x", Code = "x" }, default)).Problem().Should().Be((404, "NOT_FOUND"));
    }
}

public class TeasersControllerTests
{
    private readonly ITeaserService _teasers = Substitute.For<ITeaserService>();
    private static readonly TeaserResponse Six = new() { Id = 6 };

    [Theory]
    [InlineData("LinesManager")]
    [InlineData("Admin")]
    public async Task Staff_who_set_up_teasers_see_suspended_ones(string role)
    {
        _teasers.GetTeasersAsync(true, default).Returns([Six]);

        (await new TeasersController(_teasers).As(role).GetTeasers(true, default)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Everyone_else_sees_only_the_offered_teasers()
    {
        _teasers.GetTeasersAsync(false, default).Returns([Six]);
        var controller = new TeasersController(_teasers).As("Agent", "LinesMaker");

        (await controller.GetTeasers(true, default)).Should().BeOfType<ForbidResult>();
        (await controller.GetTeasers(false, default)).Should().BeOfType<OkObjectResult>();
        await _teasers.DidNotReceive().GetTeasersAsync(true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reads_creates_and_changes_a_teaser_or_says_why_not()
    {
        _teasers.GetTeaserAsync(6, default).Returns(Result<TeaserResponse>.Success(Six));
        _teasers.GetTeaserAsync(9, default).Returns(Result<TeaserResponse>.Failure("Teaser not found.", "NOT_FOUND"));
        _teasers.CreateTeaserAsync(Arg.Is<CreateTeaserRequest>(r => r.Name == "6pt"), default).Returns(Result<TeaserResponse>.Success(Six));
        _teasers.CreateTeaserAsync(Arg.Is<CreateTeaserRequest>(r => r.Name == "dup"), default).Returns(Result<TeaserResponse>.Failure("Name taken.", "DUPLICATE_NAME"));
        _teasers.SetBaseOfferingAsync(6, false, default).Returns(Result<TeaserResponse>.Success(Six));
        _teasers.SetBaseOfferingAsync(9, true, default).Returns(Result<TeaserResponse>.Failure("Teaser not found.", "NOT_FOUND"));
        _teasers.SetSuspendedAsync(6, true, default).Returns(Result<TeaserResponse>.Success(Six));
        _teasers.SetSuspendedAsync(9, true, default).Returns(Result<TeaserResponse>.Failure("Teaser not found.", "NOT_FOUND"));
        var c = new TeasersController(_teasers).As("LinesManager");

        (await c.GetTeaser(6, default)).Should().BeOfType<OkObjectResult>();
        (await c.GetTeaser(9, default)).Problem().Should().Be((404, "NOT_FOUND"));
        (await c.CreateTeaser(new CreateTeaserRequest { Name = "6pt" }, default)).Should().BeOfType<CreatedAtActionResult>().Which.RouteValues!["id"].Should().Be(6);
        (await c.CreateTeaser(new CreateTeaserRequest { Name = "dup" }, default)).Problem().Should().Be((409, "DUPLICATE_NAME"));
        (await c.SetBaseOffering(6, new SetTeaserBaseOfferingRequest { BaseOffering = false }, default)).Should().BeOfType<OkObjectResult>();
        (await c.SetBaseOffering(9, new SetTeaserBaseOfferingRequest { BaseOffering = true }, default)).Problem().Should().Be((404, "NOT_FOUND"));
        (await c.SetSuspended(6, new SetTeaserSuspendedRequest { Suspended = true }, default)).Should().BeOfType<OkObjectResult>();
        (await c.SetSuspended(9, new SetTeaserSuspendedRequest { Suspended = true }, default)).Problem().Should().Be((404, "NOT_FOUND"));
    }

    [Fact]
    public async Task Customer_teasers_report_an_unknown_customer_or_an_accounts_outage()
    {
        _teasers.GetCustomerTeasersAsync(5, default).Returns(Result<CustomerTeasersResponse>.Failure("Accounts is down.", "ACCOUNTS_UNAVAILABLE"));
        _teasers.ClearCustomerTeasersAsync(5, default).Returns(Result<CustomerTeasersResponse>.Failure("Customer not found.", "NOT_FOUND"));
        _teasers.GetCustomerTeasersAsync(6, default).Returns(Result<CustomerTeasersResponse>.Success(new CustomerTeasersResponse()));
        _teasers.ClearCustomerTeasersAsync(6, default).Returns(Result<CustomerTeasersResponse>.Success(new CustomerTeasersResponse()));
        var c = new CustomerTeasersController(_teasers).As("Agent");

        (await c.Get(5, default)).Problem().Should().Be((503, "ACCOUNTS_UNAVAILABLE"));
        (await c.Clear(5, default)).Problem().Should().Be((404, "NOT_FOUND"));
        (await c.Get(6, default)).Should().BeOfType<OkObjectResult>();
        (await c.Clear(6, default)).Should().BeOfType<OkObjectResult>();
    }
}

public class WagersAndLinesControllerTests
{
    private readonly IWagerService _wagers = Substitute.For<IWagerService>();
    private readonly ILineService _lines = Substitute.For<ILineService>();
    private readonly ICustomerLookupService _lookup = Substitute.For<ICustomerLookupService>();

    [Fact]
    public async Task Customer_list_passes_its_status_and_period_and_reports_a_bad_period()
    {
        var page = new PagedResult<WagerResponse> { Items = [], Page = 1, PageSize = 100 };
        var from = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);
        var to = from.AddDays(7);
        _wagers.GetWagersByCustomerAsync(4, new WagerListFilter(WagerListStatus.Settled, from, to), 1, 100, default)
            .Returns(Result<PagedResult<WagerResponse>>.Success(page));
        _wagers.GetWagersByCustomerAsync(4, new WagerListFilter(WagerListStatus.Open, to, from), 1, 25, default)
            .Returns(Result<PagedResult<WagerResponse>>.Failure("'to' must be after 'from'.", "VALIDATION"));
        _wagers.GetWagersByCustomerAsync(4, WagerListFilter.All, 1, 25, default)
            .Returns(Result<PagedResult<WagerResponse>>.Success(page));
        var c = new WagersController(_wagers).As("Customer");

        (await c.GetWagers(4, WagerListStatus.Settled, from, to, 1, 100)).Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(page);
        (await c.GetWagers(4, WagerListStatus.Open, to, from)).Problem().Should().Be((400, "VALIDATION"));
        (await c.GetWagers(4)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Graded_and_pending_lists_pass_their_filters_and_report_failures()
    {
        var page = new PagedResult<WagerResponse> { Items = [], Page = 1, PageSize = 50 };
        _wagers.GetGradedWagersAsync(3, 7, 1, 50, default).Returns(Result<PagedResult<WagerResponse>>.Success(page));
        _wagers.GetGradedWagersAsync(99, null, 1, 50, default).Returns(Result<PagedResult<WagerResponse>>.Failure("Not your agent.", "FORBIDDEN"));
        _wagers.GetPendingWagersByAgentAsync(3, 2, 20, default).Returns(Result<PagedResult<WagerResponse>>.Success(page));
        var c = new WagersController(_wagers).As("Agent");

        (await c.GetGradedWagers(3, 7)).Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(page);
        (await c.GetGradedWagers(99)).Problem().Should().Be((403, "FORBIDDEN"));
        (await c.GetPendingWagers(3, 2, 20)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task Weekly_figures_pass_the_period_and_report_failures()
    {
        var reports = Substitute.For<IAgentReportService>();
        var from = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.FromHours(-5));
        var figures = new WeeklyFiguresResponse(from, from.AddDays(7), "America/New_York", [], [], [], 0m, 0m);
        reports.GetWeeklyFiguresAsync(2, from, from.AddDays(7), "America/New_York", default).Returns(Result<WeeklyFiguresResponse>.Success(figures));
        reports.GetWeeklyFiguresAsync(9, from, from.AddDays(7), "UTC", default).Returns(Result<WeeklyFiguresResponse>.Failure("Not yours.", "FORBIDDEN"));
        reports.GetWeeklyFiguresAsync(null, from, from, "UTC", default).Returns(Result<WeeklyFiguresResponse>.Failure("'to' must be after 'from'.", "VALIDATION"));
        var c = new AgentReportsController(reports).As("Agent");

        (await c.GetWeeklyFigures(from, from.AddDays(7), 2, "America/New_York")).Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(figures);
        (await c.GetWeeklyFigures(from, from.AddDays(7), 9)).Problem().Should().Be((403, "FORBIDDEN"));
        (await c.GetWeeklyFigures(from, from)).Problem().Should().Be((400, "VALIDATION"));
    }

    [Fact]
    public async Task Position_passes_the_filters_and_reports_failures()
    {
        var reports = Substitute.For<IAgentReportService>();
        var position = new PositionResponse([], 0, 0m);
        reports.GetPositionAsync(2, 5, default).Returns(Result<PositionResponse>.Success(position));
        reports.GetPositionAsync(9, null, default).Returns(Result<PositionResponse>.Failure("Not yours.", "FORBIDDEN"));
        reports.GetPositionAsync(404, null, default).Returns(Result<PositionResponse>.Failure("Agent 404 not found.", "NOT_FOUND"));
        var c = new AgentReportsController(reports).As("Agent");

        (await c.GetPosition(2, 5)).Should().BeOfType<OkObjectResult>().Which.Value.Should().BeSameAs(position);
        (await c.GetPosition(9)).Problem().Should().Be((403, "FORBIDDEN"));
        (await c.GetPosition(404)).Problem().Should().Be((404, "NOT_FOUND"));
    }

    [Fact]
    public async Task A_quote_or_settlement_retry_that_fails_says_why()
    {
        _wagers.QuoteWagerAsync(default!, default).ReturnsForAnyArgs(Result<WagerQuoteResponse>.Failure("Line moved off the board.", "MARKET_NOT_OFFERED"));
        _wagers.RetrySettlementAsync(4, default).Returns(Result.Failure("Accounts is down.", "ACCOUNTS_UNAVAILABLE"));
        _wagers.RetrySettlementAsync(5, default).Returns(Result.Success());
        var c = new WagersController(_wagers).As("Admin");

        (await c.QuoteWager(new CreateWagerRequest(), default)).Problem().Should().Be((422, "MARKET_NOT_OFFERED"));
        (await c.RetrySettlement(4, default)).Problem().Should().Be((503, "ACCOUNTS_UNAVAILABLE"));
        (await c.RetrySettlement(5, default)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Line_changes_on_a_missing_period_are_404()
    {
        _lines.SetTotalAsync(9, Arg.Any<SetTotalRequest>(), default).Returns(Result<LineSetResponse>.Failure("Period not found.", "NOT_FOUND"));
        _lines.RemoveShadeAsync(9, 3, default).Returns(Result.Failure("Period not found.", "NOT_FOUND"));
        var c = new LinesController(_lines).As("LinesManager");

        (await c.SetTotal(9, new SetTotalRequest { Total = 45 }, default)).Problem().Should().Be((404, "NOT_FOUND"));
        (await c.RemoveShade(9, 3, default)).Problem().Should().Be((404, "NOT_FOUND"));
    }

    [Fact]
    public async Task A_customer_is_read_by_id_or_the_lookup_failure_is_passed_on()
    {
        _lookup.GetByIdAsync(5, default).Returns(Result<CustomerSummaryResponse>.Success(new CustomerSummaryResponse(5, "p5", 1, "Active", true)));
        _lookup.GetByIdAsync(6, default).Returns(Result<CustomerSummaryResponse>.Failure("Accounts is down.", "ACCOUNTS_UNAVAILABLE"));
        var c = new CustomersController(_lookup).As("TicketWriter");

        (await c.GetById(5, default)).Should().BeOfType<OkObjectResult>().Which.Value.As<CustomerSummaryResponse>().LoginName.Should().Be("p5");
        (await c.GetById(6, default)).Problem().Should().Be((503, "ACCOUNTS_UNAVAILABLE"));
    }
}
