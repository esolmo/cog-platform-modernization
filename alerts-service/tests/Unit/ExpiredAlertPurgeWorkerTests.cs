using AlertsService.Data;
using AlertsService.Services;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AlertsService.Tests.Unit;

/// <summary>The purge's schedule and failure handling (what it deletes is tested on SQL Server).</summary>
public class ExpiredAlertPurgeWorkerTests
{
    /// <summary>A fake clock that says when the worker has created its timer (the worker starts on another thread).</summary>
    private sealed class TimerAwareClock() : FakeTimeProvider(new DateTimeOffset(2030, 6, 1, 12, 0, 0, TimeSpan.Zero))
    {
        public TaskCompletionSource TimerCreated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            TimerCreated.TrySetResult();
            return timer;
        }
    }

    private readonly TimerAwareClock _clock = new();
    private readonly Mock<ILogger<ExpiredAlertPurgeWorker>> _logger = new();

    /// <summary>The in-memory provider cannot run ExecuteDelete, so every purge here fails: that is the point.</summary>
    private static IServiceScopeFactory InMemoryDatabase() =>
        new ServiceCollection()
            .AddDbContext<AlertsDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()))
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

    private ExpiredAlertPurgeWorker Worker(int intervalMinutes, IServiceScopeFactory? scopes = null) =>
        new(scopes ?? InMemoryDatabase(), Options.Create(new AlertPurgeOptions { IntervalMinutes = intervalMinutes }),
            _clock, _logger.Object);

    private void VerifyLogged(LogLevel level, string text, Func<Times> times) =>
        _logger.Verify(l => l.Log(level, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((s, _) => s.ToString()!.Contains(text)),
            It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), times);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task WithNoInterval_ThePurgeIsOff(int interval)
    {
        var worker = Worker(interval);

        await worker.StartAsync(CancellationToken.None);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        VerifyLogged(LogLevel.Information, "purge is off (AlertPurge:IntervalMinutes", Times.Once);
    }

    [Fact]
    public async Task ThePurgeRunsOnceEachInterval_NotAtStartUp()
    {
        var worker = Worker(60);
        await worker.StartAsync(CancellationToken.None);
        await _clock.TimerCreated.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _clock.Advance(TimeSpan.FromMinutes(59));
        await Task.Delay(100);
        VerifyLogged(LogLevel.Error, "purge failed", Times.Never);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await WaitUntil(() => _logger.Invocations.Any(i => (LogLevel)i.Arguments[0] == LogLevel.Error));
        _clock.Advance(TimeSpan.FromMinutes(60));
        await WaitUntil(() => _logger.Invocations.Count(i => (LogLevel)i.Arguments[0] == LogLevel.Error) == 2);

        await worker.StopAsync(CancellationToken.None);
        worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue("a failed purge does not stop the worker");
    }

    [Fact]
    public async Task AFailedPurge_IsLogged_AndReportsNothingDeleted()
    {
        var deleted = await Worker(60).PurgeAsync(CancellationToken.None);

        deleted.Should().Be(0);
        _logger.Verify(l => l.Log(LogLevel.Error, It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((s, _) => s.ToString()!.Contains("purge failed after deleting 0 alert(s)")),
            It.IsNotNull<Exception>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }

    [Fact]
    public async Task APurgeCancelledByShutdown_EndsQuietly()
    {
        using var shutdown = new CancellationTokenSource();
        var scopes = new Mock<IServiceScopeFactory>();
        scopes.Setup(s => s.CreateScope()).Callback(shutdown.Cancel).Throws(() => new OperationCanceledException(shutdown.Token));

        var deleted = await Worker(60, scopes.Object).PurgeAsync(shutdown.Token);

        deleted.Should().Be(0);
        VerifyLogged(LogLevel.Error, "purge failed", Times.Never);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition not met in 10 s");
            await Task.Delay(20);
        }
    }
}
