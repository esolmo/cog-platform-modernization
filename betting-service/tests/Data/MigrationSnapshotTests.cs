#pragma warning disable EF1001 // IMigrationsModelDiffer is internal EF API; fine for a test.
using BettingService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BettingService.Tests.Data;

/// <summary>
/// The model and the migrations' snapshot must describe the same schema: otherwise the next
/// <c>dotnet ef migrations add</c> silently carries unrelated changes, and <c>MigrateAsync</c>
/// fails with <c>PendingModelChangesWarning</c> (no longer ignored). If this fails after a model
/// change, add a migration.
/// </summary>
public class MigrationSnapshotTests
{
    [Fact]
    public void Snapshot_MatchesModel()
    {
        using var db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer("Server=unused;Database=unused")   // never opened: no query is run
            .Options);

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot;
        snapshot.Should().NotBeNull();
        var snapshotModel = db.GetService<IModelRuntimeInitializer>()
            .Initialize((IModel)snapshot!.Model, designTime: true, validationLogger: null);

        var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshotModel.GetRelationalModel(), db.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        operations.Select(o => o.GetType().Name).Should().BeEmpty();
    }
}
