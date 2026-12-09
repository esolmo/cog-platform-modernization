using AccountsService.Common;
using AccountsService.Data;
using AccountsService.Entities;
using AccountsService.Models.Requests;
using AccountsService.Models.Responses;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AccountsService.Services;

public interface ITransactionService
{
    Task<Result<TransactionResponse>> CreateTransactionAsync(CreateTransactionRequest request, CancellationToken ct);
    Task<BatchTransactionResponse> CreateBatchAsync(BatchCreateTransactionRequest request, CancellationToken ct);
    /// <summary>A customer's transactions, newest first, narrowed by <paramref name="filter"/>.</summary>
    Task<Result<PagedResult<TransactionResponse>>> GetTransactionsAsync(
        int customerId, TransactionListFilter filter, int page, int pageSize, CancellationToken ct);
    Task<Result<TransactionResponse>> GetTransactionByIdAsync(int transactionId, CancellationToken ct);

    /// <summary>
    /// The non-wager transactions of every player under <paramref name="agentId"/> and the agents
    /// below it, newest first (legacy Customer Transactions). NOT_FOUND for an unknown agent,
    /// INVALID_REQUEST for a bad period.
    /// </summary>
    Task<Result<AgentTransactionsResponse>> GetAgentTransactionsAsync(
        int agentId, AgentTransactionFilter filter, int page, int pageSize, CancellationToken ct);
    Task<Result<TransactionResponse>> VerifyTransactionAsync(int transactionId, string verifiedBy, CancellationToken ct);
}

public class TransactionService(AccountsDbContext db, ILogger<TransactionService> logger) : ITransactionService
{
    public Task<Result<TransactionResponse>> CreateTransactionAsync(
        CreateTransactionRequest request, CancellationToken ct)
    {
        var validationError = Validate(request);
        if (validationError is not null)
            return Task.FromResult(Result<TransactionResponse>.Failure(validationError, "INVALID_REQUEST"));

        return BalanceWriteExecutor.ExecuteAsync(db, token => CreateTransactionCoreAsync(request, token), logger, ct);
    }

    /// <summary>Returns an error message, or null when the request is acceptable.</summary>
    internal static string? Validate(CreateTransactionRequest request)
    {
        if (request.CustomerId <= 0)
            return "CustomerId must be positive.";
        if (request.Amount <= 0 || request.Amount > TransactionLimits.MaxAmount)
            return $"Amount must be greater than 0 and at most {TransactionLimits.MaxAmount:F2}.";
        if (decimal.Round(request.Amount, 2) != request.Amount)
            return "Amount cannot have more than 2 decimal places.";
        if (!Enum.IsDefined(request.Code))
            return "Unknown transaction code.";
        if (!Enum.IsDefined(request.Type))
            return "Unknown transaction type.";
        return null;
    }

    private async Task<Result<TransactionResponse>> CreateTransactionCoreAsync(
        CreateTransactionRequest request, CancellationToken ct)
    {
        var customer = await db.Customers
            .Include(c => c.Balance)
            .FirstOrDefaultAsync(c => c.Id == request.CustomerId, ct);

        if (customer is null)
            return Result<TransactionResponse>.Failure(
                $"Customer {request.CustomerId} not found.", "NOT_FOUND");

        if (!customer.IsActive)
            return Result<TransactionResponse>.Failure(
                "Cannot create transaction for inactive customer.", "CUSTOMER_INACTIVE");

        // Hard credit limit check for debits
        if (request.Code == TransactionCode.Debit && request.Amount > customer.Balance.AvailableCredit)
        {
            return Result<TransactionResponse>.Failure(
                $"Insufficient credit: available {customer.Balance.AvailableCredit:F2}, requested {request.Amount:F2}.",
                "INSUFFICIENT_CREDIT");
        }

        var balanceBefore = customer.Balance.CurrentBalance;
        var balanceAfter  = request.Code == TransactionCode.Credit
            ? balanceBefore + request.Amount
            : balanceBefore - request.Amount;

        customer.Balance.CurrentBalance = balanceAfter;

        var transaction = new CustomerTransaction
        {
            CustomerId      = request.CustomerId,
            AgentId         = customer.AgentId,
            Code            = request.Code,
            Type            = request.Type,
            Amount          = request.Amount,
            BalanceBefore   = balanceBefore,
            BalanceAfter    = balanceAfter,
            Description     = request.Description,
            Reference       = request.Reference,
            PaymentMethod   = request.PaymentMethod,
            EnteredBy       = request.EnteredBy,
            ValueDate       = request.ValueDate,
            TransactionDate = DateTime.UtcNow
        };

        db.CustomerTransactions.Add(transaction);
        await db.SaveChangesAsync(ct);   // DbUpdateConcurrencyException → executor retries

        logger.LogInformation(
            "Transaction {Code} {Amount:F2} for customer {CustomerId} by {EnteredBy}. Balance: {Before:F2} -> {After:F2}",
            request.Code, request.Amount, request.CustomerId, request.EnteredBy, balanceBefore, balanceAfter);

        return Result<TransactionResponse>.Success(MapToResponse(transaction));
    }

