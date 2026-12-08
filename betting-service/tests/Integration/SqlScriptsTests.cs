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
/// database/migrations/betting-service/*.sql, the scripts a DBA runs by hand: one per EF migration,
/// identical to what EF generates for it, and a database built from them is one the service accepts.
/// The full idempotent script (<c>dotnet ef migrations script --idempotent</c>) builds one too.
/// </summary>
[Collection("Betting Integration")]
public class SqlScriptsTests(BettingApiFactory factory)
{
    private static readonly string ScriptFolder = Path.Combine(AppContext.BaseDirectory, "sql");

    private static string[] Scripts() => Directory.GetFiles(ScriptFolder, "*.sql").Order(StringComparer.Ordinal).ToArray();

    private BettingDbContext Context(string database) =>
        new(new DbContextOptionsBuilder<BettingDbContext>().UseSqlServer(factory.GetConnectionString(database)).Options);

    /// <summary>Runs SQL text the way sqlcmd does: batch by batch, split on GO lines.</summary>
    private async Task RunScriptAsync(string database, string sql)
    {
        await using var connection = new SqlConnection(factory.GetConnectionString(database));
        await connection.OpenAsync();
        foreach (var batch in Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            await using var command = new SqlCommand(batch, connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Runs a script file.</summary>
    private Task RunAsync(string database, string script) => RunScriptAsync(database, File.ReadAllText(script));

    private async Task<string> FreshDatabaseAsync()
    {
        var name = $"BettingScripts_{Guid.NewGuid():N}";
        await using var connection = new SqlConnection(factory.GetConnectionString("master"));
        await connection.OpenAsync();
        await using var command = new SqlCommand($"CREATE DATABASE [{name}]", connection);
        await command.ExecuteNonQueryAsync();
        return name;
    }

    /// <summary>Drops the header comments, the BOM, line-ending and EF-version differences.</summary>
    private static string Normalise(string sql) =>
        Regex.Replace(
            string.Join('\n', sql.Replace("\r\n", "\n").TrimStart('﻿').Split('\n').SkipWhile(l => l.StartsWith("--"))),
            @"N'\d+\.\d+\.\d+[^']*'\)", "N'<version>')").Trim();

    [Fact]
    public void ThereIsOneScriptPerMigration_InOrder()
    {
        using var db = Context("unused");

        var migrations = db.Database.GetMigrations().ToArray();

        Scripts().Select(Path.GetFileName).Should().Equal(
            migrations.Select((id, i) => $"{i + 1:000}_{id[(id.IndexOf('_') + 1)..]}.sql"));
    }

    [Fact]
    public void EachScript_IsWhatEfGeneratesForItsMigration()
    {
        using var db = Context("unused");
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetMigrations().ToArray();
        var scripts = Scripts();

        for (var i = 0; i < migrations.Length; i++)
        {
            var from = i == 0 ? Migration.InitialDatabase : migrations[i - 1];
            var generated = migrator.GenerateScript(from, migrations[i], MigrationsSqlGenerationOptions.Idempotent);

            Normalise(File.ReadAllText(scripts[i])).Should().Be(Normalise(generated),
                $"{Path.GetFileName(scripts[i])} must match migration {migrations[i]}; regenerate it with dotnet ef migrations script");
        }
    }

    [Fact]
    public async Task ADatabaseBuiltByTheScripts_IsUpToDate_AndRunningThemAgainChangesNothing()
    {
        var database = await FreshDatabaseAsync();

        foreach (var script in Scripts()) await RunAsync(database, script);
        foreach (var script in Scripts()) await RunAsync(database, script);

        await using var db = Context(database);
        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        db.Database.HasPendingModelChanges().Should().BeFalse();
        await db.Database.MigrateAsync(); // nothing left to apply
        (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(db.Database.GetMigrations());
    }

    [Fact]
    public async Task TheIdempotentScript_BuildsANewDatabase_AndRunningItAgainChangesNothing()
    {
        string script;
        using (var generator = Context("unused"))
            script = generator.GetService<IMigrator>().GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        var database = await FreshDatabaseAsync();

        await RunScriptAsync(database, script);
        await RunScriptAsync(database, script);

        await using var db = Context(database);
        (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty();
        db.Database.HasPendingModelChanges().Should().BeFalse();
        await db.Database.MigrateAsync(); // nothing left to apply
        (await db.Database.GetAppliedMigrationsAsync()).Should().Equal(db.Database.GetMigrations());
    }
}
