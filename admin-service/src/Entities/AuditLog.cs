namespace AdminService.Entities;

/// <summary>
/// Immutable audit trail for all administrative actions.
/// </summary>
public class AuditLog
{
    public long Id { get; set; }
    /// <summary>The acting user's auth-service id (token <c>sub</c>); 0 when unknown. No foreign key.</summary>
    public int UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;       // e.g. "user.create", "role.assign"
    public string EntityType { get; set; } = string.Empty;   // e.g. "User", "Role"
    public string EntityId { get; set; } = string.Empty;
    public string? OldValues { get; set; }  // JSON snapshot before change
    public string? NewValues { get; set; }  // JSON snapshot after change
    /// <summary>Null on rows written before the address was recorded.</summary>
    public string? IpAddress { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
