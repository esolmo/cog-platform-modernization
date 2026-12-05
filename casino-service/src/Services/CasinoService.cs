using Cog.Domain.Common;
using CasinoService.Configuration;
using CasinoService.Data;
using CasinoService.Entities;
using CasinoService.Models.Requests;
using CasinoService.Models.Responses;
using Cog.ServiceDefaults.Ledger;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CasinoService.Services;

/// <summary>
/// Live Dealer integration. Customer money lives in accounts-service; chips live at the vendor.
/// <list type="bullet">
///   <item>Deposit (chip BUY): debit the customer in accounts first (credit-checked), then buy at
///         the vendor; if the vendor refuses, the debit is reversed with a compensating credit.</item>
///   <item>Withdrawal (chip SALE): sell at the vendor first, then credit the customer.</item>
/// </list>
/// Every money movement is idempotent by a reference built from the local CasinoTransaction id,
/// and a transfer whose last step failed stays <c>Pending</c> for reconciliation (it is logged as
/// an error); failures are never silently swallowed.
/// </summary>
public class CasinoService(
    CasinoDbContext db,
    ILiveDealerClient liveDealerClient,
    IAccountsLedgerClient ledger,
    IAccountsBalanceClient balances,
    IOptions<CasinoOptions> options,
    ILogger<CasinoService> logger) : ICasinoService
{
    private readonly CasinoOptions _opts = options.Value;

    public async Task<Result<CasinoPlayerResponse>> RegisterPlayerAsync(
        string customerId, RegisterPlayerRequest request, CancellationToken ct = default)
    {
        var existing = await db.CasinoPlayers
            .FirstOrDefaultAsync(p => p.CustomerId == customerId && p.CasinoId == _opts.CasinoId, ct);

        if (existing is not null)
            return Result<CasinoPlayerResponse>.Failure("Player already registered", "ALREADY_REGISTERED");

        var result = await liveDealerClient.AddPlayerAsync(
            customerId, request.Nickname, _opts.DefaultCountryCode,
            request.IpAddress, _opts.CustomerSource, ct);

        if (!result.Success)
        {
            logger.LogWarning("[Casino] AddPlayer failed for {CustomerId}: {Code} — {Desc}",
                customerId, result.ErrorCode, result.ErrorDescription);
            return Result<CasinoPlayerResponse>.Failure(result.ErrorDescription!, result.ErrorCode!);
        }

        var player = new CasinoPlayer
        {
            CustomerId       = customerId,
            Nickname         = result.Nickname ?? request.Nickname,
            ExternalPlayerId = result.ExternalPlayerId ?? string.Empty,
            CasinoId         = _opts.CasinoId
        };

        db.CasinoPlayers.Add(player);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("[Casino] Player registered: customerId={Id}, external={Ext}",
            customerId, player.ExternalPlayerId);

        return Result<CasinoPlayerResponse>.Success(
            new CasinoPlayerResponse(player.CustomerId, player.Nickname, player.ExternalPlayerId, player.RegisteredAt));
    }

    public async Task<Result<CasinoSessionResponse>> GetSessionAsync(
        string customerId, string ipAddress, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return Result<CasinoSessionResponse>.Failure("Player not registered", "NOT_REGISTERED");

        var loginResult = await liveDealerClient.LoginAsync(customerId, player.Nickname, ipAddress, ct);
        if (!loginResult.Success)
            return Result<CasinoSessionResponse>.Failure(loginResult.ErrorDescription!, loginResult.ErrorCode!);

        var lobbyUrl = $"{_opts.LobbyBaseUrl}?ticket={loginResult.Ticket}";
        return Result<CasinoSessionResponse>.Success(new CasinoSessionResponse(
            CustomerId:    customerId,
            Nickname:      player.Nickname,
            LobbyUrl:      lobbyUrl,
            CasinoBalance: loginResult.Balance,
            BonusBalance:  loginResult.BonusBalance,
            Playthrough:   loginResult.Playthrough));
    }

    public async Task<Result<CasinoBalanceResponse>> GetBalanceAsync(
        string customerId, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return Result<CasinoBalanceResponse>.Failure("Player not registered", "NOT_REGISTERED");

        var available = await balances.GetAvailableCreditAsync(int.Parse(customerId), ct);
        if (available is null)
            return Result<CasinoBalanceResponse>.Failure("Account balance is unavailable right now.", "ACCOUNTS_UNAVAILABLE");

        var casinoResult = await liveDealerClient.GetBalanceAsync(customerId, player.Nickname, ct);
        if (!casinoResult.Success)
            return Result<CasinoBalanceResponse>.Failure(casinoResult.ErrorDescription!, casinoResult.ErrorCode!);

        return Result<CasinoBalanceResponse>.Success(
            new CasinoBalanceResponse(available.Value, casinoResult.Balance, casinoResult.BonusBalance));
    }

    public async Task<Result<TransferResponse>> DepositAsync(
        string customerId, TransferFundsRequest request, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return Result<TransferResponse>.Failure("Player not registered", "NOT_REGISTERED");

        var tx = await StartTransactionAsync(player, CasinoTransactionType.Deposit, request.Amount, ct);
        var reference = $"casino:deposit:{tx.Id}";
        var customer = LedgerCustomer.ById(int.Parse(customerId));

        // 1) Take the money from the customer's account (accounts-service checks credit).
        var debit = await ledger.DebitAsync(reference, customer, request.Amount,
            LedgerEntryType.CasinoAdjustment, $"Casino chip buy #{tx.DocumentNumber}", ct);
        if (!debit.IsSuccess)
        {
            await MarkAsync(tx, CasinoTransactionStatus.RolledBack, ct);
            return debit.Outcome switch
            {
                LedgerOutcome.InsufficientCredit => Result<TransferResponse>.Failure("Insufficient funds", "INSUFFICIENT_FUNDS"),
                LedgerOutcome.Unavailable        => Result<TransferResponse>.Failure("Accounts are unavailable; please retry.", "ACCOUNTS_UNAVAILABLE"),
                _                                => Result<TransferResponse>.Failure(debit.Error ?? "Deposit refused.", "LEDGER_REJECTED")
            };
        }

        // 2) Buy the chips at the vendor; on failure give the money back.
        var vendor = await TransferAtVendorAsync(customerId, "BUY", tx, includeConfirmation: true, ct);
        if (vendor.Error is not null)
        {
            var refund = await ledger.CreditAsync($"{reference}:refund", customer, request.Amount,
                LedgerEntryType.CasinoAdjustment, $"Casino chip buy #{tx.DocumentNumber} reversed", CancellationToken.None);
            if (refund.IsSuccess)
            {
                await MarkAsync(tx, CasinoTransactionStatus.RolledBack, ct);
            }
            else
            {
                logger.LogError("[Casino] RECONCILE: deposit {Reference} debited {Amount:F2} but the vendor refused and the refund failed ({Outcome}); transaction {TxId} left Pending",
                    reference, request.Amount, refund.Outcome, tx.Id);
            }
            return Result<TransferResponse>.Failure(vendor.Error.Value.Description, vendor.Error.Value.Code);
        }

        await CompleteAsync(tx, vendor.TransferReference!, vendor.RemoteReference!, ct);
        var casinoBalance = await liveDealerClient.GetBalanceAsync(customerId, player.Nickname, ct);

        logger.LogInformation("[Casino] Deposit {Amount:F2} for {CustomerId}, doc={Doc}", request.Amount, customerId, tx.DocumentNumber);
        return Result<TransferResponse>.Success(
            new TransferResponse(true, debit.AvailableCredit ?? 0m, casinoBalance.Balance));
    }

    public async Task<Result<TransferResponse>> WithdrawAsync(
        string customerId, TransferFundsRequest request, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return Result<TransferResponse>.Failure("Player not registered", "NOT_REGISTERED");

        var tx = await StartTransactionAsync(player, CasinoTransactionType.Withdrawal, request.Amount, ct);
        var reference = $"casino:withdrawal:{tx.Id}";

        // 1) Sell the chips at the vendor.
        var vendor = await TransferAtVendorAsync(customerId, "SALE", tx, includeConfirmation: false, ct);
        if (vendor.Error is not null)
        {
            await MarkAsync(tx, CasinoTransactionStatus.RolledBack, ct);
            return Result<TransferResponse>.Failure(vendor.Error.Value.Description, vendor.Error.Value.Code);
        }

        // 2) Credit the customer. The vendor already paid out, so a failure here must be
        //    reconciled: the transaction stays Pending and the credit can be re-sent (same reference).
        tx.TransferReference = vendor.TransferReference!;
        tx.RemoteReference   = vendor.RemoteReference!;
        await db.SaveChangesAsync(ct);

        var credit = await ledger.CreditAsync(reference, LedgerCustomer.ById(int.Parse(customerId)), request.Amount,
            LedgerEntryType.CasinoAdjustment, $"Casino chip sale #{tx.DocumentNumber}", ct);
        if (!credit.IsSuccess)
        {
            logger.LogError("[Casino] RECONCILE: withdrawal {Reference} of {Amount:F2} sold at the vendor but the account credit failed ({Outcome}); transaction {TxId} left Pending",
                reference, request.Amount, credit.Outcome, tx.Id);
            return Result<TransferResponse>.Failure(
                "Your chips were cashed out; the account credit is delayed and will be completed by support.", "SETTLEMENT_PENDING");
        }

        await CompleteAsync(tx, vendor.TransferReference!, vendor.RemoteReference!, ct);
        var casinoBalance = await liveDealerClient.GetBalanceAsync(customerId, player.Nickname, ct);

        logger.LogInformation("[Casino] Withdraw {Amount:F2} for {CustomerId}, doc={Doc}", request.Amount, customerId, tx.DocumentNumber);
        return Result<TransferResponse>.Success(
            new TransferResponse(true, credit.AvailableCredit ?? 0m, casinoBalance.Balance));
    }

    /// <summary>Records the transfer as Pending; its id doubles as the vendor document number.</summary>
    private async Task<CasinoTransaction> StartTransactionAsync(
        CasinoPlayer player, CasinoTransactionType type, decimal amount, CancellationToken ct)
    {
        var tx = new CasinoTransaction
        {
            CasinoPlayerId  = player.Id,
            TransactionType = type,
            Amount          = amount,
            Status          = CasinoTransactionStatus.Pending
        };
        db.CasinoTransactions.Add(tx);
        await db.SaveChangesAsync(ct);
        tx.DocumentNumber = tx.Id;
        await db.SaveChangesAsync(ct);
        return tx;
    }

    private async Task<(string? TransferReference, string? RemoteReference, (string Code, string Description)? Error)>
        TransferAtVendorAsync(string customerId, string kind, CasinoTransaction tx, bool includeConfirmation, CancellationToken ct)
    {
        var description = kind == "BUY" ? "chip buy" : "chip sale";
        var init = await liveDealerClient.InitTransferAsync(customerId, tx.Amount, kind, tx.DocumentNumber, description, ct);
        if (!init.Success)
            return (null, null, (init.ErrorCode ?? "VENDOR_ERROR", init.ErrorDescription ?? "Live Dealer refused the transfer."));

        var confirm = await liveDealerClient.ConfirmTransferAsync(
            customerId, kind, init.TransferReference!, init.RemoteReference!, includeConfirmation, ct);
        if (!confirm.Success)
            return (null, null, (confirm.ErrorCode ?? "VENDOR_ERROR", confirm.ErrorDescription ?? "Live Dealer refused the transfer."));

        return (confirm.TransferReference, confirm.RemoteReference, null);
    }

    private async Task CompleteAsync(CasinoTransaction tx, string transferReference, string remoteReference, CancellationToken ct)
    {
        tx.TransferReference = transferReference;
        tx.RemoteReference   = remoteReference;
        tx.Status            = CasinoTransactionStatus.Completed;
        tx.CompletedAt       = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task MarkAsync(CasinoTransaction tx, CasinoTransactionStatus status, CancellationToken _)
    {
        tx.Status = status;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private Task<CasinoPlayer?> GetPlayerAsync(string customerId, CancellationToken ct) =>
        db.CasinoPlayers.FirstOrDefaultAsync(
            p => p.CustomerId == customerId && p.CasinoId == _opts.CasinoId, ct);
}
