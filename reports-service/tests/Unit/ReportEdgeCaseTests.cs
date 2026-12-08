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

public class ReportQueryRulesTests
{
    [Theory]
    [InlineData("1753-01-01", "1753-01-01")]
    [InlineData("2026-01-01", "2026-12-31")]
    [InlineData("2026-06-01", "2026-06-01")]
    [InlineData("9999-12-30", "9999-12-30")]
    public void ADateRangeSqlServerCanTake_IsAccepted(string from, string to) =>
        ReportQueryRules.DateRangeError(DateTime.Parse(from), DateTime.Parse(to)).Should().BeNull();

    [Theory]
    [InlineData("0001-01-01", "2026-01-01", "after 1753")]
    [InlineData("2026-01-01", "1752-12-31", "after 1753")]
    [InlineData("2026-01-01", "9999-12-31", "before 9999")]
    [InlineData("9999-12-31", "9999-12-31", "before 9999")]
    [InlineData("2026-02-01", "2026-01-31", "not be after")]
    public void ADateRangeItCannotTake_SaysWhy(string from, string to, string reason) =>
        ReportQueryRules.DateRangeError(DateTime.Parse(from), DateTime.Parse(to)).Should().Contain(reason);

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("abcdefghij", true)]
    [InlineData("abcdefghijk", false)]
    public void Search_IsLimitedToTheProceduresTenCharacters(string? search, bool accepted) =>
        (ReportQueryRules.SearchError(search) is null).Should().Be(accepted);
}

/// <summary>Bad input is refused before access checks or queries run.</summary>
public class ReportsControllerValidationTests
{
    private readonly Mock<IReportsService> _reports = new(MockBehavior.Strict);

    private ReportsController Controller() =>
        new(_reports.Object, new ReportAccessService(_reports.Object, NullLogger<ReportAccessService>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = TestUsers.Admin() } },
        };

    private static string Reason(IActionResult result) =>
        result.Should().BeOfType<BadRequestObjectResult>().Subject.Value.Should().BeOfType<string>().Subject;

    [Fact]
    public async Task Wagers_WithALoginLongerThanTheProceduresParameter_IsRefused() =>
        Reason(await Controller().GetWagerActivity(new string('a', 21), DateTime.Today, DateTime.Today, default))
            .Should().Contain("at most 20");

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Wagers_WithoutBothDates_IsRefused(bool hasFrom, bool hasTo) =>
        Reason(await Controller().GetWagerActivity("agent1", hasFrom ? DateTime.Today : null, hasTo ? DateTime.Today : null, default))
            .Should().Be("from and to are required.");

    [Fact]
    public async Task Wagers_WithFromAfterTo_IsRefused() =>
        Reason(await Controller().GetWagerActivity("agent1", DateTime.Today, DateTime.Today.AddDays(-1), default))
            .Should().Contain("not be after");

    [Fact]
    public async Task Transactions_WithAnOutOfRangeDate_IsRefused() =>
        Reason(await Controller().GetChangedTransactions(1, from: DateTime.MinValue))
            .Should().Contain("after 1753");

    [Fact]
    public async Task Transactions_WithOnlyAnEarlyTo_IsRefused_BecauseTheDefaultFromIsLater() =>
        Reason(await Controller().GetChangedTransactions(1, to: DateTime.UtcNow.AddDays(-30)))
            .Should().Contain("not be after");

    [Fact]
    public async Task Packages_WithFromAfterTo_IsRefused() =>
        Reason(await Controller().GetPackageTracker(from: DateTime.Today, to: DateTime.Today.AddDays(-1)))
            .Should().Contain("not be after");

    [Fact]
    public async Task Searches_LongerThanTenCharacters_AreRefused()
    {
        Reason(await Controller().SearchAgents(1, "abcdefghijk")).Should().Contain("at most 10");
        Reason(await Controller().SearchCustomers(1, "abcdefghijk")).Should().Contain("at most 10");
    }
}

/// <summary>Who may read which report data.</summary>
public class ReportAccessServiceTests
{
    private readonly Mock<IReportsService> _reports = new();
    private ReportAccessService Access() => new(_reports.Object, NullLogger<ReportAccessService>.Instance);

    [Fact]
    public void AnAgent_ReadsItsOwnLoginActivity_CaseInsensitively_ButNoOtherLogin()
    {
        var agent = TestUsers.Agent(7, "Desk7").ToCogPrincipal();

        Access().CanViewLoginActivity(agent, "desk7").Should().BeTrue();
        Access().CanViewLoginActivity(agent, "desk8").Should().BeFalse();
    }

    [Fact]
    public void ACustomerWithTheSameLoginName_IsNotAnAgent_AndReadsNothing()
    {
        var customer = TestUsers.Customer(5).ToCogPrincipal();

        Access().CanViewLoginActivity(customer, customer.LoginName).Should().BeFalse();
    }

    [Fact]
    public async Task AnAgent_ReadsItsOwnAgentWithoutAHierarchyLookup()
    {
        (await Access().CanViewAgentAsync(TestUsers.Agent(7).ToCogPrincipal(), 7, default)).Should().BeTrue();
        _reports.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AnAgent_ReadsACustomerOnlyInItsHierarchy()
    {
        _reports.Setup(r => r.IsCustomerInHierarchyAsync(7, 100, default)).ReturnsAsync(true);
        var agent = TestUsers.Agent(7).ToCogPrincipal();

        (await Access().CanViewCustomerAsync(agent, 100, default)).Should().BeTrue();
        (await Access().CanViewCustomerAsync(agent, 200, default)).Should().BeFalse();
    }

    [Fact]
    public async Task ACustomer_ReadsNoAgentOrCustomer_WithoutALookup()
    {
        var customer = TestUsers.Customer(5).ToCogPrincipal();

        (await Access().CanViewAgentAsync(customer, 1, default)).Should().BeFalse();
        (await Access().CanViewCustomerAsync(customer, 5, default)).Should().BeFalse();
        _reports.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FullAccess_NeedsNoLookup()
    {
        var admin = TestUsers.Admin().ToCogPrincipal();

        (await Access().CanViewCustomerAsync(admin, 1, default)).Should().BeTrue();
        (await Access().CanViewAgentAsync(admin, 1, default)).Should().BeTrue();
        _reports.VerifyNoOtherCalls();
    }
}
