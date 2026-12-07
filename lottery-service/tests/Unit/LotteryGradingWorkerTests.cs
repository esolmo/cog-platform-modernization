using FluentAssertions;
using LotteryService.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace LotteryService.Tests.Unit;

public class LotteryGradingWorkerTests
{
    private readonly Mock<ILotteryGradingService> _grading = new();

    private LotteryGradingWorker Worker(int intervalSeconds = 60)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _grading.Object);
        var provider = services.BuildServiceProvider();
        return new LotteryGradingWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new LotteryGradingOptions { WorkerIntervalSeconds = intervalSeconds, WorkerDrawingsPerRound = 7 }),
            TimeProvider.System,
            NullLogger<LotteryGradingWorker>.Instance);
    }

    [Fact]
    public async Task Rounds_WalkTheDrawingsById_AndWrapAround()
    {
        _grading.SetupSequence(g => g.GradeOutstandingDrawingsAsync(7, It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([1, 2, 3, 4, 5, 6, 7])   // a full round: continue after 7
            .ReturnsAsync([9, 12])                  // the rest: start over
            .ReturnsAsync([1]);
        var worker = Worker();

        await worker.RunRoundAsync(CancellationToken.None);
        await worker.RunRoundAsync(CancellationToken.None);
        await worker.RunRoundAsync(CancellationToken.None);

        _grading.Verify(g => g.GradeOutstandingDrawingsAsync(7, 0, It.IsAny<CancellationToken>()), Times.Exactly(2));
        _grading.Verify(g => g.GradeOutstandingDrawingsAsync(7, 7, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Round_ThatFails_IsLogged_NotThrown()
    {
        _grading.Setup(g => g.GradeOutstandingDrawingsAsync(It.IsAny<int>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database down"));

        var round = () => Worker().RunRoundAsync(CancellationToken.None);

        await round.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Worker_IsOff_WhenTheIntervalIsZero()
    {
        var worker = Worker(intervalSeconds: 0);

        await worker.StartAsync(CancellationToken.None);

        // .NET 10 runs ExecuteAsync in the background: it ends on its own, without a stop.
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        _grading.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Worker_StopsCleanly()
    {
        var worker = Worker(intervalSeconds: 3600);
        await worker.StartAsync(CancellationToken.None);

        await worker.StopAsync(CancellationToken.None);

        // .NET 10 starts ExecuteAsync with Task.Run on the stopping token: stopped before it ran,
        // the task is Canceled rather than RanToCompletion. Either way it stopped without a fault.
        worker.ExecuteTask!.IsCompleted.Should().BeTrue();
        worker.ExecuteTask.IsFaulted.Should().BeFalse();
    }
}
