namespace AuthService.Models.Responses;

/// <summary>A customer's sign-ins from one address: how many, the first and the last (UTC).</summary>
public sealed record CustomerLoginIpResponse(int CustomerId, string IpAddress, int Logins, DateTime FirstAt, DateTime LastAt);
