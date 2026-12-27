using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Connections;

/// <summary>
/// The last check of every connection (C-04), so that a page can show it without asking the outside: four settings of the kernel for the
/// installation, <c>connections.&lt;id&gt;.checkedAt</c>, <c>.checkState</c>, <c>.checkMessage</c> and <c>.checkNote</c> (C-10), declared with
/// <see cref="ConnectionServices.AddConnectionCheck"/>. They are what MatBiz remembers by itself (<c>SettingDefinition.IsState</c>): on no form, in no
/// answer of the settings, without an entry in the audit log. The state is a short word, the message a key of the text catalogue, never a
/// sentence of the other side. A connection every company has for itself (<c>AddConnectionCheck(id, perCompany: true)</c>, C-07) keeps them for the
/// company of the one who acts.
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
        return CompanyOf(keys, out var company) ? Read(await _store.LevelAsync(company, KernelManifest.ModuleId, ct), keys) : null;
    }

    /// <summary>The same as <see cref="LastAsync"/> for a property (the values are kept in memory after the first read).</summary>
    /// <exception cref="ArgumentException">Nobody declared the check of this connection.</exception>
    public ConnectionCheckDto? Last(string id)
    {
        var keys = Keys(id);
        return CompanyOf(keys, out var company) ? Read(_store.Level(company, KernelManifest.ModuleId), keys) : null;
    }

    /// <summary>Keeps the result of a check of <paramref name="id"/> that ended now.</summary>
    /// <param name="id">The id of the connection.</param>
    /// <param name="state">What came out, a short word (<c>Connected</c>).</param>
    /// <param name="messageKey">The text key of what went wrong; null for nothing.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation (for a connection of a company: nor allowed to manage its connections); <c>no_company</c>.</exception>
    public Task SaveAsync(string id, string state, string? messageKey = null, CancellationToken ct = default) => SaveAsync(id, state, messageKey, note: null, ct);

    /// <summary>The same with a <paramref name="note"/> the card reads again (<see cref="ConnectionCheckDto.Note"/>): never a secret, never the words of the other side.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation (for a connection of a company: nor allowed to manage its connections); <c>no_company</c>.</exception>
    public Task SaveAsync(string id, string state, string? messageKey, string? note, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        return WriteAsync(id, [_host.Clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture), state, messageKey, note], ct);
    }

    /// <summary>Forgets the last check of <paramref name="id"/> (the connection was made anew or ended).</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation (for a connection of a company: nor allowed to manage its connections); <c>no_company</c>.</exception>
    public Task ClearAsync(string id, CancellationToken ct = default) => WriteAsync(id, [null, null, null, null], ct);

    /// <summary>The keys of the four settings of <paramref name="id"/>: when, the state, the message, the note.</summary>
    internal static string[] KeysOf(string id) =>
        [$"connections.{id}.checkedAt", $"connections.{id}.checkState", $"connections.{id}.checkMessage", $"connections.{id}.checkNote"];

    private static ConnectionCheckDto? Read(StoredLevel level, string[] keys)
    {
        string? Value(string key) => level.Values.GetValueOrDefault(key)?.Value;
        return Value(keys[1]) is { Length: > 0 } state
            && DateTimeOffset.TryParse(Value(keys[0]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
            ? new ConnectionCheckDto(at, state, Value(keys[2])) { Note = Value(keys[3]) }
            : null;
    }

    private async Task WriteAsync(string id, string?[] values, CancellationToken ct)
    {
        var keys = Keys(id);
        if (!CompanyOf(keys, out var company))
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        if (!_host.Actor.IsAdmin && (company is null || !_host.Actor.Has(KernelRights.ConnectionsManage)))
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }

        var changes = keys.Zip(values).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
        if (!await StateSettings.WriteAsync(_db, _store, changes, ct, company))
        {
            // two checks at the same moment: the other one has just written its result, which is as new as this one
            _logger.LogInformation("Two checks of the connection {Connection} ended at the same moment; the other result is kept.", id);
        }
    }

    /// <summary>Whose values they are: null for the installation. False when they belong to a company and the one who acts has none.</summary>
    private bool CompanyOf(string[] keys, out long? company)
    {
        var own = _store.Definitions(KernelManifest.ModuleId).First(d => d.Key == keys[0]).Scope == SettingScope.Company;
        company = own ? _host.Actor.CompanyId : null;
        return !own || company is not null;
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
