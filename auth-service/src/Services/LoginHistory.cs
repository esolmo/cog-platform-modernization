using System.Net;
using AuthService.Data;
using AuthService.Data.Configurations;
using AuthService.Entities;
using AuthService.Models.Requests;
using AuthService.Models.Responses;
using Microsoft.EntityFrameworkCore;

namespace AuthService.Services;

public interface ILoginHistory
{
    /// <summary>
    /// Where the given customers signed in from since a moment: one row per customer and
    /// address, with how many times and when first and last.
    /// </summary>
    Task<IReadOnlyList<CustomerLoginIpResponse>> GetCustomerLoginIpsAsync(CustomerLoginIpsRequest request, CancellationToken ct);
}

public sealed class LoginHistory(AuthDbContext db, ILogger<LoginHistory> logger) : ILoginHistory
{
    /// <summary>The most customers one request may ask about.</summary>
    public const int MaxCustomers = 10_000;

    /// <summary>
    /// An address as the IP Checker compares them: IPv4-mapped IPv6 as plain IPv4, anything that
    /// is not an IP address dropped (null).
    /// </summary>
    public static string? NormalizeIp(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress) || !IPAddress.TryParse(ipAddress.Trim(), out var parsed))
            return null;
        var text = (parsed.IsIPv4MappedToIPv6 ? parsed.MapToIPv4() : parsed).ToString();
        return text.Length <= LoginRecordConfiguration.MaxIpLength ? text : null;
    }

    public async Task<IReadOnlyList<CustomerLoginIpResponse>> GetCustomerLoginIpsAsync(CustomerLoginIpsRequest request, CancellationToken ct)
    {
        var customerIds = request.CustomerIds.Distinct().ToList();
        var since = request.Since.UtcDateTime;
        var rows = await db.LoginRecords.AsNoTracking()
            .Where(r => r.UserType == UserType.Customer && r.DomainEntityId != null
                        && customerIds.Contains(r.DomainEntityId.Value) && r.LoggedInAt >= since)
            .GroupBy(r => new { CustomerId = r.DomainEntityId!.Value, r.IpAddress })
            .Select(g => new CustomerLoginIpResponse(g.Key.CustomerId, g.Key.IpAddress, g.Count(),
                g.Min(r => r.LoggedInAt), g.Max(r => r.LoggedInAt)))
            .ToListAsync(ct);
        logger.LogInformation("Login IPs for {Customers} customers since {Since:o}: {Rows} customer/address pairs",
            customerIds.Count, request.Since, rows.Count);
        return rows;
    }
}
