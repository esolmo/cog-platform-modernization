using AccountsService.Common;
using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Models.Responses;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Services;

/// <summary>
/// The single place where other services move customer money. Every operation is
/// idempotent by <c>Reference</c>, runs in a DB transaction and is retried on concurrent
/// balance updates (see <see cref="BalanceWriteExecutor"/>).
/// </summary>
public interface ILedgerService
{
    Task<Result<LedgerOperationResponse>> CreateHoldAsync(CreateHoldRequest request, string caller, CancellationToken ct);
    Task<Result<LedgerOperationResponse>> SettleHoldAsync(string reference, SettleHoldRequest request, string caller, CancellationToken ct);
    Task<Result<LedgerOperationResponse>> ReleaseHoldAsync(string reference, string caller, CancellationToken ct);
    Task<Result<LedgerOperationResponse>> PostDebitAsync(PostLedgerEntryRequest request, string caller, CancellationToken ct);
    Task<Result<LedgerOperationResponse>> PostCreditAsync(PostLedgerEntryRequest request, string caller, CancellationToken ct);
    Task<Result<LedgerOperationResponse>> GetByReferenceAsync(string reference, CancellationToken ct);
}

public sealed class LedgerService(AccountsDbContext db, ILogger<LedgerService> logger) : ILedgerService
{
    public const int MaxReferenceLength = 100;

    /// <summary>Upper bound for a settled win (a parlay can pay far more than its risk).</summary>
    public const decimal MaxSettlementAmount = TransactionLimits.MaxAmount * 100;

    // ── Holds ────────────────────────────────────────────────────────────────

    public Task<Result<LedgerOperationResponse>> CreateHoldAsync(
        CreateHoldRequest request, string caller, CancellationToken ct) =>
        CreateOperationAsync(request, LedgerOperationKind.Hold, TransactionType.WagerSettlement, caller, ct);

    public async Task<Result<LedgerOperationResponse>> SettleHoldAsync(
        string reference, SettleHoldRequest request, string caller, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return Invalid("Reference is required.");
        if (request.NetAmount > MaxSettlementAmount || decimal.Round(request.NetAmount, 2) != request.NetAmount)
            return Invalid("NetAmount is out of range.");

        return await BalanceWriteExecutor.ExecuteAsync(db, async token =>
        {
            var hold = await FindHoldAsync(reference, token);
            if (hold is null)
                return NotFound(reference);

            if (hold.Status == LedgerOperationStatus.Settled && hold.SettledNetAmount == request.NetAmount)
                return Result<LedgerOperationResponse>.Success(ToResponse(hold, null, isReplay: true));
            if (hold.Status != LedgerOperationStatus.Held)
                return Result<LedgerOperationResponse>.Failure(
                    $"Hold '{reference}' is already {hold.Status}.", "INVALID_STATE");
            if (request.NetAmount < -hold.Amount)
                return Invalid($"A settlement cannot lose more than the held amount ({hold.Amount:F2}).");

            var balance = hold.Customer.Balance;
            ReleasePending(balance, hold.Amount);

            if (request.NetAmount != 0)
            {
                var transaction = AppendTransaction(
                    hold.Customer,
                    request.NetAmount > 0 ? TransactionCode.Credit : TransactionCode.Debit,
                    TransactionType.WagerSettlement,
                    Math.Abs(request.NetAmount),
                    reference,
                    request.Description ?? hold.Description,
                    caller);
                await db.SaveChangesAsync(token);
                hold.TransactionId = transaction.Id;
            }

            hold.Status           = LedgerOperationStatus.Settled;
            hold.SettledNetAmount = request.NetAmount;
            hold.ResolvedAt       = DateTime.UtcNow;
            await db.SaveChangesAsync(token);

            logger.LogInformation(
                "Ledger hold {Reference} settled by {Caller}: net {Net:F2} for customer {CustomerId}",
                reference, caller, request.NetAmount, hold.CustomerId);
            return Result<LedgerOperationResponse>.Success(ToResponse(hold, balance, isReplay: false));
        }, logger, ct);
    }

    public async Task<Result<LedgerOperationResponse>> ReleaseHoldAsync(
        string reference, string caller, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return Invalid("Reference is required.");

        return await BalanceWriteExecutor.ExecuteAsync(db, async token =>
        {
            var hold = await FindHoldAsync(reference, token);
            if (hold is null)
                return NotFound(reference);

            if (hold.Status == LedgerOperationStatus.Released)
                return Result<LedgerOperationResponse>.Success(ToResponse(hold, null, isReplay: true));
            if (hold.Status != LedgerOperationStatus.Held)
                return Result<LedgerOperationResponse>.Failure(
                    $"Hold '{reference}' is already {hold.Status}.", "INVALID_STATE");

            var balance = hold.Customer.Balance;
            ReleasePending(balance, hold.Amount);
            hold.Status     = LedgerOperationStatus.Released;
            hold.ResolvedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(token);

            logger.LogInformation("Ledger hold {Reference} released by {Caller} for customer {CustomerId}",
                reference, caller, hold.CustomerId);
            return Result<LedgerOperationResponse>.Success(ToResponse(hold, balance, isReplay: false));
        }, logger, ct);
    }

