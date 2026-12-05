#pragma warning disable EF1001 // IMigrationsModelDiffer is internal EF API; fine for a test.
using BettingService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Xunit;

namespace BettingService.Tests.Data;

/// <summary>
/// The model snapshot was edited by hand in finding #20, phases 2 and 3, because it has older
/// drift that <c>migrations add</c> would sweep into any new migration. This checks the edits:
/// snapshot and model may differ only by that known drift (indexes, foreign-key behaviour, column
/// types and the SportTypes seed rows on existing tables), never by a table or column.
/// Once the drift is fixed in its own migration, tighten this to "no differences at all".
/// </summary>
public class MigrationSnapshotTests
{
    private static readonly HashSet<string> TablesWithKnownDrift =
        ["SportTypes", "Games", "GamePeriods", "LineSets", "LineShades", "Wagers", "WagerItems", "AuditLogs"];

    [Fact]
    public void Snapshot_MatchesModel_ExceptKnownDrift()
    {
        using var db = new BettingDbContext(new DbContextOptionsBuilder<BettingDbContext>()
            .UseSqlServer("Server=unused;Database=unused")   // never opened: no query is run
            .Options);

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot;
        snapshot.Should().NotBeNull();
        var snapshotModel = db.GetService<IModelRuntimeInitializer>()
            .Initialize((IModel)snapshot!.Model, designTime: true, validationLogger: null);
        var currentModel = db.GetService<IDesignTimeModel>().Model;

        var operations = db.GetService<IMigrationsModelDiffer>()
            .GetDifferences(snapshotModel.GetRelationalModel(), currentModel.GetRelationalModel());

        operations.Should().NotContain(op => op is CreateTableOperation || op is DropTableOperation
            || op is AddColumnOperation || op is DropColumnOperation
            || op is RenameTableOperation || op is RenameColumnOperation,
            "the snapshot must have exactly the model's tables and columns");

        operations.Should().OnlyContain(op =>
                op is CreateIndexOperation || op is DropIndexOperation
                || op is AddForeignKeyOperation || op is DropForeignKeyOperation
                || op is AlterColumnOperation || op is DeleteDataOperation,
            "only the known drift kinds are expected");

        operations.Select(TableOf).Should().OnlyContain(t => t != null && TablesWithKnownDrift.Contains(t));
    }

    private static string? TableOf(MigrationOperation op) => op switch
    {
        CreateIndexOperation o     => o.Table,
        DropIndexOperation o       => o.Table,
        AddForeignKeyOperation o   => o.Table,
        DropForeignKeyOperation o  => o.Table,
        AlterColumnOperation o     => o.Table,
        DeleteDataOperation o      => o.Table,
        _                          => null
    };
}
