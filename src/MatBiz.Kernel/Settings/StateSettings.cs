using MatBiz.Contracts;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MatBiz.Kernel.Settings;

/// <summary>
/// Writes what the kernel remembers by itself for the installation or a company (<c>SettingDefinition.IsState</c>): the last check of a connection (C-04), the pause
/// of the mails through MatCloud (C-05). No form, no audit entry, no right: the service that owns the values checks who asks.
/// </summary>
internal static class StateSettings
{
    /// <summary>
    /// Writes <paramref name="values"/> (null: no value) of the installation, or of <paramref name="companyId"/> (C-07), and saves the context. False when somebody else wrote the same values at the same moment:
    /// those stay, they are as new as these.
    /// </summary>
    public static async Task<bool> WriteAsync(KernelDbContext db, SettingsStore store, IReadOnlyDictionary<string, string?> values, CancellationToken ct, long? companyId = null)
    {
        var rows = (await store.RowsForChangeAsync(companyId, KernelManifest.ModuleId, ct)).Where(r => values.ContainsKey(r.Key)).ToDictionary(r => r.Key, StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            if (rows.TryGetValue(key, out var row))
            {
                row.Value = value;
            }
            else if (value is not null)
            {
                db.Add(new Setting { CompanyId = companyId, ModuleId = KernelManifest.ModuleId, Key = key, Value = value });
            }
        }

        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex)
        {
            // the context goes on with the work of the caller, which must not carry these rows along
            foreach (var entry in db.ChangeTracker.Entries<Setting>().ToList())
            {
                entry.State = EntityState.Detached;
            }

            if (ex is BizConflictException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
            {
                return false;
            }

            throw;
        }
        finally
        {
            store.Forget(companyId, KernelManifest.ModuleId);
        }
    }
}
