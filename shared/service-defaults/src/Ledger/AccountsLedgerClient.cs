using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cog.ServiceDefaults.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cog.ServiceDefaults.Ledger;

/// <summary>
/// Client for accounts-service's <c>/api/ledger</c>, the single place where customer money
/// moves. Every call carries a service token and an idempotency <c>reference</c>, so a call
/// can safely be retried: accounts-service applies each reference at most once.
/// </summary>
public interface IAccountsLedgerClient
{
    /// <summary>Reserve funds (a wager's risk). Settle or release later with the same reference.</summary>
    Task<LedgerResult> HoldAsync(string reference, LedgerCustomer customer, decimal amount, string? description, CancellationToken ct);

    /// <summary>Settle a hold with the customer's net result (+win, −loss, 0 push).</summary>
    Task<LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct);

    /// <summary>Cancel a hold and return the reserved funds.</summary>
    Task<LedgerResult> ReleaseAsync(string reference, CancellationToken ct);

    /// <summary>Immediate withdrawal from the customer's figure (credit-checked).</summary>
    Task<LedgerResult> DebitAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct);

    /// <summary>Immediate deposit to the customer's figure.</summary>
    Task<LedgerResult> CreditAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct);
}

/// <summary>Read-only view of a customer's spending power in accounts-service.</summary>
public interface IAccountsBalanceClient
{
    /// <summary>Available credit, or <c>null</c> when accounts-service cannot answer (never a fake 0).</summary>
    Task<decimal?> GetAvailableCreditAsync(int customerId, CancellationToken ct);
}

/// <summary>
/// A customer as accounts-service knows it: by its id (the <c>domain_id</c> claim of a customer
/// token) or by login name (services with their own id space, e.g. betting-service).
/// </summary>
public readonly record struct LedgerCustomer(int? Id, string? LoginName)
{
    public static LedgerCustomer ById(int id) => new(id, null);
    public static LedgerCustomer ByLoginName(string loginName) => new(null, loginName);
}

/// <summary>Mirrors accounts-service's TransactionType values used for ledger entries.</summary>
public enum LedgerEntryType
{
    WagerSettlement  = 7,
    CasinoAdjustment = 9,
    ManualCorrection = 10
}

public enum LedgerOutcome
{
    Success,
    /// <summary>The customer cannot afford it (HTTP 422 INSUFFICIENT_CREDIT).</summary>
    InsufficientCredit,
    /// <summary>Accounts-service refused the request (inactive customer, unknown hold, conflict, ...).</summary>
    Rejected,
    /// <summary>Accounts-service could not be reached or failed; the outcome is unknown, retry with the same reference.</summary>
    Unavailable
}

public sealed record LedgerResult(LedgerOutcome Outcome, string? ErrorCode = null, string? Error = null)
{
    public bool IsSuccess => Outcome == LedgerOutcome.Success;
    public static readonly LedgerResult Ok = new(LedgerOutcome.Success);

    /// <summary>The customer's available credit after the operation, when accounts-service reported it.</summary>
    public decimal? AvailableCredit { get; init; }
}

