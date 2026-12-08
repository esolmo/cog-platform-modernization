using AdminService.Data;
using AdminService.Entities;
using AdminService.Models;
using AdminService.Security;
using AdminService.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace AdminService.Tests.Unit;

public sealed class SystemConfigServiceTests : IDisposable
{
    private readonly AdminDbContext _db = new(new DbContextOptionsBuilder<AdminDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private readonly ConfigValueProtector _protector = new(
        ConfigValueProtector.DevelopmentKey, null, new HostingEnvironment { EnvironmentName = "Testing" });

    private readonly SystemConfigService _sut;

    public SystemConfigServiceTests()
    {
        _sut = new SystemConfigService(
            _db, new AuditService(_db, new HttpContextAccessor()), _protector, NullLogger<SystemConfigService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private async Task Seed(string key, string value, string category = "General", bool encrypted = false)
    {
        _db.SystemConfigurations.Add(new SystemConfiguration
        {
            Key = key, Value = value, Category = category, Description = "d", IsEncrypted = encrypted,
        });
        await _db.SaveChangesAsync();
    }

    private static UpsertConfigRequest Request(string key, string value, string category = "General", bool encrypted = false) =>
        new(key, value, category, "described", encrypted);

    [Fact]
    public async Task Upsert_CreatesANewSetting_AndAuditsItWithoutAnOldValue()
    {
        var result = await _sut.UpsertAsync(Request("site.name", "COG"), 7);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Value.Should().Be("COG");
        var stored = await _db.SystemConfigurations.SingleAsync();
        (stored.Value, stored.Description, stored.UpdatedBy).Should().Be(("COG", "described", "7"));
        var audit = await _db.AuditLogs.SingleAsync();
        audit.Action.Should().Be("config.upsert");
        audit.OldValues.Should().BeNull();
        audit.NewValues.Should().Contain("COG");
    }

    [Fact]
    public async Task Upsert_UpdatesTheValueAndTheCategory_AndAuditsTheOldValue()
    {
        await Seed("site.name", "Old", category: "General");

        await _sut.UpsertAsync(Request("site.name", "New", category: "Branding"), 7);

        var stored = await _db.SystemConfigurations.SingleAsync();
        (stored.Value, stored.Category).Should().Be(("New", "Branding"));
        (await _db.AuditLogs.SingleAsync()).OldValues.Should().Contain("Old");
    }

    [Fact]
    public async Task Upsert_KeepsAnEncryptedValue_WhenTheEditorLeavesItBlank()
    {
        await Seed("smtp.password", "s3cret", encrypted: true);

        var result = await _sut.UpsertAsync(Request("smtp.password", "", encrypted: true), 7);

        (await _db.SystemConfigurations.SingleAsync()).Value.Should().Be("s3cret");
        result.Value!.Value.Should().Be(SystemConfigService.EncryptedMask);
    }

    [Fact]
    public async Task Upsert_ReplacesAnEncryptedValue_WhenANewOneIsGiven()
    {
        await Seed("smtp.password", "s3cret", encrypted: true);

        await _sut.UpsertAsync(Request("smtp.password", "n3w", encrypted: true), 7);

        var stored = (await _db.SystemConfigurations.SingleAsync()).Value;
        stored.Should().StartWith(ConfigValueProtector.Prefix).And.NotContain("n3w");
        _protector.Unprotect("smtp.password", stored).Should().Be("n3w");
    }

    [Fact]
    public async Task Upsert_EncryptsANewEncryptedSetting_AndStoresOtherSettingsAsGiven()
    {
        await _sut.UpsertAsync(Request("api.token", "t0ken", encrypted: true), 7);
        await _sut.UpsertAsync(Request("site.name", "COG"), 7);

        var token = await _db.SystemConfigurations.SingleAsync(c => c.Key == "api.token");
        _protector.Unprotect("api.token", token.Value).Should().Be("t0ken");
        (await _db.SystemConfigurations.SingleAsync(c => c.Key == "site.name")).Value.Should().Be("COG");
    }

    [Fact]
    public async Task Upsert_StoresABlankEncryptedSetting_AsBlank()
    {
        await _sut.UpsertAsync(Request("smtp.password", "", encrypted: true), 7);

        (await _db.SystemConfigurations.SingleAsync()).Value.Should().BeEmpty();
    }

    [Fact]
    public async Task Upsert_StoresABlankValue_ForASettingThatIsNotEncrypted()
    {
        await Seed("banner.text", "Hello");

        await _sut.UpsertAsync(Request("banner.text", ""), 7);

        (await _db.SystemConfigurations.SingleAsync()).Value.Should().BeEmpty();
    }

    [Fact]
    public async Task Upsert_NeverWritesAnEncryptedValueToTheAuditLog()
    {
        await Seed("smtp.password", "s3cret", encrypted: true);

        await _sut.UpsertAsync(Request("smtp.password", "n3w", encrypted: true), 7);

        var audit = await _db.AuditLogs.SingleAsync();
        audit.OldValues.Should().NotContain("s3cret").And.Contain(SystemConfigService.EncryptedMask);
        audit.NewValues.Should().NotContain("n3w").And.Contain(SystemConfigService.EncryptedMask);
    }

    [Fact]
    public async Task GetAll_MasksEncryptedValues_AndFiltersByCategory()
    {
        await Seed("smtp.password", "s3cret", category: "Mail", encrypted: true);
        await Seed("site.name", "COG", category: "General");

        var all = await _sut.GetAllAsync();
        var mail = await _sut.GetAllAsync("Mail");

        // By category, then key: General before Mail.
        all.Select(c => c.Key).Should().Equal("site.name", "smtp.password");
        all[1].Value.Should().Be(SystemConfigService.EncryptedMask);
        mail.Should().ContainSingle().Which.Key.Should().Be("smtp.password");
    }

    [Fact]
    public async Task Get_ReturnsNull_ForAnUnknownKey()
    {
        (await _sut.GetAsync("nope")).Should().BeNull();
    }

    [Fact]
    public async Task Delete_RemovesTheSettingAndAuditsIt_OrSaysItWasNotFound()
    {
        await Seed("site.name", "COG");

        var deleted = await _sut.DeleteAsync("site.name", 7);
        var missing = await _sut.DeleteAsync("site.name", 7);

        deleted.IsSuccess.Should().BeTrue();
        (await _db.SystemConfigurations.AnyAsync()).Should().BeFalse();
        (await _db.AuditLogs.SingleAsync()).Action.Should().Be("config.delete");
        missing.IsSuccess.Should().BeFalse();
        missing.ErrorCode.Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task GetAuditLogs_PagesNewestFirst_AndFiltersByActionAndUser()
    {
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserId = i % 2, Username = $"u{i}", Action = i < 3 ? "user.create" : "role.delete",
                EntityType = "User", EntityId = i.ToString(), IpAddress = "::1", OccurredAt = start.AddHours(i),
            });
        }
        await _db.SaveChangesAsync();

        var firstPage = await _sut.GetAuditLogsAsync(1, 2);
        var creates = await _sut.GetAuditLogsAsync(1, 10, action: "user.create");
        var byUser = await _sut.GetAuditLogsAsync(1, 10, userId: 1);

        firstPage.Items.Select(a => a.EntityId).Should().Equal("4", "3");
        (firstPage.TotalCount, firstPage.TotalPages).Should().Be((5, 3));
        creates.TotalCount.Should().Be(3);
        byUser.Items.Should().OnlyContain(a => a.UserId == 1);
    }

    [Fact]
    public async Task OlderRows_WithoutADescriptionOrAnAddress_ReadAsBlank()
    {
        _db.SystemConfigurations.Add(new SystemConfiguration { Key = "legacy.key", Value = "v", Category = "General", Description = null });
        _db.AuditLogs.Add(new AuditLog { Username = "u", Action = "config.upsert", EntityType = "SystemConfiguration", EntityId = "legacy.key", IpAddress = null });
        await _db.SaveChangesAsync();

        (await _sut.GetAsync("legacy.key"))!.Description.Should().BeEmpty();
        (await _sut.GetAuditLogsAsync(1, 10)).Items.Single().IpAddress.Should().BeEmpty();
    }
}
