using System.Text.Json;
using System.Text.Json.Serialization;
using AdminService.Models;
using FluentAssertions;

namespace AdminService.Tests.Unit;

/// <summary>
/// The JSON field names admin-ui reads (admin-ui/src/api/config.ts and roles.ts). A renamed
/// property would otherwise only show up as a blank column in the browser.
/// </summary>
public class DtoContractTests
{
    // The same options the controllers use: web defaults plus enums as strings.
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static Dictionary<string, JsonElement> Fields(object dto)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(dto, Web));
        return document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    [Fact]
    public void SystemConfig_HasTheFieldsTheConfigPageReads()
    {
        var updatedAt = new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc);
        var fields = Fields(new SystemConfigDto(3, "Betting.MaxWager", "[ENCRYPTED]", "Betting", "Cap", true, updatedAt));

        fields.Keys.Should().BeEquivalentTo("id", "key", "value", "category", "description", "isEncrypted", "updatedAt");
        fields["key"].GetString().Should().Be("Betting.MaxWager");
        fields["value"].GetString().Should().Be("[ENCRYPTED]");
        fields["isEncrypted"].GetBoolean().Should().BeTrue();
        fields["updatedAt"].GetDateTime().Should().Be(updatedAt);
    }

    [Fact]
    public void AuditLog_HasTheFieldsTheAuditPageReads_WithNullChangesKept()
    {
        var at = new DateTime(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);
        var entry = new AuditLogDto(11, 42, "admin", "user.delete", "User", "7", null, """{"isActive":false}""", "10.0.0.5", at);
        var page = Fields(new AuditLogPagedResult([entry], 41, 2, 20, 3));

        page.Keys.Should().BeEquivalentTo("items", "totalCount", "page", "pageSize", "totalPages");
        page["totalPages"].GetInt32().Should().Be(3);

        var item = page["items"].EnumerateArray().Single();
        item.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            "id", "userId", "username", "action", "entityType", "entityId", "oldValues", "newValues", "ipAddress", "occurredAt");
        item.GetProperty("oldValues").ValueKind.Should().Be(JsonValueKind.Null);
        item.GetProperty("newValues").GetString().Should().Be("""{"isActive":false}""");
        item.GetProperty("ipAddress").GetString().Should().Be("10.0.0.5");
        item.GetProperty("occurredAt").GetDateTime().Should().Be(at);
    }

    [Fact]
    public void Role_HasTheFieldsTheRolesPageReads()
    {
        var fields = Fields(new RoleDto(5, "Desk", "Front desk", true, false, [new PermissionDto(8, "Accounts.Read", "Accounts", "Read accounts")], 2));

        fields.Keys.Should().BeEquivalentTo("id", "name", "description", "isActive", "isSystemRole", "permissions", "userCount");
        var permission = fields["permissions"].EnumerateArray().Single();
        permission.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("id", "name", "category", "description");
        permission.GetProperty("category").GetString().Should().Be("Accounts");
        permission.GetProperty("description").GetString().Should().Be("Read accounts");
    }
}
