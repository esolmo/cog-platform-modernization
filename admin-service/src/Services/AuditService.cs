using AdminService.Data;
using AdminService.Entities;
using Cog.ServiceDefaults.Security;

namespace AdminService.Services;

public interface IAuditService
{
    Task LogAsync(
        int userId,
        string action,
        string entityType,
        string entityId,
        string? oldValues = null,
        string? newValues = null,
        string? ipAddress = null,
        CancellationToken ct = default);
}

public class AuditService(AdminDbContext db, IHttpContextAccessor httpContextAccessor) : IAuditService
{
    public async Task LogAsync(
        int userId,
        string action,
        string entityType,
        string entityId,
        string? oldValues = null,
        string? newValues = null,
        string? ipAddress = null,
        CancellationToken ct = default)
    {
        var resolvedIp = ipAddress
            ?? httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";

        // userId is the caller's auth-service id; the name comes from the same token.
        var username = CogPrincipal.FromClaims(httpContextAccessor.HttpContext?.User).AuditName;

        db.AuditLogs.Add(new AuditLog
        {
            UserId = userId,
            Username = username,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            OldValues = oldValues,
            NewValues = newValues,
            IpAddress = resolvedIp,
            OccurredAt = DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);
    }
}
