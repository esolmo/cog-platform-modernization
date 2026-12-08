using AdminService.Data;
using AdminService.Entities;
using AdminService.Security;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Moq;

namespace AdminService.Tests.Unit;

/// <summary>The start-up pass that encrypts legacy plaintext values and moves old ones to the current key.</summary>
public sealed class EncryptStoredConfigValuesTests : IDisposable
{
    private static readonly string OldKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    private readonly ServiceProvider _services;
    private readonly ConfigValueProtector _protector =
        new(ConfigValueProtector.DevelopmentKey, [OldKey], new HostingEnvironment { EnvironmentName = "Testing" });
    private readonly Mock<ILogger<EncryptStoredConfigValues>> _logger = new();

    public EncryptStoredConfigValuesTests()
    {
        var database = Guid.NewGuid().ToString();
        _services = new ServiceCollection()
            .AddDbContext<AdminDbContext>(o => o.UseInMemoryDatabase(database))
            .BuildServiceProvider();
        _logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
    }

    public void Dispose() => _services.Dispose();

    private EncryptStoredConfigValues Sut(IServiceScopeFactory? scopes = null) =>
        new(scopes ?? _services.GetRequiredService<IServiceScopeFactory>(), _protector, _logger.Object);

    private async Task SeedAsync(params (string Key, string Value, bool Encrypted)[] rows)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        foreach (var (key, value, encrypted) in rows)
            db.SystemConfigurations.Add(new SystemConfiguration { Key = key, Value = value, Category = "c", Description = "d", IsEncrypted = encrypted });
        await db.SaveChangesAsync();
    }

    private async Task<string> StoredAsync(string key)
    {
        using var scope = _services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<AdminDbContext>().SystemConfigurations.SingleAsync(c => c.Key == key)).Value;
    }

    private void VerifyLogged(LogLevel level, Times times) =>
        _logger.Verify(l => l.Log(level, It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(),
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), times);

    [Fact]
    public async Task EncryptsPlaintextValues_MarkedEncrypted_AndLeavesTheRestAlone()
    {
        var current = _protector.Protect("api.token", "t0ken");
        await SeedAsync(("smtp.password", "s3cret", true), ("blank.secret", "", true), ("site.name", "COG", false), ("api.token", current, true));

        var changed = await Sut().RunAsync(default);

        changed.Should().Be(1);
        _protector.Unprotect("smtp.password", await StoredAsync("smtp.password")).Should().Be("s3cret");
        (await StoredAsync("blank.secret")).Should().BeEmpty();
        (await StoredAsync("site.name")).Should().Be("COG");
        (await StoredAsync("api.token")).Should().Be(current);
        VerifyLogged(LogLevel.Information, Times.Once());
    }

    [Fact]
    public async Task ReEncryptsValuesUnderAPreviousKey_WithTheCurrentOne()
    {
        var old = new ConfigValueProtector(OldKey, null, new HostingEnvironment { EnvironmentName = "Production" });
        await SeedAsync(("smtp.password", old.Protect("smtp.password", "s3cret"), true));

        (await Sut().RunAsync(default)).Should().Be(1);

        var stored = await StoredAsync("smtp.password");
        _protector.UsesPreviousKey(stored).Should().BeFalse();
        _protector.Unprotect("smtp.password", stored).Should().Be("s3cret");
    }

    [Fact]
    public async Task AValueThatCannotBeDecrypted_IsLoggedAndSkipped_WithoutStoppingTheOthers()
    {
        var old = new ConfigValueProtector(OldKey, null, new HostingEnvironment { EnvironmentName = "Production" });
        var copiedFromAnotherEntry = old.Protect("other.key", "x");
        await SeedAsync(("broken", copiedFromAnotherEntry, true), ("smtp.password", "s3cret", true));

        (await Sut().RunAsync(default)).Should().Be(1);

        (await StoredAsync("broken")).Should().Be(copiedFromAnotherEntry);
        ConfigValueProtector.IsProtected(await StoredAsync("smtp.password")).Should().BeTrue();
        VerifyLogged(LogLevel.Error, Times.Once());
    }

    [Fact]
    public async Task NothingToDo_SavesAndLogsNothing()
    {
        await SeedAsync(("site.name", "COG", false));

        (await Sut().RunAsync(default)).Should().Be(0);

        VerifyLogged(LogLevel.Information, Times.Never());
    }

    [Fact]
    public async Task AFailure_IsLogged_AndDoesNotStopTheService()
    {
        var scopes = new Mock<IServiceScopeFactory>();
        scopes.Setup(s => s.CreateScope()).Throws(new InvalidOperationException("database down"));

        (await Sut(scopes.Object).RunAsync(default)).Should().Be(0);

        VerifyLogged(LogLevel.Error, Times.Once());
    }

    [Fact]
    public async Task ShuttingDown_IsNotLoggedAsAFailure()
    {
        await SeedAsync(("smtp.password", "s3cret", true));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        (await Sut().RunAsync(cts.Token)).Should().Be(0);

        VerifyLogged(LogLevel.Error, Times.Never());
        (await StoredAsync("smtp.password")).Should().Be("s3cret");
    }

    [Fact]
    public async Task AsAHostedService_ItRunsOnceAtStartUp()
    {
        await SeedAsync(("smtp.password", "s3cret", true));
        var sut = Sut();

        await sut.StartAsync(default);
        await sut.ExecuteTask!;

        ConfigValueProtector.IsProtected(await StoredAsync("smtp.password")).Should().BeTrue();
    }
}
