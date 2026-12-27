using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;

namespace MatBiz.Kernel.Ai;

/// <summary>
/// The page of the connection with a language model (<c>/Settings/Connections/MatAi</c>, C-06), for administrators of the installation: enter it, check it, end
/// it. The key goes in and never comes out; a change writes the names of the settings to the audit log, never values. A stored key only ever goes to the server it
/// was entered for: another one needs it anew.
/// </summary>
public sealed class AiConnectionService
{
    /// <summary>The id of the connection (its card, its last check).</summary>
    public const string ConnectionId = "matai";

    /// <summary>The sentence for an address of the environment that is none.</summary>
    public const string UnusableAddress = "connections.MatAi.Error.Environment";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly ISecretProtector _secrets;
    private readonly IAuditLog _audit;
    private readonly IAiGateway _gateway;
    private readonly ConnectionChecks _checks;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal AiConnectionService(IBizHost host, KernelDbContext db, SettingsStore store, ISecretProtector secrets, IAuditLog audit, IAiGateway gateway, ConnectionChecks checks)
    {
        _host = host;
        _db = db;
        _store = store;
        _secrets = secrets;
        _audit = audit;
        _gateway = gateway;
        _checks = checks;
    }

    /// <summary>What the page and the card show. Asks nobody outside.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task<AiConnectionDto> GetAsync(CancellationToken ct = default)
    {
        Demand();
        var service = await _gateway.ServiceAsync(ct);
        var level = await _store.LevelAsync(null, KernelManifest.ModuleId, ct);
        var isFixed = await _gateway.IsFixedAsync(ct);
        string? Value(string key) => _store.Plain(level.Values.GetValueOrDefault(key));
        var last = service is null ? null : await _checks.LastAsync(ConnectionId, ct);
        return new AiConnectionDto(
            service is not null,
            isFixed,
            isFixed ? service?.Host : Value(AiSettings.Address),
            !string.IsNullOrEmpty(Value(AiSettings.Key)),
            isFixed ? service?.Model : Value(AiSettings.Model),
            AiSettings.All.Sum(d => level.Values.GetValueOrDefault(d.Key)?.Revision ?? 0))
        {
            // a check of another server says nothing about this one
            LastCheck = last?.Note == service?.Host ? last : null,
        };
    }

    /// <summary>Keeps what was entered. An empty key keeps the stored one, but only while the address stays on the same server.</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>fixed</c> (the environment sets it); at a field (the key of the setting): <c>invalid</c>.</exception>
    /// <exception cref="BizConflictException">It changed since <see cref="AiConnectionInput.Revision"/>.</exception>
    public async Task SaveAsync(AiConnectionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await DemandOpenAsync(ct);
        var address = AiSettings.AddressOf(input.Address)
            ?? throw new BizException("invalid", "connections.MatAi.Error.Address") { Field = AiSettings.Address };
        var rows = await RowsAsync(input.Revision, ct);
        var key = string.IsNullOrWhiteSpace(input.Key) ? null : input.Key.Trim();
        if (key is null && rows.GetValueOrDefault(AiSettings.Key)?.Value is not null && AiSettings.AddressOf(rows.GetValueOrDefault(AiSettings.Address)?.Value) is { } before
            && !SameServer(before, address))
        {
            throw new BizException("invalid", "connections.MatAi.Error.KeyAnew") { Field = AiSettings.Key };
        }

        if (key?.Any(c => c is < '!' or > '~') == true)
        {
            // it goes into a header
            throw new BizException("invalid", "connections.MatAi.Error.Key") { Field = AiSettings.Key };
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { [AiSettings.Address] = address, [AiSettings.Key] = key, [AiSettings.Model] = input.Model?.Trim() };
        if (SettingRules.Validate(AiSettings.All, values, companyLevel: false).FirstOrDefault() is { Key: { } field, Value: { } error })
        {
            throw new BizException("invalid", error.TextKey, [.. error.Args]) { Field = field };
        }

        var changed = Set(rows, AiSettings.Address, address);
        changed |= Set(rows, AiSettings.Model, string.IsNullOrEmpty(values[AiSettings.Model]) ? null : values[AiSettings.Model]);
        if (key is not null)
        {
            var stored = rows.GetValueOrDefault(AiSettings.Key)?.Value;
            changed |= (stored is null || _secrets.Unprotect(stored) != key) && Set(rows, AiSettings.Key, _secrets.Protect(key));
        }

        await StoreAsync(changed, ct);
    }

    /// <summary>Ends the connection: address, key and model are gone.</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>fixed</c>.</exception>
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        await DemandOpenAsync(ct);
        var rows = await RowsAsync(null, ct);
        var changed = false;
        foreach (var definition in AiSettings.All)
        {
            changed |= Set(rows, definition.Key, null);
        }

        await StoreAsync(changed, ct);
    }

