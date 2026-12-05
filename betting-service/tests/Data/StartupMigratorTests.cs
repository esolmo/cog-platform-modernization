using BettingService.Data;
using FluentAssertions;
using BettingService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BettingService.Tests.Data;

/// <summary>
/// Development startup: an unreachable database is skipped. Schema and model errors stop
/// startup: those cases run against SQL Server in <c>BettingMigrationsIntegrationTests</c>.
/// </summary>
public class StartupMigratorTests
{
    // Nothing listens on port 1: the connection is refused at once.
    private const string UnreachableServer =
        "Server=tcp:127.0.0.1,1;Database=unused;User ID=x;Password=x;Connect Timeout=2;ConnectRetryCount=0;Encrypt=False";

    [Fact]
    public async Task MigrateAsync_UnreachableDatabase_LogsAndContinues()
    {
        await using var db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer(UnreachableServer).Options);
        var logger = new CapturingLogger();

        var act = () => StartupMigrator.MigrateAsync(
            db, new HostingEnvironment { EnvironmentName = "Development" }, logger);

        await act.Should().NotThrowAsync();
        logger.Errors.Should().ContainSingle().Which.Should().Contain("Database unreachable");
    }

    [Fact]
    public async Task MigrateAsync_ModelChangeWithoutMigration_AbortsStartup()
    {
        // The check needs no database: the unreachable server is never contacted.
        await using var db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer(UnreachableServer)
            .ReplaceService<IModelCustomizer, UnmigratedColumnCustomizer>()
            .Options);

        var act = () => StartupMigrator.MigrateAsync(
            db, new HostingEnvironment { EnvironmentName = "Development" }, new CapturingLogger());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*PendingModelChangesWarning*");
    }

    /// <summary>The real model plus one column that no migration creates.</summary>
    private sealed class UnmigratedColumnCustomizer(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<AuditLog>().Property<string>("UnmigratedColumn");
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Errors { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Errors.Add(formatter(state, exception));
        }
    }
}
