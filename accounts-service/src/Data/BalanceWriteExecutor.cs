using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AccountsService.Data;

/// <summary>
/// Runs a unit of work that changes customer balances: inside the SQL retry strategy, in a
/// database transaction, and retried when another writer changed the same balance first
/// (<see cref="DbUpdateConcurrencyException"/> raised by the <c>CustomerBalance.Version</c>
/// concurrency token). Every attempt starts from a clean change tracker so it re-reads the
/// current balance.
/// </summary>
public static class BalanceWriteExecutor
{
    public const int MaxConcurrencyRetries = 10;

    public static Task<T> ExecuteAsync<T>(
        AccountsDbContext db, Func<CancellationToken, Task<T>> work, ILogger logger, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            for (var attempt = 1; ; attempt++)
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                try
                {
                    var result = await work(ct);
                    await transaction.CommitAsync(ct);
                    return result;
                }
                catch (DbUpdateConcurrencyException) when (attempt < MaxConcurrencyRetries)
                {
                    await transaction.RollbackAsync(ct);
                    logger.LogInformation("Concurrent balance update detected; retrying (attempt {Attempt})", attempt + 1);
                    // Small jittered back-off so contenders do not collide again in lock-step.
                    await Task.Delay(Random.Shared.Next(5, 25 * attempt), ct);
                }
                catch
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    throw;
                }
            }
        });
    }

    /// <summary>True when SaveChanges failed on a unique index (SQL Server errors 2601 / 2627).</summary>
    public static bool IsUniqueConstraintViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
