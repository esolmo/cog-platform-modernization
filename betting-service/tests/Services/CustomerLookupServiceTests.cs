using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BettingService.Tests.Services;

/// <summary>
/// Directory: master agent 1 → agent 2; unrelated agent 9. "cust1"(1) under agent 2, "cust3"(3) under agent 9.
/// </summary>
public class CustomerLookupServiceTests
{
    private readonly FakeAccountsDirectory _directory = new();
    private readonly TestPrincipalAccessor _principal = new();
    private readonly CustomerLookupService _sut;

    public CustomerLookupServiceTests()
    {
        _directory.AddAgent(1).AddAgent(2, parentAgentId: 1).AddAgent(9)
            .AddCustomer(1, "cust1", agentId: 2)
            .AddCustomer(3, "cust3", agentId: 9);
        _sut = new CustomerLookupService(_directory,
            new BettingAccessService(_directory, NullLogger<BettingAccessService>.Instance),
            _principal, NullLogger<CustomerLookupService>.Instance);
    }

    [Fact]
    public async Task TicketWriter_OpensAnyCustomer_ByIdOrLogin()
    {
        _principal.Set("betmaker1", CogUserType.Employee, CogRoles.TicketWriter);

        var byLogin = await _sut.GetByLoginAsync("  CUST3 ", CancellationToken.None);
        var byId = await _sut.GetByIdAsync(1, CancellationToken.None);

        byLogin.Value.Should().BeEquivalentTo(new { Id = 3, LoginName = "cust3", AgentId = 9, CanWager = true });
        byId.Value!.LoginName.Should().Be("cust1");
    }

    [Fact]
    public async Task Agent_OpensOnlyItsOwnCustomers_OthersAnswerAsUnknown()
    {
        _principal.Set("agent1", CogUserType.Agent, CogRoles.MasterAgent, domainId: 1);

        (await _sut.GetByLoginAsync("cust1", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetByLoginAsync("cust3", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetByIdAsync(3, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Customer_OpensOnlyItself()
    {
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);

        (await _sut.GetByIdAsync(1, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetByIdAsync(3, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task WagerViewers_OpenAnyCustomer()
    {
        _principal.Set("supervisor1", CogUserType.Employee, CogRoles.Supervisor);   // Wagers.Read

        (await _sut.GetByIdAsync(3, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await _sut.GetByLoginAsync("cust1", CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task StaffWithoutWagerPermissions_OpenNoCustomer_WithoutAskingAccountsService()
    {
        _principal.Set("linesmgr1", CogUserType.Employee, CogRoles.LinesManager);
        _directory.Available = false;   // a call would answer ACCOUNTS_UNAVAILABLE

        (await _sut.GetByLoginAsync("cust1", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetByIdAsync(1, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Customer_AskingForAnotherId_IsAnsweredWithoutAskingAccountsService()
    {
        _principal.Set("cust1", CogUserType.Customer, CogRoles.CustomerWeb, domainId: 1);
        _directory.Available = false;

        (await _sut.GetByIdAsync(3, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task EmptyOrTooLongLogin_IsInvalid(string login)
    {
        _principal.SetAdmin();

        (await _sut.GetByLoginAsync(login, CancellationToken.None)).ErrorCode.Should().Be("INVALID_REQUEST");
        (await _sut.GetByLoginAsync(new string('x', CustomerLookupService.MaxLoginLength + 1), CancellationToken.None))
            .ErrorCode.Should().Be("INVALID_REQUEST");
    }

    [Fact]
    public async Task UnknownOrNonPositiveCustomer_IsNotFound()
    {
        _principal.SetAdmin();

        (await _sut.GetByIdAsync(0, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.GetByLoginAsync("nobody", CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task AccountsServiceDown_IsUnavailable_NotUnknown()
    {
        _principal.Set("betmaker1", CogUserType.Employee, CogRoles.TicketWriter);
        _directory.Available = false;

        (await _sut.GetByLoginAsync("cust1", CancellationToken.None)).ErrorCode.Should().Be("ACCOUNTS_UNAVAILABLE");
    }
}
