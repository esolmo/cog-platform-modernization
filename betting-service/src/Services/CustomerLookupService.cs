using BettingService.Models.Responses;
using Cog.Domain.Common;
using Cog.ServiceDefaults.Directory;
using Cog.ServiceDefaults.Security;

namespace BettingService.Services;

/// <summary>
/// Finds a customer to take a wager for (legacy BetMaker "open customer"): by accounts-service id
/// or by login. The caller sees only customers its <see cref="BettingScope"/> covers; any other
/// customer answers as unknown, so ids and logins cannot be probed.
/// </summary>
public interface ICustomerLookupService
{
    Task<Result<CustomerSummaryResponse>> GetByIdAsync(int customerId, CancellationToken ct);
    Task<Result<CustomerSummaryResponse>> GetByLoginAsync(string loginName, CancellationToken ct);
}

public sealed class CustomerLookupService(
    IAccountsDirectoryClient directory,
    IBettingAccessService access,
    ICurrentPrincipalAccessor principalAccessor,
    ILogger<CustomerLookupService> logger) : ICustomerLookupService
{
    /// <summary>accounts-service's login length limit; anything longer cannot be a login.</summary>
    public const int MaxLoginLength = 100;

    private CogPrincipal Caller => principalAccessor.Current;

    public async Task<Result<CustomerSummaryResponse>> GetByIdAsync(int customerId, CancellationToken ct) =>
        customerId <= 0
            ? NotFound()
            : await ToVisibleAsync(await directory.GetCustomerAsync(customerId, ct), customerId.ToString(), ct);

    public async Task<Result<CustomerSummaryResponse>> GetByLoginAsync(string loginName, CancellationToken ct)
    {
        var login = loginName?.Trim() ?? string.Empty;
        if (login.Length == 0 || login.Length > MaxLoginLength)
            return Result<CustomerSummaryResponse>.Failure("Enter a customer login.", "INVALID_REQUEST");
        return await ToVisibleAsync(await directory.GetCustomerByLoginAsync(login, ct), login, ct);
    }

    private async Task<Result<CustomerSummaryResponse>> ToVisibleAsync(
        DirectoryLookup<DirectoryCustomer> lookup, string asked, CancellationToken ct)
    {
        if (lookup.Outcome == DirectoryOutcome.Unavailable)
            return Unavailable();
        if (lookup.Outcome == DirectoryOutcome.NotFound)
            return NotFound();
        var customer = lookup.Value!;

        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return Unavailable();
        if (!scope.CanSeeCustomer(customer.Id, customer.AgentId))
        {
            logger.LogWarning("Customer lookup refused: {Caller} may not open customer {Asked}", Caller.AuditName, asked);
            return NotFound();
        }

        logger.LogInformation("Customer {CustomerId} opened by {Caller}", customer.Id, Caller.AuditName);
        return Result<CustomerSummaryResponse>.Success(
            new CustomerSummaryResponse(customer.Id, customer.LoginName, customer.AgentId, customer.Status, customer.CanWager));
    }

    private static Result<CustomerSummaryResponse> NotFound() =>
        Result<CustomerSummaryResponse>.Failure("Customer not found", "NOT_FOUND");

    private static Result<CustomerSummaryResponse> Unavailable() =>
        Result<CustomerSummaryResponse>.Failure("Customers cannot be looked up right now; please retry.", "ACCOUNTS_UNAVAILABLE");
}
