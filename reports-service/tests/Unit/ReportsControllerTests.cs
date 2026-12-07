using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Cog.ServiceDefaults.Security;
using Moq;
using ReportsService.Controllers;
using ReportsService.Models;
using ReportsService.Services;
using Xunit;

namespace ReportsService.Tests.Unit;

public class ReportsControllerTests
{
    private readonly Mock<IReportsService> _serviceMock;
    private readonly ReportsController _controller;

    public ReportsControllerTests()
    {
        _serviceMock = new Mock<IReportsService>();
        _controller = CreateController(TestUsers.ReportsViewer());
    }

    private ReportsController CreateController(ClaimsPrincipal user) =>
        new(_serviceMock.Object, new ReportAccessService(_serviceMock.Object, NullLogger<ReportAccessService>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } }
        };

    [Fact]
    public async Task GetWagerActivity_WithValidLoginId_ReturnsOk()
    {
        var expectedRows = new List<WagerActivityRow>
        {
            new("DOC-001", DateTime.Today, "Straight", 50m, "Pick 3 ticket", 0),
            new("DOC-002", DateTime.Today, "Parlay", 100m, "3-team parlay", 1)
        };

        _serviceMock.Setup(s => s.GetWagerActivityAsync(
                It.Is<WagerActivityRequest>(r => r.LoginId == "agent1"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedRows);

        var result = await _controller.GetWagerActivity("agent1", DateTime.Today.AddDays(-7), DateTime.Today, default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var rows = ok.Value.Should().BeAssignableTo<List<WagerActivityRow>>().Subject;
        rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetWagerActivity_WithEmptyLoginId_ReturnsBadRequest()
    {
        var result = await _controller.GetWagerActivity("", DateTime.Today, DateTime.Today, default);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetChangedTransactions_WithAgentScope_ReturnsOk()
    {
        var expectedRows = new List<ChangedTransactionRow>
        {
            new(1001, "player1", DateTime.Today, "Adjustment", -25m, "Manual credit", "REF-001"),
            new(1002, "player2", DateTime.Today, "Adjustment", 50m, "Deposit correction", "REF-002")
        };

        _serviceMock.Setup(s => s.GetChangedTransactionsAsync(
                It.Is<ChangedTransactionsRequest>(r => r.IdAgent == 5),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedRows);

        var result = await _controller.GetChangedTransactions(5, 0, null, null, false, default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var rows = ok.Value.Should().BeAssignableTo<List<ChangedTransactionRow>>().Subject;
        rows.Should().HaveCount(2);
    }

    [Fact]
    public async Task SearchAgents_ReturnsAgentList()
    {
        var expectedAgents = new List<AgentRow>
        {
            new(1, "agentA", "Agent Alpha", "agentA@cog.local", true),
            new(2, "agentB", "Agent Beta", "agentB@cog.local", true)
        };

        _serviceMock.Setup(s => s.SearchAgentsAsync(
                It.Is<AgentSearchRequest>(r => r.AgentId == 1 && r.Search == "ag"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedAgents);

        var result = await _controller.SearchAgents(1, "ag", default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var agents = ok.Value.Should().BeAssignableTo<List<AgentRow>>().Subject;
        agents.Should().HaveCount(2);
    }

    [Fact]
    public async Task SearchCustomers_ReturnsCustomerList()
    {
        var expectedCustomers = new List<CustomerRow>
        {
            new(101, "cust1", "Customer One", 5, 250m),
            new(102, "cust2", "Customer Two", 5, 0m)
        };

        _serviceMock.Setup(s => s.SearchCustomersAsync(
                It.IsAny<AgentSearchRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedCustomers);

        var result = await _controller.SearchCustomers(5, "cust", default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var customers = ok.Value.Should().BeAssignableTo<List<CustomerRow>>().Subject;
        customers.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPackageTracker_ReturnsPackageRows()
    {
        var expectedPackages = new List<PackageTrackerRow>
        {
            new(5001, DateTime.Today, 200m, "Delivered", "Agent X", "PKG-REF-1", "FedEx")
        };

        _serviceMock.Setup(s => s.GetPackageTrackerAsync(
                It.IsAny<PackageTrackerRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedPackages);

        var result = await _controller.GetPackageTracker(0, null, null, 0, default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var packages = ok.Value.Should().BeAssignableTo<List<PackageTrackerRow>>().Subject;
        packages.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetWagerActivity_WhenServiceReturnsEmpty_ReturnsOkWithEmptyList()
    {
        _serviceMock.Setup(s => s.GetWagerActivityAsync(
                It.IsAny<WagerActivityRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WagerActivityRow>());

        var result = await _controller.GetWagerActivity("nobody", DateTime.Today, DateTime.Today, default);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var rows = ok.Value.Should().BeAssignableTo<List<WagerActivityRow>>().Subject;
        rows.Should().BeEmpty();
    }

    // ── caller scoping (review findings #11, #18) ────────────────────────────────

    [Fact]
    public async Task GetWagerActivity_AgentAskingForAnotherLogin_ReturnsForbid()
    {
        var controller = CreateController(TestUsers.Agent(5, login: "agent5"));

        var result = await controller.GetWagerActivity("agent6", DateTime.Today, DateTime.Today, default);

        result.Should().BeOfType<ForbidResult>();
        _serviceMock.Verify(s => s.GetWagerActivityAsync(It.IsAny<WagerActivityRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetWagerActivity_AgentAskingForOwnLogin_ReturnsOk()
    {
        _serviceMock.Setup(s => s.GetWagerActivityAsync(It.IsAny<WagerActivityRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var controller = CreateController(TestUsers.Agent(5, login: "agent5"));

        var result = await controller.GetWagerActivity("AGENT5", DateTime.Today, DateTime.Today, default);

        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task GetChangedTransactions_AgentOutsideHierarchy_ReturnsForbid()
    {
        _serviceMock.Setup(s => s.IsAgentInHierarchyAsync(5, 6, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var controller = CreateController(TestUsers.Agent(5));

        var result = await controller.GetChangedTransactions(6, 0, null, null, false, default);

        result.Should().BeOfType<ForbidResult>();
        _serviceMock.Verify(s => s.GetChangedTransactionsAsync(It.IsAny<ChangedTransactionsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetChangedTransactions_AgentForSubAgent_ReturnsOk()
    {
        _serviceMock.Setup(s => s.IsAgentInHierarchyAsync(5, 7, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _serviceMock.Setup(s => s.GetChangedTransactionsAsync(It.IsAny<ChangedTransactionsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var controller = CreateController(TestUsers.Agent(5));

        var result = await controller.GetChangedTransactions(7, 0, null, null, false, default);

        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task GetChangedTransactions_AgentForCustomerOfAnotherHierarchy_ReturnsForbid()
    {
        // The agentId is the caller's own, but the customer belongs elsewhere: the customer wins.
        _serviceMock.Setup(s => s.IsCustomerInHierarchyAsync(5, 900, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var controller = CreateController(TestUsers.Agent(5));

        var result = await controller.GetChangedTransactions(5, 900, null, null, false, default);

        result.Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task SearchCustomers_CustomerCaller_ReturnsForbid()
    {
        var controller = CreateController(TestUsers.Customer(5));

        var result = await controller.SearchCustomers(5, "", default);

        result.Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData(CogRoles.Supervisor)]
    [InlineData(CogRoles.SuperAdmin)]
    [InlineData(CogRoles.ReportsViewer)]
    [InlineData(CogRoles.ReadOnly)]
    [InlineData(CogRoles.LinesManager)]
    public async Task ReviewingStaff_ReadEveryReport(string role)
    {
        var controller = CreateController(TestUsers.Staff(role));
        _serviceMock.Setup(s => s.SearchAgentsAsync(It.IsAny<AgentSearchRequest>(), default)).ReturnsAsync([]);
        _serviceMock.Setup(s => s.GetPackageTrackerAsync(It.IsAny<PackageTrackerRequest>(), default)).ReturnsAsync([]);
        _serviceMock.Setup(s => s.GetWagerActivityAsync(It.IsAny<WagerActivityRequest>(), default)).ReturnsAsync([]);

        (await controller.SearchAgents(1, "", default)).Should().BeOfType<OkObjectResult>();
        (await controller.GetPackageTracker(0, null, null, 0, default)).Should().BeOfType<OkObjectResult>();
        (await controller.GetWagerActivity("anyone", DateTime.Today, DateTime.Today, default)).Should().BeOfType<OkObjectResult>();
    }

    [Theory]
    [InlineData(CogRoles.TicketWriter)]
    [InlineData(CogRoles.AgentManager)]
    [InlineData(CogRoles.Cashier)]
    [InlineData(CogRoles.LinesMaker)]
    public async Task StaffWithoutReportsPermission_ReadNoAgentsReports(string role)
    {
        var controller = CreateController(TestUsers.Staff(role));

        (await controller.SearchAgents(1, "", default)).Should().BeOfType<ForbidResult>();
        (await controller.GetPackageTracker(0, null, null, 0, default)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task MasterAgent_ReadsItsOwnHierarchy_NotAnother()
    {
        var controller = CreateController(TestUsers.MasterAgent(5));
        _serviceMock.Setup(s => s.IsAgentInHierarchyAsync(5, 6, default)).ReturnsAsync(true);
        _serviceMock.Setup(s => s.IsAgentInHierarchyAsync(5, 9, default)).ReturnsAsync(false);
        _serviceMock.Setup(s => s.SearchCustomersAsync(It.IsAny<AgentSearchRequest>(), default)).ReturnsAsync([]);

        (await controller.SearchCustomers(5, "", default)).Should().BeOfType<OkObjectResult>();
        (await controller.SearchCustomers(6, "", default)).Should().BeOfType<OkObjectResult>();
        (await controller.SearchCustomers(9, "", default)).Should().BeOfType<ForbidResult>();
        (await controller.GetPackageTracker(0, null, null, 0, default)).Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData(CogRoles.MasterAgent)]
    [InlineData(CogRoles.Agent)]
    public async Task EmployeeHoldingAnAgentRole_IsNoStaff_AndSeesNoOtherAgent(string role)
    {
        // Its role carries Reports.View, but an agent role makes it no staff; with no agent id it sees nothing.
        var controller = CreateController(TestUsers.EmployeeWithRole(role));

        (await controller.SearchAgents(1, "", default)).Should().BeOfType<ForbidResult>();
        (await controller.GetPackageTracker(0, null, null, 0, default)).Should().BeOfType<ForbidResult>();
    }

    [Fact]
    public async Task GetPackageTracker_Agent_ReturnsForbid()
    {
        var controller = CreateController(TestUsers.Agent(5));

        var result = await controller.GetPackageTracker(0, null, null, 0, default);

        result.Should().BeOfType<ForbidResult>();
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("service")]
    public async Task GetPackageTracker_AdminOrService_ReturnsOk(string who)
    {
        _serviceMock.Setup(s => s.GetPackageTrackerAsync(It.IsAny<PackageTrackerRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var controller = CreateController(who == "admin" ? TestUsers.Admin() : TestUsers.Service());

        var result = await controller.GetPackageTracker(0, null, null, 0, default);

        result.Should().BeOfType<OkObjectResult>();
    }
}
