using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// The last check of every connection (C-04), so that a page can show it without asking the outside: three settings of the kernel for the
/// installation, <c>connections.&lt;id&gt;.checkedAt</c>, <c>.checkState</c> and <c>.checkMessage</c>, declared with
/// <see cref="ConnectionServices.AddConnectionCheck"/>. They are what MatBiz remembers by itself (<c>SettingDefinition.IsState</c>): on no form, in no
/// answer of the settings, without an entry in the audit log. The state is a short word, the message a key of the text catalogue, never a
/// sentence of the other side.
/// </summary>
public sealed class ConnectionChecks
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly ILogger<ConnectionChecks> _logger;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal ConnectionChecks(IBizHost host, KernelDbContext db, SettingsStore store, ILogger<ConnectionChecks> logger)
    {
        _host = host;
        _db = db;
        _store = store;
        _logger = logger;
    }

    /// <summary>The last check of <paramref name="id"/>; null when it was never checked (or the result was cleared).</summary>
    /// <exception cref="ArgumentException">Nobody declared the check of this connection.</exception>
    public async Task<ConnectionCheckDto?> LastAsync(string id, CancellationToken ct = default)
    {
        var keys = Keys(id);
        var level = await _store.LevelAsync(null, KernelManifest.ModuleId, ct);
        return Read(level, keys);
    }

    /// <summary>The same as <see cref="LastAsync"/> for a property (the values are kept in memory after the first read).</summary>
    /// <exception cref="ArgumentException">Nobody declared the check of this connection.</exception>
    public ConnectionCheckDto? Last(string id)
    {
        var keys = Keys(id);
        return Read(_store.Level(null, KernelManifest.ModuleId), keys);
    }

    /// <summary>Keeps the result of a check of <paramref name="id"/> that ended now.</summary>
    /// <param name="id">The id of the connection.</param>
    /// <param name="state">What came out, a short word (<c>Connected</c>).</param>
    /// <param name="messageKey">The text key of what went wrong; null for nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public Task SaveAsync(string id, string state, string? messageKey = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        return WriteAsync(id, [_host.Clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture), state, messageKey], ct);
    }

    /// <summary>Forgets the last check of <paramref name="id"/> (the connection was made anew or ended).</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public Task ClearAsync(string id, CancellationToken ct = default) => WriteAsync(id, [null, null, null], ct);

    /// <summary>The keys of the three settings of <paramref name="id"/>: when, the state, the message.</summary>
    internal static string[] KeysOf(string id) => [$"connections.{id}.checkedAt", $"connections.{id}.checkState", $"connections.{id}.checkMessage"];

    private static ConnectionCheckDto? Read(StoredLevel level, string[] keys)
    {
        string? Value(string key) => level.Values.GetValueOrDefault(key)?.Value;
        return Value(keys[1]) is { Length: > 0 } state
            && DateTimeOffset.TryParse(Value(keys[0]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? new ConnectionCheckDto(at, state, Value(keys[2]))
            : null;
    }

    private async Task WriteAsync(string id, string?[] values, CancellationToken ct)
    {
        if (!_host.Actor.IsAdmin)
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }

        var keys = Keys(id);
        var rows = (await _store.RowsForChangeAsync(null, KernelManifest.ModuleId, ct)).Where(r => keys.Contains(r.Key)).ToDictionary(r => r.Key, StringComparer.Ordinal);
        for (var i = 0; i < keys.Length; i++)
        {
            if (rows.TryGetValue(keys[i], out var row))
            {
                row.Value = values[i];
            }
            else if (values[i] is not null)
            {
                _db.Add(new Setting { ModuleId = KernelManifest.ModuleId, Key = keys[i], Value = values[i] });
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is BizConflictException or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
        {
            // two checks at the same moment: the other one has just written its result, which is as new as this one
            foreach (var entry in _db.ChangeTracker.Entries<Setting>().ToList())
            {
                entry.State = EntityState.Detached;
            }

            _logger.LogInformation("Two checks of the connection {Connection} ended at the same moment; the other result is kept.", id);
        }
        finally
        {
            _store.Forget(null, KernelManifest.ModuleId);
        }
    }

    private string[] Keys(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var keys = KeysOf(id);
        return _store.StateKeys(KernelManifest.ModuleId).IsSupersetOf(keys)
            ? keys
            : throw new ArgumentException($"Nobody declared the check of the connection '{id}' (AddConnectionCheck).", nameof(id));
    }
}
