using AccountsService.Data;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AccountsService.Tests.Unit;

/// <summary>The factory <c>dotnet ef</c> uses: SQL Server, from ACCOUNTS_DESIGN_CONNECTION or a local default.</summary>
[Collection(nameof(DesignTimeFactoryTests))]   // the environment variable is process-wide
public class DesignTimeFactoryTests
{
    private const string Variable = "ACCOUNTS_DESIGN_CONNECTION";

    [Fact]
    public void WithoutTheVariable_TargetsALocalSqlServer()
    {
        var saved = Environment.GetEnvironmentVariable(Variable);
        Environment.SetEnvironmentVariable(Variable, null);
        try
        {
            using var db = new AccountsDbContextDesignTimeFactory().CreateDbContext([]);

            db.Database.IsSqlServer().Should().BeTrue();
            db.Database.GetConnectionString().Should().Contain("localhost,1433").And.Contain("CogAccounts");
        }
        finally { Environment.SetEnvironmentVariable(Variable, saved); }
    }

    [Fact]
    public void WithTheVariable_UsesIt()
    {
        var saved = Environment.GetEnvironmentVariable(Variable);
        Environment.SetEnvironmentVariable(Variable, "Server=db.example;Database=Elsewhere;Integrated Security=true");
        try
        {
            using var db = new AccountsDbContextDesignTimeFactory().CreateDbContext([]);

            db.Database.GetConnectionString().Should().Contain("db.example").And.Contain("Elsewhere");
        }
        finally { Environment.SetEnvironmentVariable(Variable, saved); }
    }
}
