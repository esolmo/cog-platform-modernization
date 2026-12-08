using System.Net;
using System.Security.Claims;
using CasinoService.Controllers;
using CasinoService.Models.Requests;
using CasinoService.Models.Responses;
using CasinoService.Services;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace CasinoService.Tests.Unit;

/// <summary>Who may call the casino, and which HTTP status each service outcome becomes.</summary>
public class CasinoControllerTests
{
    private readonly Mock<ICasinoService> _service = new(MockBehavior.Strict);

    private static readonly IServiceProvider MvcServices =
        new ServiceCollection().AddLogging().AddMvcCore().Services.BuildServiceProvider();

    private CasinoController Controller(string userType = "Customer", string? domainId = "1001", IPAddress? remoteIp = null)
    {
        var claims = new List<Claim> { new(CogClaimTypes.Subject, "7"), new(CogClaimTypes.UserType, userType) };
        if (domainId is not null) claims.Add(new Claim(CogClaimTypes.DomainId, domainId));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")),
            RequestServices = MvcServices,
        };
        http.Connection.RemoteIpAddress = remoteIp;
        return new CasinoController(_service.Object) { ControllerContext = new ControllerContext { HttpContext = http } };
    }

    private static int? StatusOf(IActionResult result) => result switch
    {
        ObjectResult o     => o.StatusCode,
        StatusCodeResult s => s.StatusCode,
        _                  => null,
    };

    public static TheoryData<string, string?> NotCustomers => new()
    {
        { "Agent", "1001" },
        { "Employee", "1001" },
        { "Customer", null },
        { "Customer", "not-a-number" },
    };

    [Theory]
    [MemberData(nameof(NotCustomers))]
    public async Task OnlyACustomerLogin_ReachesTheService(string userType, string? domainId)
    {
        var controller = Controller(userType, domainId);

        var results = new[]
        {
            await controller.Register(new RegisterPlayerRequest("nick", ""), default),
            await controller.GetSession(default),
            await controller.GetBalance(default),
            await controller.Deposit(new TransferFundsRequest(5m), default),
            await controller.Withdraw(new TransferFundsRequest(5m), default),
        };

        results.Should().AllSatisfy(r =>
        {
            StatusOf(r).Should().Be(StatusCodes.Status403Forbidden);
            ((ObjectResult)r).Value.Should().BeOfType<ProblemDetails>()
                .Which.Title.Should().Be("Only customer logins can use the casino.");
        });
        _service.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Register_UsesTheCallersAddress_NotTheOneInTheBody()
    {
        _service.Setup(s => s.RegisterPlayerAsync("1001", new RegisterPlayerRequest("nick", "10.1.2.3"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoPlayerResponse>.Success(new CasinoPlayerResponse("1001", "nick", "ext", DateTime.UtcNow)));

        var result = await Controller(remoteIp: IPAddress.Parse("10.1.2.3")).Register(new RegisterPlayerRequest("nick", "6.6.6.6"), default);

        StatusOf(result).Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task WithoutAKnownAddress_TheVendorIsSentAPlaceholder()
    {
        _service.Setup(s => s.RegisterPlayerAsync("1001", new RegisterPlayerRequest("nick", "0.0.0.0"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoPlayerResponse>.Failure("Player already registered", "ALREADY_REGISTERED"));
        _service.Setup(s => s.GetSessionAsync("1001", "0.0.0.0", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoSessionResponse>.Success(new CasinoSessionResponse("1001", "nick", "url", 1m, 0m, 0m)));

        var register = await Controller().Register(new RegisterPlayerRequest("nick", ""), default);
        var session = await Controller().GetSession(default);

        StatusOf(register).Should().Be(StatusCodes.Status400BadRequest);
        ((ObjectResult)register).Value.Should().BeEquivalentTo(new { error = "Player already registered", code = "ALREADY_REGISTERED" });
        StatusOf(session).Should().Be(StatusCodes.Status200OK);
    }

    [Theory]
    [InlineData("NOT_REGISTERED", StatusCodes.Status404NotFound)]
    [InlineData("NO_RESPONSE", StatusCodes.Status400BadRequest)]
    public async Task Session_Failures(string code, int expectedStatus)
    {
        _service.Setup(s => s.GetSessionAsync("1001", "10.0.0.9", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoSessionResponse>.Failure("failed", code));

        var result = await Controller(remoteIp: IPAddress.Parse("10.0.0.9")).GetSession(default);

        StatusOf(result).Should().Be(expectedStatus);
        ((ObjectResult)result).Value.Should().BeEquivalentTo(new { error = "failed", code });
    }

    [Theory]
    [InlineData("NOT_REGISTERED", StatusCodes.Status404NotFound)]
    [InlineData("INSUFFICIENT_FUNDS", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("LEDGER_REJECTED", StatusCodes.Status422UnprocessableEntity)]
    [InlineData("ACCOUNTS_UNAVAILABLE", StatusCodes.Status503ServiceUnavailable)]
    [InlineData("SETTLEMENT_PENDING", StatusCodes.Status202Accepted)]
    [InlineData("TRANSFER_PENDING", StatusCodes.Status202Accepted)]
    [InlineData("310", StatusCodes.Status400BadRequest)]
    [InlineData("NO_RESPONSE", StatusCodes.Status400BadRequest)]
    public async Task TransferAndBalanceFailures_MapToTheirStatus(string code, int expectedStatus)
    {
        var failure = Result<TransferResponse>.Failure("failed", code);
        _service.Setup(s => s.DepositAsync("1001", new TransferFundsRequest(5m), It.IsAny<CancellationToken>())).ReturnsAsync(failure);
        _service.Setup(s => s.WithdrawAsync("1001", new TransferFundsRequest(5m), It.IsAny<CancellationToken>())).ReturnsAsync(failure);
        _service.Setup(s => s.GetBalanceAsync("1001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoBalanceResponse>.Failure("failed", code));
        var controller = Controller();

        var results = new[]
        {
            await controller.Deposit(new TransferFundsRequest(5m), default),
            await controller.Withdraw(new TransferFundsRequest(5m), default),
            await controller.GetBalance(default),
        };

        results.Should().AllSatisfy(r =>
        {
            StatusOf(r).Should().Be(expectedStatus);
            ((ObjectResult)r).Value.Should().BeEquivalentTo(new { error = "failed", code });
        });
    }

    [Fact]
    public async Task Successes_Are200WithTheServiceResult()
    {
        var transfer = new TransferResponse(true, 90m, 10m);
        var balance = new CasinoBalanceResponse(90m, 10m, 0m);
        _service.Setup(s => s.DepositAsync("1001", It.IsAny<TransferFundsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<TransferResponse>.Success(transfer));
        _service.Setup(s => s.WithdrawAsync("1001", It.IsAny<TransferFundsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<TransferResponse>.Success(transfer));
        _service.Setup(s => s.GetBalanceAsync("1001", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CasinoBalanceResponse>.Success(balance));
        var controller = Controller();

        ((OkObjectResult)await controller.Deposit(new TransferFundsRequest(10m), default)).Value.Should().Be(transfer);
        ((OkObjectResult)await controller.Withdraw(new TransferFundsRequest(10m), default)).Value.Should().Be(transfer);
        ((OkObjectResult)await controller.GetBalance(default)).Value.Should().Be(balance);
    }
}
