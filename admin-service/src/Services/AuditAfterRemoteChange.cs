namespace AdminService.Services;

public static class AuditAfterRemoteChange
{
    /// <summary>
    /// Writes admin-service's audit entry for a change auth-service has already applied. A failure
    /// is logged (with the entry) and swallowed: the change happened, and reporting a 500 would make
    /// the caller retry it. auth-service's own audit columns still record who made it.
    /// </summary>
    public static async Task LogAppliedAsync(
        this IAuditService audit, ILogger logger, int userId, string action, string entityType, string entityId,
        string? oldValues = null, string? newValues = null, CancellationToken ct = default)
    {
        try
        {
            await audit.LogAsync(userId, action, entityType, entityId, oldValues, newValues, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex,
                "Audit entry lost: {Action} on {EntityType} {EntityId} by user {UserId} was applied in auth-service. Old={OldValues} New={NewValues}",
                action, entityType, entityId, userId, oldValues, newValues);
        }
    }
}
