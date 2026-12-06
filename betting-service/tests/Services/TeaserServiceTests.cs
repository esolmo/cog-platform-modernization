using BettingService.Data;
using BettingService.Entities;
using BettingService.Models.Requests;
using BettingService.Services;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BettingService.Tests.Services;

/// <summary>
/// Directory: master agent 1 → agent 2; unrelated agent 9. Customer 1 under agent 2, customer 3 under agent 9.
/// </summary>
public partial class TeaserServiceTests : IDisposable
{
    private readonly BettingDbContext _db;
    private readonly TeaserService _sut;
    private readonly TestPrincipalAccessor _principal = new();
    private readonly FakeAccountsDirectory _directory = new();

    public TeaserServiceTests()
    {
        _db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var mapper = new AutoMapper.MapperConfiguration(
            c => c.AddProfile<BettingService.Mapping.BettingMappingProfile>(), NullLoggerFactory.Instance).CreateMapper();
        _principal.SetAdmin();
        _directory.AddAgent(1).AddAgent(2, parentAgentId: 1).AddAgent(9)
            .AddCustomer(1, "cust1", agentId: 2)
            .AddCustomer(3, "cust3", agentId: 9);
        _sut = new TeaserService(_db, mapper, _principal,
            new BettingAccessService(_directory, NullLogger<BettingAccessService>.Instance), _directory,
            NullLogger<TeaserService>.Instance);

        _db.SportTypes.Add(new SportType { Id = 1, Name = "Football", Code = "FB" });
        _db.SaveChanges();
    }

    [Fact]
    public async Task CreateTeaser_StoresItsRulesAndPayCard()
    {
        var created = await _sut.CreateTeaserAsync(CreateTeaserRequestValidatorTests.SixPointFootball(), CancellationToken.None);

        created.IsSuccess.Should().BeTrue(created.Error);
        var teaser = (await _sut.GetTeaserAsync(created.Value!.Id, CancellationToken.None)).Value!;
        teaser.Name.Should().Be("6pt Football");
        teaser.SportRules.Should().HaveCount(2);
        teaser.PayCard.Select(p => (p.LegsPicked, p.LegsWon, p.Price))
            .Should().BeEquivalentTo([(2, 2, -110m), (3, 3, 160m), (3, 2, -110m)]);
    }

    [Fact]
    public async Task CreateTeaser_ForAnUnknownSport_IsRefused()
    {
        var request = CreateTeaserRequestValidatorTests.SixPointFootball();
        request.SportRules[0].SportTypeId = 42;

        (await _sut.CreateTeaserAsync(request, CancellationToken.None)).ErrorCode.Should().Be("INVALID_SPORT");
        (await _db.TeaserSpecs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateTeaser_WithATakenName_IsRefused()
    {
        await _sut.CreateTeaserAsync(CreateTeaserRequestValidatorTests.SixPointFootball(), CancellationToken.None);
        var again = CreateTeaserRequestValidatorTests.SixPointFootball();
        again.Name = " 6pt Football ";

        (await _sut.CreateTeaserAsync(again, CancellationToken.None)).ErrorCode.Should().Be("DUPLICATE_NAME");
    }

    [Fact]
    public async Task SuspendedTeasers_AreListedOnlyWhenAskedFor_AndCanBeOfferedAgain()
    {
        var id = (await _sut.CreateTeaserAsync(CreateTeaserRequestValidatorTests.SixPointFootball(), CancellationToken.None)).Value!.Id;

        (await _sut.SetSuspendedAsync(id, true, CancellationToken.None)).Value!.IsSuspended.Should().BeTrue();
        (await _sut.GetTeasersAsync(includeSuspended: false, CancellationToken.None)).Should().BeEmpty();
        (await _sut.GetTeasersAsync(includeSuspended: true, CancellationToken.None)).Should().ContainSingle();

        await _sut.SetSuspendedAsync(id, false, CancellationToken.None);
        (await _sut.GetTeasersAsync(includeSuspended: false, CancellationToken.None)).Should().ContainSingle();
    }

    [Fact]
    public async Task UnknownTeaser_IsNotFound()
    {
        (await _sut.GetTeaserAsync(7, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
        (await _sut.SetSuspendedAsync(7, true, CancellationToken.None)).ErrorCode.Should().Be("NOT_FOUND");
    }

    public void Dispose() => _db.Dispose();
}
