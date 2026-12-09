namespace AuthService.Models.Requests;

/// <summary>The customers (accounts-service ids) whose sign-in addresses since <see cref="Since"/> are wanted.</summary>
public sealed record CustomerLoginIpsRequest(IReadOnlyList<int> CustomerIds, DateTimeOffset Since);
