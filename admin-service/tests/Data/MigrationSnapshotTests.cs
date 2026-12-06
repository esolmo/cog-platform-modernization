using AdminService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AdminService.Tests.Data;

/// <summary>
/// The snapshot was edited by hand when <c>AuditLogUsesAuthIds</c> dropped the audit foreign key
/// (finding #20, phase 4b). This checks that edit: the snapshot and the model agree on every
/// foreign key and on the tables and columns. Older drift elsewhere (admin-service still ignores
/// <c>PendingModelChangesWarning</c>) is a follow-up in the finding #20 plan.
/// </summary>
public class MigrationSnapshotTests
{
    [Fact]
    public void Snapshot_MatchesModel_ForTablesColumnsAndForeignKeys()
    {
        using var db = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseSqlServer("Server=unused;Database=unused")   // never opened
            .Options);

        var snapshot = db.GetService<IMigrationsAssembly>().ModelSnapshot;
        snapshot.Should().NotBeNull();
        var snapshotModel = db.GetService<IModelRuntimeInitializer>()
            .Initialize((IModel)snapshot!.Model, designTime: true, validationLogger: null);

        var operations = db.GetService<IMigrationsModelDiffer>().GetDifferences(
            snapshotModel.GetRelationalModel(), db.GetService<IDesignTimeModel>().Model.GetRelationalModel());

        operations.Where(op => op is AddForeignKeyOperation or DropForeignKeyOperation
                or CreateTableOperation or DropTableOperation or AddColumnOperation or DropColumnOperation)
            .Select(op => op.GetType().Name).Should().BeEmpty();
    }
}