public sealed class AccountsLedgerClient(HttpClient http, ILogger<AccountsLedgerClient> logger)
    : IAccountsLedgerClient, IAccountsBalanceClient
{
    public async Task<decimal?> GetAvailableCreditAsync(int customerId, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"api/customers/{customerId}/balance", ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Balance of customer {CustomerId} unavailable: HTTP {Status}", customerId, (int)response.StatusCode);
                return null;
            }
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return TryReadDecimal(json, "availableCredit");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || ex is TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Balance of customer {CustomerId} unavailable", customerId);
            return null;
        }
    }

    public const string HttpClientName = "accounts-ledger";

    public Task<LedgerResult> HoldAsync(string reference, LedgerCustomer customer, decimal amount, string? description, CancellationToken ct) =>
        SendAsync("api/ledger/holds", new
        {
            reference, customerId = customer.Id, customerLoginName = customer.LoginName, amount, description
        }, reference, ct);

    public Task<LedgerResult> SettleAsync(string reference, decimal netAmount, CancellationToken ct) =>
        SendAsync($"api/ledger/holds/{Uri.EscapeDataString(reference)}/settle", new { netAmount }, reference, ct);

    public Task<LedgerResult> ReleaseAsync(string reference, CancellationToken ct) =>
        SendAsync($"api/ledger/holds/{Uri.EscapeDataString(reference)}/release", new { }, reference, ct);

    public Task<LedgerResult> DebitAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct) =>
        SendAsync("api/ledger/debits", new
        {
            reference, customerId = customer.Id, customerLoginName = customer.LoginName, amount, type = (int)type, description
        }, reference, ct);

    public Task<LedgerResult> CreditAsync(string reference, LedgerCustomer customer, decimal amount, LedgerEntryType type, string? description, CancellationToken ct) =>
        SendAsync("api/ledger/credits", new
        {
            reference, customerId = customer.Id, customerLoginName = customer.LoginName, amount, type = (int)type, description
        }, reference, ct);

    private async Task<LedgerResult> SendAsync(string path, object body, string reference, CancellationToken ct)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(path, body, ct);
            if (response.IsSuccessStatusCode)
                return LedgerResult.Ok with { AvailableCredit = await ReadAvailableCreditAsync(response, ct) };

            var (errorCode, error) = await ReadErrorAsync(response, ct);
            if ((int)response.StatusCode >= 500)
            {
                logger.LogError("Ledger {Path} for {Reference} failed with {Status}: {Error}",
                    path, reference, (int)response.StatusCode, error);
                return new LedgerResult(LedgerOutcome.Unavailable, errorCode, error);
            }

            logger.LogWarning("Ledger {Path} for {Reference} refused ({Status} {ErrorCode}): {Error}",
                path, reference, (int)response.StatusCode, errorCode, error);
            return response.StatusCode == HttpStatusCode.UnprocessableEntity && errorCode == "INSUFFICIENT_CREDIT"
                ? new LedgerResult(LedgerOutcome.InsufficientCredit, errorCode, error)
                : new LedgerResult(LedgerOutcome.Rejected, errorCode, error);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Ledger {Path} for {Reference}: accounts-service unreachable", path, reference);
            return new LedgerResult(LedgerOutcome.Unavailable, "ACCOUNTS_UNAVAILABLE", ex.Message);
        }
    }

    private static async Task<decimal?> ReadAvailableCreditAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return TryReadDecimal(await response.Content.ReadFromJsonAsync<JsonElement>(ct), "availableCredit");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private static decimal? TryReadDecimal(JsonElement json, string camelName)
    {
        if (json.ValueKind != JsonValueKind.Object) return null;
        if (!json.TryGetProperty(camelName, out var value)
            && !json.TryGetProperty(char.ToUpperInvariant(camelName[0]) + camelName[1..], out value))
            return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : null;
    }

    private static async Task<(string? Code, string? Message)> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            string? Read(string name) =>
                json.ValueKind == JsonValueKind.Object
                && (json.TryGetProperty(name, out var v) || json.TryGetProperty(char.ToUpperInvariant(name[0]) + name[1..], out v))
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return (Read("errorCode"), Read("error"));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return (null, response.ReasonPhrase);
        }
    }
}

public static class AccountsLedgerClientExtensions
{
    /// <summary>
    /// Registers <see cref="IAccountsLedgerClient"/> against <c>Services:AccountsService:BaseUrl</c>
    /// (default http://localhost:5020), authenticated with this service's own service token.
    /// Requires <c>AddCogJwtAuthentication</c>, which registers the token handler.
    /// </summary>
    public static IServiceCollection AddAccountsLedgerClient(this IServiceCollection services, IConfiguration configuration)
    {
        var baseUrl = configuration["Services:AccountsService:BaseUrl"] ?? "http://localhost:5020";
        services.AddHttpClient<AccountsLedgerClient>(AccountsLedgerClient.HttpClientName, client =>
            {
                client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
                client.Timeout = TimeSpan.FromSeconds(10);
            })
            .AddHttpMessageHandler<ServiceTokenHandler>();
        services.AddTransient<IAccountsLedgerClient>(sp => sp.GetRequiredService<AccountsLedgerClient>());
        services.AddTransient<IAccountsBalanceClient>(sp => sp.GetRequiredService<AccountsLedgerClient>());
        return services;
    }
}