    // ── Immediate entries ───────────────────────────────────────────────────

    public Task<Result<LedgerOperationResponse>> PostDebitAsync(
        PostLedgerEntryRequest request, string caller, CancellationToken ct) =>
        CreateOperationAsync(request, LedgerOperationKind.Debit, request.Type, caller, ct);

    public Task<Result<LedgerOperationResponse>> PostCreditAsync(
        PostLedgerEntryRequest request, string caller, CancellationToken ct) =>
        CreateOperationAsync(request, LedgerOperationKind.Credit, request.Type, caller, ct);

    public async Task<Result<LedgerOperationResponse>> GetByReferenceAsync(string reference, CancellationToken ct)
    {
        var operation = await db.LedgerOperations.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Reference == reference, ct);
        return operation is null
            ? NotFound(reference)
            : Result<LedgerOperationResponse>.Success(ToResponse(operation, null, isReplay: false));
    }

    // ── Core ────────────────────────────────────────────────────────────────

    private async Task<Result<LedgerOperationResponse>> CreateOperationAsync(
        LedgerCustomerRequest request, LedgerOperationKind kind, TransactionType type, string caller, CancellationToken ct)
    {
        var validationError = Validate(request, type);
        if (validationError is not null)
            return Invalid(validationError);

        try
        {
            return await BalanceWriteExecutor.ExecuteAsync(db, async token =>
            {
                var existing = await db.LedgerOperations.AsNoTracking()
                    .FirstOrDefaultAsync(o => o.Reference == request.Reference, token);
                if (existing is not null)
                    return await ReplayAsync(existing, request, kind, token);

                var customer = await FindCustomerAsync(request, token);
                if (customer is null)
                    return Result<LedgerOperationResponse>.Failure("Customer not found.", "NOT_FOUND");

                var balance = customer.Balance;
                if (kind != LedgerOperationKind.Credit)
                {
                    if (!customer.IsActive || customer.Status != CustomerStatus.Active)
                        return Result<LedgerOperationResponse>.Failure(
                            "Customer account is not active.", "CUSTOMER_INACTIVE");
                    if (request.Amount > balance.AvailableCredit)
                        return Result<LedgerOperationResponse>.Failure(
                            $"Insufficient credit: available {balance.AvailableCredit:F2}, requested {request.Amount:F2}.",
                            "INSUFFICIENT_CREDIT");
                }

                var operation = new LedgerOperation
                {
                    Reference   = request.Reference,
                    CustomerId  = customer.Id,
                    Customer    = customer,
                    Kind        = kind,
                    Amount      = request.Amount,
                    Source      = Truncate(caller, 50),
                    Description = request.Description,
                    CreatedBy   = Truncate(caller, 100),
                    CreatedAt   = DateTime.UtcNow
                };

                if (kind == LedgerOperationKind.Hold)
                {
                    balance.PendingWagerBalance += request.Amount;
                    balance.PendingWagerCount++;
                    operation.Status = LedgerOperationStatus.Held;
                }
                else
                {
                    var transaction = AppendTransaction(
                        customer,
                        kind == LedgerOperationKind.Credit ? TransactionCode.Credit : TransactionCode.Debit,
                        type, request.Amount, request.Reference, request.Description, caller);
                    await db.SaveChangesAsync(token);
                    operation.TransactionId = transaction.Id;
                    operation.Status        = LedgerOperationStatus.Posted;
                    operation.ResolvedAt    = DateTime.UtcNow;
                }

                db.LedgerOperations.Add(operation);
                await db.SaveChangesAsync(token);

                logger.LogInformation(
                    "Ledger {Kind} {Reference} of {Amount:F2} for customer {CustomerId} by {Caller}; available now {Available:F2}",
                    kind, request.Reference, request.Amount, customer.Id, caller, balance.AvailableCredit);
                return Result<LedgerOperationResponse>.Success(ToResponse(operation, balance, isReplay: false));
            }, logger, ct);
        }
        catch (DbUpdateException ex) when (BalanceWriteExecutor.IsUniqueConstraintViolation(ex))
        {
            // Two requests with the same reference raced; the other one won. Answer as a replay.
            db.ChangeTracker.Clear();
            var winner = await db.LedgerOperations.AsNoTracking()
                .FirstOrDefaultAsync(o => o.Reference == request.Reference, ct);
            if (winner is null) throw;
            return await ReplayAsync(winner, request, kind, ct);
        }
    }

    /// <summary>
    /// A reference was already used. Same request → return the original result; different
    /// customer/kind/amount → the caller reused a key, which must never move money.
    /// </summary>
    private async Task<Result<LedgerOperationResponse>> ReplayAsync(
        LedgerOperation existing, LedgerCustomerRequest request, LedgerOperationKind kind, CancellationToken ct)
    {
        var customer = await FindCustomerAsync(request, ct);
        if (existing.Kind != kind || existing.Amount != request.Amount || customer?.Id != existing.CustomerId)
        {
            logger.LogWarning("Ledger reference {Reference} reused with a different request", request.Reference);
            return Result<LedgerOperationResponse>.Failure(
                $"Reference '{request.Reference}' was already used for a different operation.", "REFERENCE_CONFLICT");
        }
        return Result<LedgerOperationResponse>.Success(ToResponse(existing, null, isReplay: true));
    }

    internal static string? Validate(LedgerCustomerRequest request, TransactionType type)
    {
        if (string.IsNullOrWhiteSpace(request.Reference) || request.Reference.Length > MaxReferenceLength)
            return $"Reference is required (max {MaxReferenceLength} characters).";
        if ((request.CustomerId is null) == string.IsNullOrWhiteSpace(request.CustomerLoginName))
            return "Supply exactly one of CustomerId or CustomerLoginName.";
        if (request.CustomerId is <= 0)
            return "CustomerId must be positive.";
        if (request.Amount <= 0 || request.Amount > TransactionLimits.MaxAmount)
            return $"Amount must be greater than 0 and at most {TransactionLimits.MaxAmount:F2}.";
        if (decimal.Round(request.Amount, 2) != request.Amount)
            return "Amount cannot have more than 2 decimal places.";
        if (!Enum.IsDefined(type))
            return "Unknown transaction type.";
        if (request.Description is { Length: > 500 })
            return "Description is too long (max 500 characters).";
        return null;
    }

    private Task<Customer?> FindCustomerAsync(LedgerCustomerRequest request, CancellationToken ct)
    {
        var customers = db.Customers.Include(c => c.Balance);
        return request.CustomerId is { } id
            ? customers.FirstOrDefaultAsync(c => c.Id == id, ct)
            : customers.FirstOrDefaultAsync(c => c.LoginName == request.CustomerLoginName, ct);
    }

    private Task<LedgerOperation?> FindHoldAsync(string reference, CancellationToken ct) =>
        db.LedgerOperations
            .Include(o => o.Customer).ThenInclude(c => c.Balance)
            .FirstOrDefaultAsync(o => o.Reference == reference && o.Kind == LedgerOperationKind.Hold, ct);

    private static void ReleasePending(CustomerBalance balance, decimal amount)
    {
        balance.PendingWagerBalance = Math.Max(0, balance.PendingWagerBalance - amount);
        balance.PendingWagerCount   = Math.Max(0, balance.PendingWagerCount - 1);
    }

    private CustomerTransaction AppendTransaction(
        Customer customer, TransactionCode code, TransactionType type, decimal amount,
        string reference, string? description, string caller)
    {
        var balance       = customer.Balance;
        var balanceBefore = balance.CurrentBalance;
        balance.CurrentBalance += code == TransactionCode.Credit ? amount : -amount;

        var transaction = new CustomerTransaction
        {
            CustomerId      = customer.Id,
            AgentId         = customer.AgentId,
            Code            = code,
            Type            = type,
            Amount          = amount,
            BalanceBefore   = balanceBefore,
            BalanceAfter    = balance.CurrentBalance,
            Description     = description,
            Reference       = reference,
            EnteredBy       = Truncate(caller, 100),
            TransactionDate = DateTime.UtcNow
        };
        db.CustomerTransactions.Add(transaction);
        return transaction;
    }

    private static LedgerOperationResponse ToResponse(LedgerOperation o, CustomerBalance? balance, bool isReplay) => new()
    {
        Id               = o.Id,
        Reference        = o.Reference,
        CustomerId       = o.CustomerId,
        Kind             = o.Kind.ToString(),
        Status           = o.Status.ToString(),
        Amount           = o.Amount,
        SettledNetAmount = o.SettledNetAmount,
        TransactionId    = o.TransactionId,
        CreatedAt        = o.CreatedAt,
        ResolvedAt       = o.ResolvedAt,
        CurrentBalance   = balance?.CurrentBalance,
        AvailableCredit  = balance?.AvailableCredit,
        IsReplay         = isReplay
    };

    private static Result<LedgerOperationResponse> Invalid(string message) =>
        Result<LedgerOperationResponse>.Failure(message, "INVALID_REQUEST");

    private static Result<LedgerOperationResponse> NotFound(string reference) =>
        Result<LedgerOperationResponse>.Failure($"Ledger operation '{reference}' not found.", "NOT_FOUND");

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
