using System.Security.Cryptography;
using AdminService.Data;
using Microsoft.EntityFrameworkCore;

namespace AdminService.Security;

/// <summary>
/// Once at start-up: encrypts values marked <c>IsEncrypted</c> that are still stored in plain text
/// (written before encryption existed, or by the SQL seed), and re-encrypts values under a previous
/// key with the current one, so a rotated-out key can be dropped from <c>ConfigEncryption:PreviousKeys</c>.
/// A failure is logged and does not stop the service; the next start tries again.
/// </summary>
public sealed class EncryptStoredConfigValues(
    IServiceScopeFactory scopes,
    ConfigValueProtector protector,
    ILogger<EncryptStoredConfigValues> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => RunAsync(stoppingToken);

    /// <summary>Returns how many values were (re-)encrypted.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            var marked = await db.SystemConfigurations
                .Where(c => c.IsEncrypted && c.Value != "")
                .ToListAsync(ct);

            var changed = 0;
            foreach (var config in marked)
            {
                if (!ConfigValueProtector.IsProtected(config.Value))
                    config.Value = protector.Protect(config.Key, config.Value);
                else if (!protector.UsesPreviousKey(config.Value))
                    continue;
                else
                {
                    try
                    {
                        config.Value = protector.Protect(config.Key, protector.Unprotect(config.Key, config.Value));
                    }
                    catch (CryptographicException ex)
                    {
                        // One unreadable value (its key was dropped, or the row was altered) must not keep
                        // the others in plain text. It is left as it is; an admin has to enter it again.
                        logger.LogError(ex, "Configuration value {Key} cannot be decrypted with any configured key; enter it again", config.Key);
                        continue;
                    }
                }
                changed++;
            }

            if (changed > 0)
            {
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Encrypted {Count} stored configuration value(s) with the current key", changed);
            }
            return changed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Encrypting stored configuration values failed; values marked IsEncrypted may still be in plain text until the next start");
            return 0;
        }
    }
}
