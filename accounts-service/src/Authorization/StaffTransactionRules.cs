using AccountsService.Entities;
using P = Cog.ServiceDefaults.Security.CogPermissions;

namespace AccountsService.Authorization;

/// <summary>
/// The permission a staff login needs to post a transaction. Money in or out by cash, wire, check
/// or bank transfer is a cashier's job (Accounts.Deposit / Accounts.Withdraw); anything else (free
/// play, credit adjustments, corrections, reversals, settlements) changes the account and needs
/// Accounts.Write, as legacy kept adjustments apart from "Enter Customer Transactions".
/// </summary>
public static class StaffTransactionRules
{
    private static readonly HashSet<TransactionType> MoneyMovements =
        [TransactionType.Cash, TransactionType.Wire, TransactionType.Check, TransactionType.BankTransfer];

    public static string RequiredPermission(TransactionCode code, TransactionType type) =>
        !MoneyMovements.Contains(type) ? P.AccountsWrite
        : code switch
        {
            TransactionCode.Credit => P.AccountsDeposit,
            TransactionCode.Debit  => P.AccountsWithdraw,
            _                      => P.AccountsWrite
        };
}
