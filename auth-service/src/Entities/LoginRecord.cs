namespace AuthService.Entities;

/// <summary>
/// One successful sign-in and the address it came from (legacy login IP log, read by the agents'
/// IP Checker). Kept apart from refresh tokens, which are revoked and cleaned up.
/// </summary>
public class LoginRecord
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public UserType UserType { get; set; }
    /// <summary>The user's agent or customer id in accounts-service, when it has one.</summary>
    public int? DomainEntityId { get; set; }
    public required string IpAddress { get; set; }
    public DateTime LoggedInAt { get; set; } = DateTime.UtcNow;
}
