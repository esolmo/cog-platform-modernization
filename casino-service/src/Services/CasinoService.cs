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
/// Every money movement is idempotent by a reference built from the local CasinoTransaction id.
/// Once a transfer is recorded it runs to the end even if the caller goes away. A transfer whose
/// outcome is unknown (the vendor never answered the final step, or the last ledger step failed)
/// stays <c>Pending</c> for reconciliation and is logged as an error; it is never reversed blindly
/// and failures are never silently swallowed.
/// </summary>
public class CasinoService(
    CasinoDbContext db,
    ILiveDealerClient liveDealerClient,
    IAccountsLedgerClient ledger,
    IAccountsBalanceClient balances,
    IOptions<CasinoOptions> options,
    ILogger<CasinoService> logger) : ICasinoService
{
    private const string VendorErrorCode = "VENDOR_ERROR";
    private const string VendorErrorDescription = "Live Dealer refused the request.";

    private readonly CasinoOptions _opts = options.Value;

    public async Task<Result<CasinoPlayerResponse>> RegisterPlayerAsync(
        string customerId, RegisterPlayerRequest request, CancellationToken ct = default)
    {
        if (await GetPlayerAsync(customerId, ct) is not null)
            return AlreadyRegistered();

        var result = await liveDealerClient.AddPlayerAsync(
            customerId, request.Nickname, _opts.DefaultCountryCode,
            request.IpAddress, _opts.CustomerSource, ct);

        if (!result.Success)
        {
            logger.LogWarning("[Casino] AddPlayer failed for {CustomerId}: {Code} — {Desc}",
                customerId, result.ErrorCode, result.ErrorDescription);
            return VendorFailure<CasinoPlayerResponse>(result.ErrorCode, result.ErrorDescription);
        }

        var player = new CasinoPlayer
        {
            CustomerId       = customerId,
            Nickname         = string.IsNullOrWhiteSpace(result.Nickname) ? request.Nickname : result.Nickname,
            ExternalPlayerId = result.ExternalPlayerId ?? string.Empty,
            CasinoId         = _opts.CasinoId
        };

        db.CasinoPlayers.Add(player);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two registrations raced and the other one stored the player first; anything else is a real error.
            if (!await RegisteredMeanwhileAsync(customerId)) throw;
            return AlreadyRegistered();
        }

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
            return NotRegistered<CasinoSessionResponse>();

        var loginResult = await liveDealerClient.LoginAsync(customerId, player.Nickname, ipAddress, ct);
        if (!loginResult.Success)
            return VendorFailure<CasinoSessionResponse>(loginResult.ErrorCode, loginResult.ErrorDescription);

        var lobbyUrl = $"{_opts.LobbyBaseUrl}?ticket={Uri.EscapeDataString(loginResult.Ticket ?? string.Empty)}";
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
            return NotRegistered<CasinoBalanceResponse>();

        var available = await balances.GetAvailableCreditAsync(int.Parse(customerId), ct);
        if (available is null)
            return Result<CasinoBalanceResponse>.Failure("Account balance is unavailable right now.", "ACCOUNTS_UNAVAILABLE");

        var casinoResult = await liveDealerClient.GetBalanceAsync(customerId, player.Nickname, ct);
        if (!casinoResult.Success)
            return VendorFailure<CasinoBalanceResponse>(casinoResult.ErrorCode, casinoResult.ErrorDescription);

        return Result<CasinoBalanceResponse>.Success(
            new CasinoBalanceResponse(available.Value, casinoResult.Balance, casinoResult.BonusBalance));
    }

    public async Task<Result<TransferResponse>> DepositAsync(
        string customerId, TransferFundsRequest request, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return NotRegistered<TransferResponse>();

        // From here on the transfer runs to the end: a caller that goes away must not leave money half-moved.
        var tx = await StartTransactionAsync(player, CasinoTransactionType.Deposit, request.Amount, ct);
        var reference = $"casino:deposit:{tx.Id}";
        var customer = LedgerCustomer.ById(int.Parse(customerId));

        // 1) Take the money from the customer's account (accounts-service checks credit).
        var debit = await ledger.DebitAsync(reference, customer, request.Amount,
            LedgerEntryType.CasinoAdjustment, $"Casino chip buy #{tx.DocumentNumber}", CancellationToken.None);
        if (!debit.IsSuccess)
        {
            await MarkAsync(tx, CasinoTransactionStatus.RolledBack);
            return debit.Outcome switch
            {
                LedgerOutcome.InsufficientCredit => Result<TransferResponse>.Failure("Insufficient funds", "INSUFFICIENT_FUNDS"),
                LedgerOutcome.Unavailable        => Result<TransferResponse>.Failure("Accounts are unavailable; please retry.", "ACCOUNTS_UNAVAILABLE"),
                _                                => Result<TransferResponse>.Failure(debit.Error ?? "Deposit refused.", "LEDGER_REJECTED")
            };
        }

        // 2) Buy the chips at the vendor; if the vendor refuses, give the money back.
        var vendor = await TransferAtVendorAsync(customerId, "BUY", tx, includeConfirmation: true);
        if (vendor.Outcome == VendorOutcome.Unknown)
            return await LeavePendingAsync(tx, reference, vendor,
                "Your chip purchase is still being confirmed; support will complete or reverse it.");

        if (vendor.Outcome == VendorOutcome.Refused)
        {
            var refund = await ledger.CreditAsync($"{reference}:refund", customer, request.Amount,
                LedgerEntryType.CasinoAdjustment, $"Casino chip buy #{tx.DocumentNumber} reversed", CancellationToken.None);
            if (refund.IsSuccess)
            {
                await MarkAsync(tx, CasinoTransactionStatus.RolledBack);
            }
            else
            {
                logger.LogError("[Casino] RECONCILE: deposit {Reference} debited {Amount:F2} but the vendor refused and the refund failed ({Outcome}); transaction {TxId} left Pending",
                    reference, request.Amount, refund.Outcome, tx.Id);
            }
            return Result<TransferResponse>.Failure(vendor.Description, vendor.Code);
        }

        await CompleteAsync(tx, vendor);
        var casinoBalance = await CasinoBalanceAfterTransferAsync(customerId, player.Nickname);

        logger.LogInformation("[Casino] Deposit {Amount:F2} for {CustomerId}, doc={Doc}", request.Amount, customerId, tx.DocumentNumber);
        return Result<TransferResponse>.Success(
            new TransferResponse(true, debit.AvailableCredit ?? 0m, casinoBalance));
    }

    public async Task<Result<TransferResponse>> WithdrawAsync(
        string customerId, TransferFundsRequest request, CancellationToken ct = default)
    {
        var player = await GetPlayerAsync(customerId, ct);
        if (player is null)
            return NotRegistered<TransferResponse>();

        // From here on the transfer runs to the end: a caller that goes away must not leave money half-moved.
        var tx = await StartTransactionAsync(player, CasinoTransactionType.Withdrawal, request.Amount, ct);
        var reference = $"casino:withdrawal:{tx.Id}";

        // 1) Sell the chips at the vendor.
        var vendor = await TransferAtVendorAsync(customerId, "SALE", tx, includeConfirmation: false);
        if (vendor.Outcome == VendorOutcome.Unknown)
            return await LeavePendingAsync(tx, reference, vendor,
                "Your chip sale is still being confirmed; support will credit your account once it is.");

        if (vendor.Outcome == VendorOutcome.Refused)
        {
            await MarkAsync(tx, CasinoTransactionStatus.RolledBack);
            return Result<TransferResponse>.Failure(vendor.Description, vendor.Code);
        }

        // 2) Credit the customer. The vendor already paid out, so a failure here must be
        //    reconciled: the transaction stays Pending and the credit can be re-sent (same reference).
        tx.TransferReference = vendor.TransferReference;
        tx.RemoteReference   = vendor.RemoteReference;
        await db.SaveChangesAsync(CancellationToken.None);

        var credit = await ledger.CreditAsync(reference, LedgerCustomer.ById(int.Parse(customerId)), request.Amount,
            LedgerEntryType.CasinoAdjustment, $"Casino chip sale #{tx.DocumentNumber}", CancellationToken.None);
        if (!credit.IsSuccess)
        {
            logger.LogError("[Casino] RECONCILE: withdrawal {Reference} of {Amount:F2} sold at the vendor but the account credit failed ({Outcome}); transaction {TxId} left Pending",
                reference, request.Amount, credit.Outcome, tx.Id);
            return Result<TransferResponse>.Failure(
                "Your chips were cashed out; the account credit is delayed and will be completed by support.", "SETTLEMENT_PENDING");
        }

        await CompleteAsync(tx, vendor);
        var casinoBalance = await CasinoBalanceAfterTransferAsync(customerId, player.Nickname);

        logger.LogInformation("[Casino] Withdraw {Amount:F2} for {CustomerId}, doc={Doc}", request.Amount, customerId, tx.DocumentNumber);
        return Result<TransferResponse>.Success(
            new TransferResponse(true, credit.AvailableCredit ?? 0m, casinoBalance));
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
        await db.SaveChangesAsync(CancellationToken.None);
        return tx;
    }

    private enum VendorOutcome { Done, Refused, Unknown }

    private sealed record VendorTransfer(
        VendorOutcome Outcome, string TransferReference, string RemoteReference, string Code, string Description);

    /// <summary>
    /// Init then confirm at the vendor. Init only prepares the transfer, so any failure there means
    /// nothing moved. The confirm step moves the chips: no answer to it leaves the outcome unknown.
    /// </summary>
    private async Task<VendorTransfer> TransferAtVendorAsync(
        string customerId, string kind, CasinoTransaction tx, bool includeConfirmation)
    {
        var description = kind == "BUY" ? "chip buy" : "chip sale";
        var init = await liveDealerClient.InitTransferAsync(
            customerId, tx.Amount, kind, tx.DocumentNumber, description, CancellationToken.None);
        if (!init.Success)
            return new(VendorOutcome.Refused, string.Empty, string.Empty,
                init.ErrorCode ?? VendorErrorCode, init.ErrorDescription ?? VendorErrorDescription);

        var transferReference = init.TransferReference ?? string.Empty;
        var remoteReference   = init.RemoteReference ?? string.Empty;
        var confirm = await liveDealerClient.ConfirmTransferAsync(
            customerId, kind, transferReference, remoteReference, includeConfirmation, CancellationToken.None);
        if (!confirm.Success)
            return new(confirm.ErrorCode == LiveDealerErrorCodes.NoResponse ? VendorOutcome.Unknown : VendorOutcome.Refused,
                transferReference, remoteReference,
                confirm.ErrorCode ?? VendorErrorCode, confirm.ErrorDescription ?? VendorErrorDescription);

        return new(VendorOutcome.Done,
            confirm.TransferReference ?? transferReference, confirm.RemoteReference ?? remoteReference,
            string.Empty, string.Empty);
    }

    private async Task<Result<TransferResponse>> LeavePendingAsync(
        CasinoTransaction tx, string reference, VendorTransfer vendor, string message)
    {
        tx.TransferReference = vendor.TransferReference;
        tx.RemoteReference   = vendor.RemoteReference;
        await db.SaveChangesAsync(CancellationToken.None);

        logger.LogError("[Casino] RECONCILE: {Reference} of {Amount:F2} got no answer from the vendor's final step (transfer {TransferReference}); transaction {TxId} left Pending",
            reference, tx.Amount, vendor.TransferReference, tx.Id);
        return Result<TransferResponse>.Failure(message, "TRANSFER_PENDING");
    }

    private async Task<decimal> CasinoBalanceAfterTransferAsync(string customerId, string nickname)
    {
        var balance = await liveDealerClient.GetBalanceAsync(customerId, nickname, CancellationToken.None);
        if (!balance.Success)
            logger.LogWarning("[Casino] The transfer for {CustomerId} completed but its casino balance could not be read: {Code}",
                customerId, balance.ErrorCode);
        return balance.Balance;
    }

    private async Task CompleteAsync(CasinoTransaction tx, VendorTransfer vendor)
    {
        tx.TransferReference = vendor.TransferReference;
        tx.RemoteReference   = vendor.RemoteReference;
        tx.Status            = CasinoTransactionStatus.Completed;
        tx.CompletedAt       = DateTime.UtcNow;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task MarkAsync(CasinoTransaction tx, CasinoTransactionStatus status)
    {
        tx.Status = status;
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task<bool> RegisteredMeanwhileAsync(string customerId)
    {
        db.ChangeTracker.Clear();
        return await GetPlayerAsync(customerId, CancellationToken.None) is not null;
    }

    private Task<CasinoPlayer?> GetPlayerAsync(string customerId, CancellationToken ct) =>
        db.CasinoPlayers.FirstOrDefaultAsync(
            p => p.CustomerId == customerId && p.CasinoId == _opts.CasinoId, ct);

    private static Result<CasinoPlayerResponse> AlreadyRegistered() =>
        Result<CasinoPlayerResponse>.Failure("Player already registered", "ALREADY_REGISTERED");

    private static Result<T> NotRegistered<T>() =>
        Result<T>.Failure("Player not registered", "NOT_REGISTERED");

    private static Result<T> VendorFailure<T>(string? code, string? description) =>
        Result<T>.Failure(description ?? VendorErrorDescription, code ?? VendorErrorCode);
}
