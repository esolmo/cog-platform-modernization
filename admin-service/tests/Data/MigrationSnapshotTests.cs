using AdminService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AdminService.Tests.Data;

/// <summary>
/// The model is exactly the schema the migrations build: no column type, length, nullability,
/// index or key differs, so start-up no longer needs to ignore <c>PendingModelChangesWarning</c>.
/// The snapshot was edited by hand when <c>AuditLogUsesAuthIds</c> dropped the audit foreign key
/// (finding #20, phase 4b); this also checks that edit.
/// </summary>
public class MigrationSnapshotTests
{
    [Fact]
    public void Snapshot_MatchesModel_Exactly()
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

        operations.Select(Describe).Should().BeEmpty();
        db.Database.HasPendingModelChanges().Should().BeFalse();
    }

    private static string Describe(MigrationOperation operation) => operation switch
    {
        AlterColumnOperation alter => $"{alter.GetType().Name} {alter.Table}.{alter.Name}",
        ColumnOperation column => $"{column.GetType().Name} {column.Table}.{column.Name}",
        _ => operation.GetType().Name,
    };
}