    /// <summary>"Prüfen": one tiny question. The text key of what went wrong, null for nothing.</summary>
    /// <exception cref="BizException"><c>forbidden</c>: not an administrator of the installation.</exception>
    public async Task<string?> CheckAsync(CancellationToken ct = default)
    {
        Demand();
        if (await _gateway.ServiceAsync(ct) is not { } service)
        {
            return KeyOf(AiProblem.NotConnected);
        }

        string? problem = null;
        try
        {
            await _gateway.CompleteAsync(new AiRequest("Answer with the single word: ok", [new AiMessage("ok?")]) { MaxTokens = 200, Timeout = TimeSpan.FromSeconds(20), Tag = "matbiz-check" }, ct);
        }
        catch (AiException ex)
        {
            problem = KeyOf(ex.Problem);
        }

        await _checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, service.Host, ct);
        return problem;
    }

    /// <summary>The sentence of a problem on the page of the connection.</summary>
    internal static string KeyOf(AiProblem problem) => "connections.MatAi.Check." + problem;

    private static bool SameServer(string a, string b) => Uri.Compare(new Uri(a), new Uri(b), UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;

    private void Demand()
    {
        if (!_host.Actor.IsAdmin)
        {
            throw new BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }
    }

    private async Task DemandOpenAsync(CancellationToken ct)
    {
        Demand();
        if (await _gateway.IsFixedAsync(ct))
        {
            throw new BizException("fixed", "connections.MatAi.Error.Fixed");
        }
    }

    private async Task<Dictionary<string, Setting>> RowsAsync(long? revision, CancellationToken ct)
    {
        var keys = AiSettings.All.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var rows = (await _store.RowsForChangeAsync(null, KernelManifest.ModuleId, ct)).Where(r => keys.Contains(r.Key)).ToDictionary(r => r.Key, StringComparer.Ordinal);
        var current = rows.Values.Sum(r => r.Revision);
        return revision is { } seen && seen != current ? throw new BizConflictException(current) : rows;
    }

    private bool Set(Dictionary<string, Setting> rows, string key, string? value)
    {
        if (!rows.TryGetValue(key, out var row))
        {
            if (value is null)
            {
                return false;
            }

            row = new Setting { CompanyId = null, ModuleId = KernelManifest.ModuleId, Key = key };
            _db.Add(row);
            rows[key] = row;
        }
        else if (row.Value == value)
        {
            return false;
        }

        (row.Value, row.IsSecret) = (value, key == AiSettings.Key);
        return true;
    }

    private async Task StoreAsync(bool changed, CancellationToken ct)
    {
        if (!changed)
        {
            return;
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            _store.Forget(null, KernelManifest.ModuleId);
        }

        await _checks.ClearAsync(ConnectionId, ct);
        await _audit.WriteAsync(SettingsService.ChangedAction, summary: $"{KernelManifest.ModuleId} ({SettingsService.LevelName(SettingScope.Global)}): {AiSettings.Address}, {AiSettings.Key}, {AiSettings.Model}", ct: ct);
    }
}
