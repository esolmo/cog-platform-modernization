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

    public async Task<Result<CustomerSummaryResponse>> GetByIdAsync(int customerId, CancellationToken ct)
    {
        if (customerId <= 0)
            return NotFound();
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return Unavailable();
        // A customer, or a caller who sees no customer, is answered without asking accounts-service.
        if (IsLimitedToItself(scope) && scope.OwnCustomerId != customerId)
            return Refused(customerId.ToString());
        return ToVisible(await directory.GetCustomerAsync(customerId, ct), scope, customerId.ToString());
    }

    public async Task<Result<CustomerSummaryResponse>> GetByLoginAsync(string loginName, CancellationToken ct)
    {
        var login = loginName?.Trim() ?? string.Empty;
        if (login.Length == 0 || login.Length > MaxLoginLength)
            return Result<CustomerSummaryResponse>.Failure("Enter a customer login.", "INVALID_REQUEST");
        var scope = await access.GetScopeAsync(Caller, ct);
        if (scope.IsUnavailable)
            return Unavailable();
        if (IsLimitedToItself(scope) && scope.OwnCustomerId is null)
            return Refused(login);
        return ToVisible(await directory.GetCustomerByLoginAsync(login, ct), scope, login);
    }

    /// <summary>The caller sees at most its own customer record (a customer, or staff who see none).</summary>
    private static bool IsLimitedToItself(BettingScope scope) =>
        !scope.IsUnrestricted && !scope.ActsForAnyCustomer && !scope.ViewsAnyCustomer && scope.AgentIds.Count == 0;

    private Result<CustomerSummaryResponse> ToVisible(
        DirectoryLookup<DirectoryCustomer> lookup, BettingScope scope, string asked)
    {
        if (lookup.Outcome == DirectoryOutcome.Unavailable)
            return Unavailable();
        if (lookup.Outcome == DirectoryOutcome.NotFound)
            return NotFound();
        var customer = lookup.Value!;
        if (!scope.CanSeeCustomer(customer.Id, customer.AgentId))
            return Refused(asked);

        logger.LogInformation("Customer {CustomerId} opened by {Caller}", customer.Id, Caller.AuditName);
        return Result<CustomerSummaryResponse>.Success(
            new CustomerSummaryResponse(customer.Id, customer.LoginName, customer.AgentId, customer.Status, customer.CanWager));
    }

    /// <summary>Answered as an unknown customer, so ids and logins cannot be probed.</summary>
    private Result<CustomerSummaryResponse> Refused(string asked)
    {
        logger.LogWarning("Customer lookup refused: {Caller} may not open customer {Asked}", Caller.AuditName, asked);
        return NotFound();
    }

    private static Result<CustomerSummaryResponse> NotFound() =>
        Result<CustomerSummaryResponse>.Failure("Customer not found", "NOT_FOUND");

    private static Result<CustomerSummaryResponse> Unavailable() =>
        Result<CustomerSummaryResponse>.Failure("Customers cannot be looked up right now; please retry.", "ACCOUNTS_UNAVAILABLE");
}
