using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace BettingService.Tests.Services;

/// <summary>Directory: master agent 1 → agent 2 → sub-agent 3; unrelated agent 9.</summary>
public class ShadeAccessServiceTests
{
    private readonly FakeAccountsDirectory _directory = new();
    private readonly TestPrincipalAccessor _principal = new();
    private readonly ShadeAccessService _sut;

    public ShadeAccessServiceTests()
    {
        _directory.AddAgent(1).AddAgent(2, parentAgentId: 1).AddAgent(3, parentAgentId: 2).AddAgent(9);
        _sut = new ShadeAccessService(_principal,
            new BettingAccessService(_directory, NullLogger<BettingAccessService>.Instance),
            NullLogger<ShadeAccessService>.Instance);
    }

    [Theory]
    [InlineData(CogRoles.MasterAgent, 1)]
    [InlineData(CogRoles.Agent, 2)]
    public async Task MasterAgentsAndAgents_ShadeThemselvesAndTheAgentsBelow_NotOthers(string role, int ownAgentId)
    {
        _principal.Set("agent", CogUserType.Agent, role, domainId: ownAgentId);

        (await _sut.CanShadeAsync(ownAgentId, CancellationToken.None)).Should().Be(ShadeAccess.Allowed);
        (await _sut.CanShadeAsync(3, CancellationToken.None)).Should().Be(ShadeAccess.Allowed);
        (await _sut.CanShadeAsync(9, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
        (await _sut.CanSeeAgentLinesAsync(9, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
    }

    [Fact]
    public async Task Agent_CannotShadeTheAgentAboveIt()
    {
        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);

        (await _sut.CanShadeAsync(1, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
    }

    [Fact]
    public async Task SubAgent_SeesItsLines_ButShadesNothing()
    {
        _principal.Set("sub3", CogUserType.Agent, CogRoles.SubAgent, domainId: 3);

        (await _sut.CanSeeAgentLinesAsync(3, CancellationToken.None)).Should().Be(ShadeAccess.Allowed);
        (await _sut.CanShadeAsync(3, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
    }

    [Theory]
    [InlineData(CogRoles.LinesManager)]
    [InlineData(CogRoles.Admin)]
    public async Task LinesManagersAndAdmins_ShadeAnyAgent(string role)
    {
        _principal.Set("staff", CogUserType.Employee, role);

        (await _sut.CanShadeAsync(9, CancellationToken.None)).Should().Be(ShadeAccess.Allowed);
    }

    [Theory]
    [InlineData(CogUserType.Employee, CogRoles.TicketWriter)]
    [InlineData(CogUserType.Employee, CogRoles.Supervisor)]
    [InlineData(CogUserType.Customer, CogRoles.CustomerWeb)]
    [InlineData(CogUserType.Employee, CogRoles.MasterAgent)]   // an agent role on a staff login names no agent
    public async Task OtherCallers_ShadeNothing(CogUserType userType, string role)
    {
        _principal.Set("someone", userType, role, domainId: 1);

        (await _sut.CanShadeAsync(1, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
        (await _sut.CanSeeAgentLinesAsync(1, CancellationToken.None)).Should().Be(ShadeAccess.Forbidden);
    }

    [Fact]
    public async Task AccountsServiceDown_IsUnavailable_ForAgents()
    {
        _principal.Set("agent2", CogUserType.Agent, CogRoles.Agent, domainId: 2);
        _directory.Available = false;

        (await _sut.CanShadeAsync(2, CancellationToken.None)).Should().Be(ShadeAccess.Unavailable);
    }
}
