using FluentAssertions;
using LotteryService.Data;
using LotteryService.Models;
using LotteryService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LotteryService.Tests.Unit;

public class LotteryPrizeServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private readonly LotteryDbContext _db;
    private readonly LotteryPrizeService _sut;

    public LotteryPrizeServiceTests()
    {
        _db = new LotteryDbContext(new DbContextOptionsBuilder<LotteryDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _db.Database.EnsureCreated();
        _sut = new LotteryPrizeService(_db, new FixedClock(Now), NullLogger<LotteryPrizeService>.Instance);
    }

    [Fact]
    public async Task SeededGames_PayTheLegacy100x()
    {
        var prizes = await _sut.GetPrizesAsync(default);

        prizes.Should().HaveCount(2).And.AllSatisfy(p => p.Should().BeEquivalentTo(
            new { StraightPrizeMultiplier = 100m, BoxedPrizeMultiplier = 100m, PrizesUpdatedAt = (DateTime?)null }));
    }

    [Fact]
    public async Task Update_StoresTheMultipliers_AndWhoChangedThem()
    {
        var result = await _sut.UpdatePrizesAsync(2, new UpdatePrizesRequest(5000m, 412.5m), "manager1", default);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo(new
        {
            Id = 2, StraightPrizeMultiplier = 5000m, BoxedPrizeMultiplier = 412.5m,
            PrizesUpdatedAt = (DateTime?)Now, PrizesUpdatedBy = "manager1"
        });
        _db.ChangeTracker.Clear();
        (await _db.LotteryGames.SingleAsync(g => g.Id == 2)).StraightPrizeMultiplier.Should().Be(5000m);
        (await _db.LotteryGames.SingleAsync(g => g.Id == 1)).StraightPrizeMultiplier.Should().Be(100m, "other games are untouched");
    }

    [Theory]
    [InlineData(0.99, 100)]
    [InlineData(100, 0)]
    [InlineData(10000.01, 100)]
    [InlineData(100, -5)]
    [InlineData(100.005, 100)]
    public async Task Update_RefusesMultipliersOutOfBounds_OrWithMoreThanTwoDecimals(double straight, double boxed)
    {
        var result = await _sut.UpdatePrizesAsync(1, new UpdatePrizesRequest((decimal)straight, (decimal)boxed), "manager1", default);

        result.ErrorCode.Should().Be("INVALID_REQUEST");
        (await _db.LotteryGames.AsNoTracking().SingleAsync(g => g.Id == 1)).PrizesUpdatedAt.Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10000)]
    [InlineData(87.25)]
    public void Validate_AcceptsTheBounds_AndCents(double multiplier) =>
        LotteryPrizeService.Validate((decimal)multiplier, "Straight").Should().BeNull();

    [Fact]
    public async Task Update_UnknownGame_IsNotFound()
    {
        var result = await _sut.UpdatePrizesAsync(99, new UpdatePrizesRequest(100m, 100m), "manager1", default);

        result.ErrorCode.Should().Be("NOT_FOUND");
    }

    public void Dispose() => _db.Dispose();

    private sealed class FixedClock(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }
}