    public async Task<BatchTransactionResponse> CreateBatchAsync(
        BatchCreateTransactionRequest request, CancellationToken ct)
    {
        var results = new List<BatchTransactionLineResult>(request.Transactions.Count);
        int succeeded = 0, failed = 0;

        for (int i = 0; i < request.Transactions.Count; i++)
        {
            var lineResult = await CreateTransactionAsync(request.Transactions[i], ct);
            if (lineResult.IsSuccess)
            {
                succeeded++;
                results.Add(new BatchTransactionLineResult
                {
                    Index       = i,
                    IsSuccess   = true,
                    Transaction = lineResult.Value
                });
            }
            else
            {
                failed++;
                results.Add(new BatchTransactionLineResult
                {
                    Index     = i,
                    IsSuccess = false,
                    Error     = lineResult.Error,
                    ErrorCode = lineResult.ErrorCode
                });

                if (request.StopOnFirstError)
                    break;
            }
        }

        logger.LogInformation(
            "Batch transaction: {Succeeded} succeeded, {Failed} failed of {Total} requested",
            succeeded, failed, request.Transactions.Count);

        return new BatchTransactionResponse
        {
            TotalRequested = request.Transactions.Count,
            Succeeded      = succeeded,
            Failed         = failed,
            Results        = results
        };
    }

    public async Task<Result<PagedResult<TransactionResponse>>> GetTransactionsAsync(
        int customerId, TransactionListFilter filter, int page, int pageSize, CancellationToken ct)
    {
        if (filter.Problem is { } problem)
            return Result<PagedResult<TransactionResponse>>.Failure(problem, "INVALID_REQUEST");

        var paging = Cog.ServiceDefaults.Http.PageRequest.Normalize(page, pageSize);
        page = paging.Page; pageSize = paging.PageSize;

        var filtered = db.CustomerTransactions
            .AsNoTracking()
            .Where(t => t.CustomerId == customerId);
        if (filter.From is { } from)
        {
            var fromUtc = from.UtcDateTime;
            filtered = filtered.Where(t => t.TransactionDate >= fromUtc);
        }
        if (filter.To is { } to)
        {
            var toUtc = to.UtcDateTime;
            filtered = filtered.Where(t => t.TransactionDate < toUtc);
        }
        if (filter.ExcludeWagers)
            filtered = filtered.Where(t => t.Type != TransactionListFilter.WagerType);

        var query = filtered
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id);

        var total = await query.CountAsync(ct);
        var items = await query
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .ToListAsync(ct);

