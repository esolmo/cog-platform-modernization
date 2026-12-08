using System.Security.Claims;
using AlertsService.Controllers;
using AlertsService.Hubs;
using AlertsService.Models;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace AlertsService.Tests.Unit;

internal static class Callers
{
    public static ClaimsPrincipal Agent(int agentId) => Principal("Agent", agentId, "Agent");
    public static ClaimsPrincipal Admin() => Principal("Employee", null, "Admin");
    public static ClaimsPrincipal Cashier() => Principal("Employee", null, "Cashier");

    private static ClaimsPrincipal Principal(string userType, int? domainId, string role)
    {
        var claims = new List<Claim> { new("sub", "1"), new("login_name", $"{role.ToLowerInvariant()}1"), new("user_type", userType), new(ClaimTypes.Role, role) };
        if (domainId is not null) claims.Add(new Claim("domain_id", domainId.Value.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }
}

/// <summary>The controller's access checks, VIP email flow and SignalR targeting.</summary>
public class AlertsControllerTests
{
    private readonly Mock<IAlertDataService> _data = new();
    private readonly Mock<IEmailService> _email = new();
    private readonly Mock<IHubContext<AlertHub>> _hub = new();
    private readonly Mock<IClientProxy> _proxy = new();
    private readonly List<IReadOnlyList<string>> _targets = [];

    private AlertsController As(ClaimsPrincipal user)
    {
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Groups(It.IsAny<IReadOnlyList<string>>()))
            .Callback<IReadOnlyList<string>>(_targets.Add)
            .Returns(_proxy.Object);
        _hub.SetupGet(h => h.Clients).Returns(clients.Object);

        return new AlertsController(_data.Object, _hub.Object, _email.Object, NullLogger<AlertsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } },
        };
    }

    private static AlertTicketDto Ticket(int id, bool vip) =>
        new(id, id, 10, $"cust{id}", $"I-{id}", "Straight", 10m, "d", vip, false, false, DateTime.UtcNow, [], []);

    [Fact]
    public async Task AnAgent_IsRefusedEveryOtherAgentsData()
    {
        var controller = As(Callers.Agent(10));

        (await controller.GetAlerts(11)).Result.Should().BeOfType<ForbidResult>();
        (await controller.GetCustomers(11)).Result.Should().BeOfType<ForbidResult>();
        (await controller.GetVipSettings(11)).Result.Should().BeOfType<ForbidResult>();
        (await controller.GetEmail(11)).Result.Should().BeOfType<ForbidResult>();
        (await controller.UpdateVipSettings(new UpdateVipRequest(11, [], null))).Should().BeOfType<ForbidResult>();
        _data.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AStaffLoginThatIsNotAdmin_IsRefused()
    {
        (await As(Callers.Cashier()).GetAlerts(10)).Result.Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task AnAgent_ReadsAndUpdatesItsOwnData()
    {
        _data.Setup(d => d.GetCustomersAsync(10, default)).ReturnsAsync([new CustomerRefDto(1, "amy")]);
        _data.Setup(d => d.GetVipSettingsAsync(10, default)).ReturnsAsync(new VipSettingsDto([], "desk@example.com"));
        _data.Setup(d => d.GetAgentEmailAsync(10, default)).ReturnsAsync("desk@example.com");
        var controller = As(Callers.Agent(10));
        var update = new UpdateVipRequest(10, [new VipCustomerRequest(1, "amy")], "desk@example.com");

        ((OkObjectResult)(await controller.GetCustomers(10)).Result!).Value.Should().BeEquivalentTo(new[] { new CustomerRefDto(1, "amy") });
        ((OkObjectResult)(await controller.GetVipSettings(10)).Result!).Value.Should().BeEquivalentTo(new VipSettingsDto([], "desk@example.com"));
        ((OkObjectResult)(await controller.GetEmail(10)).Result!).Value.Should().BeEquivalentTo(new { email = "desk@example.com" });
        (await controller.UpdateVipSettings(update)).Should().BeOfType<NoContentResult>();
        _data.Verify(d => d.UpdateVipSettingsAsync(update, default), Times.Once);
    }

    [Fact]
    public async Task VipEmails_GoOnlyToTheAgentsOwnAddress_OncePerAlert()
    {
        _data.Setup(d => d.GetAgentEmailAsync(10, default)).ReturnsAsync("desk@example.com");
        _data.Setup(d => d.GetActionAlertsAsync(It.IsAny<AlertFilterRequest>(), default))
            .ReturnsAsync([Ticket(1, vip: true), Ticket(2, vip: false), Ticket(3, vip: true)]);
        _data.Setup(d => d.TryClaimVipEmailAsync(1, default)).ReturnsAsync(true);
        _data.Setup(d => d.TryClaimVipEmailAsync(3, default)).ReturnsAsync(false); // already sent

        var result = await As(Callers.Agent(10)).GetAlerts(10, sendVipEmail: true);

        ((OkObjectResult)result.Result!).Value.As<IReadOnlyList<AlertTicketDto>>().Should().HaveCount(3);
        _data.Verify(d => d.GetActionAlertsAsync(It.Is<AlertFilterRequest>(f => f.EmailAddress == "desk@example.com"), default));
        _email.Verify(e => e.SendVipAlertEmailAsync("desk@example.com", "BetTicker: VIP Customer Notification — cust1",
            It.Is<AlertTicketDto>(t => t.Id == 1), default), Times.Once);
        _email.VerifyNoOtherCalls();
        _data.Verify(d => d.TryClaimVipEmailAsync(2, default), Times.Never);
    }

    [Fact]
    public async Task VipEmails_WithNoAddressConfigured_AreNotClaimedOrSent()
    {
        _data.Setup(d => d.GetAgentEmailAsync(10, default)).ReturnsAsync(string.Empty);
        _data.Setup(d => d.GetActionAlertsAsync(It.IsAny<AlertFilterRequest>(), default)).ReturnsAsync([Ticket(1, vip: true)]);

        await As(Callers.Admin()).GetAlerts(10, sendVipEmail: true);

        _data.Verify(d => d.TryClaimVipEmailAsync(It.IsAny<int>(), default), Times.Never);
        _email.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task WithoutSendVipEmail_TheAddressIsNotEvenLookedUp()
    {
        _data.Setup(d => d.GetActionAlertsAsync(It.IsAny<AlertFilterRequest>(), default)).ReturnsAsync([Ticket(1, vip: true)]);

        await As(Callers.Agent(10)).GetAlerts(10, typesFilter: "1,2", sportsFilter: "NFL_GAME_1H", filterAmount: 25m);

        _data.Verify(d => d.GetAgentEmailAsync(It.IsAny<int>(), default), Times.Never);
        _data.Verify(d => d.GetActionAlertsAsync(It.Is<AlertFilterRequest>(f =>
            f.TypesFilter == "1,2" && f.SportsFilter == "NFL_GAME_1H" && f.FilterAmount == 25m && f.EmailAddress == null), default));
        _email.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CreateAlert_Returns201WithTheTicket()
    {
        var request = new CreateAlertRequest(1, 10, 5, "c", "I-1", 1, 1, 10m, "d", DateTime.UtcNow.AddHours(1));
        _data.Setup(d => d.CreateAlertAsync(request, default)).ReturnsAsync(Ticket(9, vip: false));

        var result = (ObjectResult)(await As(Callers.Admin()).CreateAlert(request)).Result!;

        result.StatusCode.Should().Be(StatusCodes.Status201Created);
        result.Value.As<AlertTicketDto>().Id.Should().Be(9);
    }

    [Fact]
    public async Task Dismiss_AnotherAgentsAlert_LooksMissing_AndIsNotDismissed()
    {
        _data.Setup(d => d.GetAlertAgentIdAsync(5, default)).ReturnsAsync(11);

        (await As(Callers.Agent(10)).DismissAlert(5)).Should().BeOfType<NotFoundResult>();
        _data.Verify(d => d.DismissAlertAsync(It.IsAny<int>(), default), Times.Never);
    }

    [Fact]
    public async Task Dismiss_AnUnknownAlert_IsNotFound()
    {
        (await As(Callers.Admin()).DismissAlert(5)).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Dismiss_AlertRemovedMeanwhile_IsNotFound()
    {
        _data.Setup(d => d.GetAlertAgentIdAsync(5, default)).ReturnsAsync(10);
        _data.Setup(d => d.DismissAlertAsync(5, default)).ReturnsAsync(false);

        (await As(Callers.Agent(10)).DismissAlert(5)).Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task Dismiss_OwnAlert_IsNoContent()
    {
        _data.Setup(d => d.GetAlertAgentIdAsync(5, default)).ReturnsAsync(10);
        _data.Setup(d => d.DismissAlertAsync(5, default)).ReturnsAsync(true);

        (await As(Callers.Agent(10)).DismissAlert(5)).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Broadcast_GoesToTheOwningAgentsGroupAndAdmins()
    {
        var alert = Ticket(3, vip: false);

        (await As(Callers.Admin()).BroadcastAlert(new BroadcastAlertRequest("agent10", alert))).Should().BeOfType<OkResult>();

        _targets.Single().Should().Equal("agent:10", AlertHub.AdminsGroup);
        _proxy.Verify(p => p.SendCoreAsync("alert", It.Is<object?[]>(a => a.Single() == (object)alert), default), Times.Once);
    }

    [Fact]
    public async Task UnAlert_GoesToTheGivenAgentsGroup()
    {
        (await As(Callers.Admin()).UnAlert(42, agentId: 10)).Should().BeOfType<OkResult>();

        _targets.Single().Should().Equal("agent:10", AlertHub.AdminsGroup);
        _proxy.Verify(p => p.SendCoreAsync("unAlert", It.Is<object?[]>(a => (int)a.Single()! == 42), default), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task UnAlert_WithoutTheAgent_IsABadRequest_AndSendsNothing(int agentId)
    {
        (await As(Callers.Admin()).UnAlert(42, agentId)).Should().BeOfType<BadRequestObjectResult>();
        _targets.Should().BeEmpty();
    }
}

/// <summary>Which group a hub connection joins, by login type.</summary>
public class AlertHubTests
{
    private readonly Mock<IGroupManager> _groups = new();
    private readonly Mock<ISingleClientProxy> _caller = new();

    private AlertHub Connect(ClaimsPrincipal user)
    {
        var context = new Mock<HubCallerContext>();
        context.SetupGet(c => c.User).Returns(user);
        context.SetupGet(c => c.ConnectionId).Returns("conn-1");
        var clients = new Mock<IHubCallerClients>();
        clients.SetupGet(c => c.Caller).Returns(_caller.Object);
        return new AlertHub(NullLogger<AlertHub>.Instance) { Context = context.Object, Groups = _groups.Object, Clients = clients.Object };
    }

    [Fact]
    public async Task AnAgent_JoinsItsOwnGroup()
    {
        await Connect(Callers.Agent(10)).OnConnectedAsync();

        _groups.Verify(g => g.AddToGroupAsync("conn-1", "agent:10", default), Times.Once);
        _groups.VerifyNoOtherCalls();
        _caller.Verify(c => c.SendCoreAsync("connected", It.Is<object?[]>(a => (string)a.Single()! == "agent1"), default), Times.Once);
    }

    [Fact]
    public async Task AnAdmin_JoinsTheAdminsGroup()
    {
        await Connect(Callers.Admin()).OnConnectedAsync();

        _groups.Verify(g => g.AddToGroupAsync("conn-1", AlertHub.AdminsGroup, default), Times.Once);
        _groups.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AnyOtherLogin_JoinsNoGroup_ButIsStillGreeted()
    {
        await Connect(Callers.Cashier()).OnConnectedAsync();

        _groups.VerifyNoOtherCalls();
        _caller.Verify(c => c.SendCoreAsync("connected", It.IsAny<object?[]>(), default), Times.Once);
    }

    [Fact]
    public async Task EchoAndDisconnect_DoNothingVisible()
    {
        var hub = Connect(Callers.Agent(10));

        await hub.Echo();
        await hub.OnDisconnectedAsync(new IOException("network dropped"));

        _groups.VerifyNoOtherCalls();
        _caller.VerifyNoOtherCalls();
    }
}
