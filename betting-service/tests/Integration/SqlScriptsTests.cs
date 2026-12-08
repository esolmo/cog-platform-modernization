using System.Text.RegularExpressions;
using BettingService.Data;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace BettingService.Tests.Integration;

/// <summary>
/// The SQL a DBA deploys. The idempotent script EF generates (<c>dotnet ef migrations script
/// --idempotent</c>) runs as a few large batches, and SQL Server compiles a whole batch before running
/// any of it, so a step that uses a column added earlier in the same batch fails on a new database
/// even though the service's own start-up migration (one command at a time) succeeds.
/// </summary>
[Collection("Betting Integration")]
public class SqlScriptsTests(BettingApiFactory factory)
{
    private BettingDbContext Context(string database) =>
        new(new DbContextOptionsBuilder<BettingDbContext>().UseSqlServer(factory.GetConnectionString(database)).Options);

    /// <summary>Runs a script the way sqlcmd does: batch by batch, split on GO lines.</summary>
    private async Task RunAsync(string database, string script)
    {
        await using var connection = new SqlConnection(factory.GetConnectionString(database));
        await connection.OpenAsync();
        foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task<string> FreshDatabaseAsync()
    {
        var name = $"BettingScripts_{Guid.NewGuid():N}";
        await using var connection = new SqlConnection(factory.GetConnectionString("master"));
        await connection.OpenAsync();
        await using var command = new SqlCommand($"CREATE DATABASE [{name}]", connection);
        await command.ExecuteNonQueryAsync();
        return name;
    }

    [Fact]
    public async Task TheIdempotentScript_BuildsANewDatabase_AndRunningItAgainChangesNothing()
    {
        string script;
        using (var generator = Context("unused"))
            script = generator.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        var database = await FreshDatabaseAsync();

        await RunAsync(database, script);
        await RunAsync(database, script);

        await using var db = Context(database);
        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        db.Database.HasPendingModelChanges().Should().BeFalse();
        await db.Database.MigrateAsync(); // nothing left to apply
        (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(db.Database.GetMigrations());
    }
}