        return Result<PagedResult<TransactionResponse>>.Success(new PagedResult<TransactionResponse>
        {
            Items      = items.Select(MapToResponse).ToList(),
            TotalCount = total,
            Page       = page,
            PageSize   = pageSize
        });
    }

    public async Task<Result<TransactionResponse>> GetTransactionByIdAsync(
        int transactionId, CancellationToken ct)
    {
        var transaction = await db.CustomerTransactions
            .FirstOrDefaultAsync(t => t.Id == transactionId, ct);

        if (transaction is null)
            return Result<TransactionResponse>.Failure(
                $"Transaction {transactionId} not found.", "NOT_FOUND");

        return Result<TransactionResponse>.Success(MapToResponse(transaction));
    }

    public async Task<Result<TransactionResponse>> VerifyTransactionAsync(
        int transactionId, string verifiedBy, CancellationToken ct)
    {
        var transaction = await db.CustomerTransactions
            .FirstOrDefaultAsync(t => t.Id == transactionId, ct);

        if (transaction is null)
            return Result<TransactionResponse>.Failure(
                $"Transaction {transactionId} not found.", "NOT_FOUND");

        if (transaction.IsVerified)
            return Result<TransactionResponse>.Failure(
                "Transaction is already verified.", "ALREADY_VERIFIED");

        transaction.IsVerified  = true;
        transaction.VerifiedAt  = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        logger.LogInformation("Transaction {Id} verified by {VerifiedBy}", transactionId, verifiedBy);

        return Result<TransactionResponse>.Success(MapToResponse(transaction));
    }

    public async Task<Result<AgentTransactionsResponse>> GetAgentTransactionsAsync(
        int agentId, AgentTransactionFilter filter, int page, int pageSize, CancellationToken ct)
    {
        if (filter.Problem is { } problem)
            return Result<AgentTransactionsResponse>.Failure(problem, "INVALID_REQUEST");

        var edges = await db.Agents.AsNoTracking().Select(a => new AgentEdge(a.Id, a.ParentAgentId)).ToListAsync(ct);
        if (!edges.Any(e => e.Id == agentId))
            return Result<AgentTransactionsResponse>.Failure($"Agent {agentId} not found.", "NOT_FOUND");
        var agentIds = AgentTree.Subtree(edges, agentId).ToList();

        var paging = Cog.ServiceDefaults.Http.PageRequest.Normalize(page, pageSize);
        var fromUtc = filter.From.UtcDateTime;
        var toUtc = filter.To.UtcDateTime;
        // The player's agent now, as the legacy report joins Customer to Agent.
        var matching = db.CustomerTransactions.AsNoTracking()
            .Where(t => agentIds.Contains(t.Customer.AgentId)
                        && t.TransactionDate >= fromUtc && t.TransactionDate < toUtc
                        && t.Type != TransactionType.WagerSettlement);
        if (filter.CustomerId is { } customerId)
            matching = matching.Where(t => t.CustomerId == customerId);
        if (filter.Categories is { Count: > 0 } categories)
            matching = matching.Where(InCategories(categories));

        var total = await matching.CountAsync(ct);
        var credits = await matching.Where(t => t.Code == TransactionCode.Credit).SumAsync(t => t.Amount, ct);
        var debits = await matching.Where(t => t.Code == TransactionCode.Debit).SumAsync(t => t.Amount, ct);
        var rows = await matching
            .OrderByDescending(t => t.TransactionDate).ThenByDescending(t => t.Id)
            .Skip(paging.Skip).Take(paging.PageSize)
            .Select(t => new { Transaction = t, t.Customer.LoginName, t.Customer.AgentId, AgentLoginName = t.Customer.Agent.LoginName })
            .ToListAsync(ct);

        logger.LogInformation("Customer transactions for agent {AgentId} ({Agents} agents), {From:o} to {To:o}: {Total} found",
            agentId, agentIds.Count, filter.From, filter.To, total);
        return Result<AgentTransactionsResponse>.Success(new AgentTransactionsResponse
        {
            Items = rows.Select(r =>
            {
                var item = new AgentTransactionResponse
                {
                    CustomerLoginName = r.LoginName,
                    AgentId = r.AgentId,
                    AgentLoginName = r.AgentLoginName,
                    Category = AgentTransactionFilter.CategoryOf(r.Transaction.Code, r.Transaction.Type)!.Value.ToString(),
                };
                Fill(item, r.Transaction);
                return item;
            }).ToList(),
            TotalCount = total,
            Page = paging.Page,
            PageSize = paging.PageSize,
            TotalCredits = credits,
            TotalDebits = debits,
        });
    }

    /// <summary>The transactions in any of <paramref name="categories"/>, as one SQL condition.</summary>
    private static System.Linq.Expressions.Expression<Func<CustomerTransaction, bool>> InCategories(
        IReadOnlyCollection<TransactionCategory> categories)
    {
        var money = AgentTransactionFilter.MoneyTypes;
        var adjustments = AgentTransactionFilter.AdjustmentTypes;
        var deposits = categories.Contains(TransactionCategory.Deposit);
        var withdrawals = categories.Contains(TransactionCategory.Withdrawal);
        var freePlay = categories.Contains(TransactionCategory.FreePlay);
        var adjusting = categories.Contains(TransactionCategory.Adjustment);
        return t => (deposits && t.Code == TransactionCode.Credit && money.Contains(t.Type))
                    || (withdrawals && t.Code == TransactionCode.Debit && money.Contains(t.Type))
                    || (freePlay && t.Type == TransactionType.FreePlay)
                    || (adjusting && adjustments.Contains(t.Type));
    }

    private static TransactionResponse MapToResponse(CustomerTransaction t) => Fill(new TransactionResponse(), t);

    private static T Fill<T>(T response, CustomerTransaction t) where T : TransactionResponse
    {
        response.Id              = t.Id;
        response.CustomerId      = t.CustomerId;
        response.Code            = t.Code.ToString();
        response.Type            = t.Type.ToString();
        response.Amount          = t.Amount;
        response.BalanceBefore   = t.BalanceBefore;
        response.BalanceAfter    = t.BalanceAfter;
        response.Description     = t.Description;
        response.Reference       = t.Reference;
        response.EnteredBy       = t.EnteredBy;
        response.IsVerified      = t.IsVerified;
        response.TransactionDate = t.TransactionDate;
        response.ValueDate       = t.ValueDate;
        return response;
    }

}
