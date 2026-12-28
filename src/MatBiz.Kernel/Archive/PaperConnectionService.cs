using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Security;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Archive;

/// <summary>
/// The connection of the company with MatPaper (<c>/Settings/Connections/MatPaper</c>, C-07): enter it, check it, end it. The key goes in and never comes out; a change
/// writes the names of the settings to the audit log, never values. A stored key only ever goes to the address it was entered for: another one needs it anew.
/// </summary>
public sealed class PaperConnectionService
{
    /// <summary>The id of the connection (its card, its last check).</summary>
    public const string ConnectionId = "matpaper";

    /// <summary>The page of the connection.</summary>
    public const string Page = "/Settings/Connections/MatPaper";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly SettingsStore _store;
    private readonly ISecretProtector _secrets;
    private readonly IAuditLog _audit;
    private readonly IPaperArchive _paper;
    private readonly ConnectionChecks _checks;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal PaperConnectionService(IBizHost host, KernelDbContext db, SettingsStore store, ISecretProtector secrets, IAuditLog audit, IPaperArchive paper, ConnectionChecks checks)
    {
        _host = host;
        _db = db;
        _store = store;
        _secrets = secrets;
        _audit = audit;
        _paper = paper;
        _checks = checks;
    }

    /// <summary>Whether the company of the one who acts is connected: what decides about links and menus. Asks nobody outside and no right.</summary>
    public async Task<bool> IsConnectedAsync(CancellationToken ct = default) => await BindingAsync(ct) is not null;

    /// <summary>What the page and the card show. Asks nobody outside.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<PaperConnectionDto> StatusAsync(CancellationToken ct = default)
    {
        var level = await _store.LevelAsync(Demand(), KernelManifest.ModuleId, ct);
        var binding = Read(level);
        string? Seen(string key) => _store.Plain(level.Values.GetValueOrDefault(key));
        var type = Value(level, PaperSettings.Type);
        var types = List<string>(Seen(PaperSettings.Types));
        return new PaperConnectionDto(binding is not null, Value(level, PaperSettings.Address), !string.IsNullOrEmpty(Value(level, PaperSettings.Key)), RevisionOf(level))
        {
            Person = binding is null ? null : Seen(PaperSettings.Person),
            KeyName = binding is null ? null : Seen(PaperSettings.KeyName),
            CanWrite = binding?.CanWrite,
            Files = Value(level, PaperSettings.Files) == "true",
            Type = type,
            TypeMissing = binding is { CanWrite: true } && type is not null && types.Count > 0 && Seen(PaperSettings.IsAdmin) != "true"
                && !types.Contains(type, StringComparer.OrdinalIgnoreCase),
            Tag = Value(level, PaperSettings.Tag),
            StorageLocation = Number(Value(level, PaperSettings.StorageLocation)),
            Locations = List<PaperLocationDto>(Seen(PaperSettings.Locations)),
            Common = Value(level, PaperSettings.Common) == "true",
            PullTag = Value(level, PaperSettings.PullTag),
            PullType = Value(level, PaperSettings.PullType),
            PullHours = Hours(level),
            LastCheck = binding is null ? null : await _checks.LastAsync(ConnectionId, ct),
        };
    }

    /// <summary>Keeps what was entered. An empty key keeps the stored one, but only while the address stays the same.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>; at a field (the key of the setting): <c>invalid</c>.</exception>
    /// <exception cref="BizConflictException">It changed since <see cref="PaperConnectionInput.Revision"/>.</exception>
    public async Task SaveAsync(PaperConnectionInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var companyId = Demand();
        var address = AiSettings.AddressOf(input.Address) ?? throw new BizException("invalid", "archive.Error.Address") { Field = PaperSettings.Address };
        var rows = await RowsAsync(companyId, input.Revision, ct);
        var stored = rows.GetValueOrDefault(PaperSettings.Key)?.Value is { } secret ? _secrets.Unprotect(secret) : null;
        var moved = AiSettings.AddressOf(rows.GetValueOrDefault(PaperSettings.Address)?.Value) != address;
        var key = string.IsNullOrWhiteSpace(input.Key) ? null : input.Key.Trim();
        if (key is null && (string.IsNullOrEmpty(stored) || moved))
        {
            throw new BizException("invalid", string.IsNullOrEmpty(stored) ? "archive.Error.KeyMissing" : "archive.Error.KeyAnew") { Field = PaperSettings.Key };
        }

        if (key?.Any(c => c is < '!' or > '~') == true)
        {
            // it goes into a header
            throw new BizException("invalid", "archive.Error.Key") { Field = PaperSettings.Key };
        }

        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [PaperSettings.Address] = address,
            [PaperSettings.Key] = key,
            [PaperSettings.Files] = Flag(input.Files),
            [PaperSettings.Type] = Name(input.Type),
            [PaperSettings.Tag] = Name(input.Tag),

            // a location belongs to its MatPaper: another address has others
            [PaperSettings.StorageLocation] = !moved && input.StorageLocation is > 0 and { } location ? location.ToString(CultureInfo.InvariantCulture) : string.Empty,
            [PaperSettings.Common] = Flag(input.Common),
            [PaperSettings.PullTag] = Name(input.PullTag),
            [PaperSettings.PullType] = Name(input.PullType),
            [PaperSettings.PullHours] = input.PullHours.ToString(CultureInfo.InvariantCulture),
        };
        if (SettingRules.Validate(PaperSettings.Entered, values, companyLevel: true).FirstOrDefault() is { Key: { } field, Value: { } error })
        {
            throw new BizException("invalid", error.TextKey, [.. error.Args]) { Field = field };
        }

        var isOtherType = (rows.GetValueOrDefault(PaperSettings.Type)?.Value ?? PaperSettings.DefaultOf(PaperSettings.Type)) != values[PaperSettings.Type];
        var changed = false;
        foreach (var (name, value) in values.Where(v => v.Key != PaperSettings.Key))
        {
            changed |= Set(companyId, rows, name, value);
        }

        var anew = moved || (key is not null && key != stored);
        if (key is not null && key != stored)
        {
            changed |= Set(companyId, rows, PaperSettings.Key, _secrets.Protect(key));
        }

        await StoreAsync(companyId, rows, changed, anew, ct);
        if (anew || isOtherType)
        {
            await WakeAsync(onlyRefused: !anew, ct);
        }
    }

    /// <summary>Ends the connection: address and key are gone, and what was read with them. The documents in MatPaper stay, the fetched receipts and the choices too.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task DisconnectAsync(CancellationToken ct = default)
    {
        var companyId = Demand();
        var rows = await RowsAsync(companyId, null, ct);
        var changed = Set(companyId, rows, PaperSettings.Address, null) | Set(companyId, rows, PaperSettings.Key, null);
        await StoreAsync(companyId, rows, changed, anew: true, ct);
    }

    /// <summary>"Prüfen": whose key it is, what it may, and which storage locations and types there are. The text key of what went wrong, null for nothing.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<string?> CheckAsync(CancellationToken ct = default)
    {
        var companyId = Demand();
        if (await BindingAsync(ct) is not { Target: { } target })
        {
            return "archive.Problem.NotConnected";
        }

        string? problem = null;
        Dictionary<string, string?>? seen = null;
        try
        {
            var me = await _paper.MeAsync(target, ct);
            var locations = await OptionalAsync(() => _paper.LocationsAsync(target, ct));
            var types = await OptionalAsync(() => _paper.TypesAsync(target, ct));
            seen = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [PaperSettings.Person] = me.Person,
                [PaperSettings.KeyName] = me.KeyName,
                [PaperSettings.CanWrite] = Flag(me.CanWrite),
                [PaperSettings.IsAdmin] = Flag(me.IsAdmin),
                [PaperSettings.Locations] = JsonSerializer.Serialize(locations, BizJson.Options),
                [PaperSettings.Types] = JsonSerializer.Serialize(types, BizJson.Options),
            };
        }
        catch (PaperException ex)
        {
            problem = KeyOf(ex.Problem == PaperProblem.NotThere ? PaperProblem.NoPaper : ex.Problem);
        }

        if (!await HoldsAsync(target, ct))
        {
            // somebody entered another one meanwhile: what this one answered says nothing about it
            return problem;
        }

        if (seen is not null)
        {
            await StateSettings.WriteAsync(_db, _store, seen, ct, companyId);
        }

        await _checks.SaveAsync(ConnectionId, problem is null ? nameof(ConnectionState.Connected) : nameof(ConnectionState.Problem), problem, ct);
        return problem;
    }

    /// <summary>The sentence of a problem.</summary>
    internal static string KeyOf(PaperProblem problem) => "archive.Problem." + problem;

    /// <summary>The connection as it holds now; null for none. Address and key come from one reading, so a key never meets another address.</summary>
    internal async Task<PaperBinding?> BindingAsync(CancellationToken ct) =>
        _host.Actor.CompanyId is { } companyId ? Read(await _store.LevelAsync(companyId, KernelManifest.ModuleId, ct)) : null;

    /// <summary>Whether <paramref name="target"/> is still where the company is connected.</summary>
    internal async Task<bool> HoldsAsync(PaperTarget target, CancellationToken ct) => (await BindingAsync(ct))?.Target == target;

    /// <summary>The person of MatPaper the key belongs to, as the last check read it.</summary>
    internal async Task<string?> PersonAsync(CancellationToken ct) => _host.Actor.CompanyId is { } companyId
        ? (await _store.LevelAsync(companyId, KernelManifest.ModuleId, ct)).Values.GetValueOrDefault(PaperSettings.Person)?.Value : null;

    /// <summary>What the last fetching remembered; null for nothing.</summary>
    internal async Task<string?> LastPullAsync(CancellationToken ct) => _host.Actor.CompanyId is { } companyId
        ? (await _store.LevelAsync(companyId, KernelManifest.ModuleId, ct)).Values.GetValueOrDefault(PaperSettings.LastPull)?.Value : null;

    /// <summary>Remembers what a fetching did.</summary>
    internal Task RememberPullAsync(string? json, CancellationToken ct) =>
        StateSettings.WriteAsync(_db, _store, new Dictionary<string, string?>(StringComparer.Ordinal) { [PaperSettings.LastPull] = json }, ct, _host.Actor.CompanyId);

    private PaperBinding? Read(StoredLevel level)
    {
        var key = Value(level, PaperSettings.Key);
        if (AiSettings.AddressOf(Value(level, PaperSettings.Address)) is not { } address || string.IsNullOrEmpty(key))
        {
            return null;
        }

        bool? canWrite = level.Values.GetValueOrDefault(PaperSettings.CanWrite)?.Value switch { "true" => true, "false" => false, _ => null };
        return new PaperBinding(new PaperTarget(address, key), Value(level, PaperSettings.Files) == "true", canWrite)
        {
            Type = Value(level, PaperSettings.Type),
            Tag = Value(level, PaperSettings.Tag),
            StorageLocation = Number(Value(level, PaperSettings.StorageLocation)),
            Common = Value(level, PaperSettings.Common) == "true",
            PullTag = Value(level, PaperSettings.PullTag),
            PullType = Value(level, PaperSettings.PullType),
            PullHours = Hours(level),
        };
    }

    /// <summary>The value of a setting: what was entered (an empty one is none), else its default.</summary>
    private string? Value(StoredLevel level, string key) =>
        level.Values.GetValueOrDefault(key) is { Value: not null } stored ? _store.Plain(stored) is { Length: > 0 } value ? value : null : PaperSettings.DefaultOf(key);

    private int Hours(StoredLevel level) => (int)Math.Clamp(Number(Value(level, PaperSettings.PullHours)) ?? 0, 0, PaperSettings.MaxPullHours);

    private static long RevisionOf(StoredLevel level) => PaperSettings.Entered.Sum(d => level.Values.GetValueOrDefault(d.Key)?.Revision ?? 0);

    private static string Flag(bool value) => value ? "true" : "false";

    /// <summary>A name as it goes to the other side: without control characters, empty for none.</summary>
    private static string Name(string? typed) => new string([.. (typed ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();

    private static long? Number(string? text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static List<T> List<T>(string? json)
    {
        try
        {
            return string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<T>>(json, BizJson.Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>A question an older MatPaper does not know.</summary>
    private static async Task<IReadOnlyList<T>> OptionalAsync<T>(Func<Task<IReadOnlyList<T>>> ask)
    {
        try
        {
            return await ask();
        }
        catch (PaperException ex) when (ex.Problem is PaperProblem.NotThere or PaperProblem.NotAllowed)
        {
            return [];
        }
    }

    private long Demand()
    {
        var companyId = _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        _host.Actor.Demand(KernelRights.ConnectionsManage);
        return companyId;
    }

    private async Task<Dictionary<string, Setting>> RowsAsync(long companyId, long? revision, CancellationToken ct)
    {
        var entered = PaperSettings.Entered.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        var rows = (await _store.RowsForChangeAsync(companyId, KernelManifest.ModuleId, ct))
            .Where(r => entered.Contains(r.Key) || PaperSettings.Seen.Contains(r.Key)).ToDictionary(r => r.Key, StringComparer.Ordinal);
        var current = rows.Values.Where(r => entered.Contains(r.Key)).Sum(r => r.Revision);
        return revision is { } seen && seen != current ? throw new BizConflictException(current) : rows;
    }

    private bool Set(long companyId, Dictionary<string, Setting> rows, string key, string? value)
    {
        if (!rows.TryGetValue(key, out var row))
        {
            if (value is null)
            {
                return false;
            }

            row = new Setting { CompanyId = companyId, ModuleId = KernelManifest.ModuleId, Key = key };
            _db.Add(row);
            rows[key] = row;
        }
        else if (row.Value == value)
        {
            return false;
        }

        (row.Value, row.IsSecret) = (value, key == PaperSettings.Key);
        return true;
    }

    private async Task StoreAsync(long companyId, Dictionary<string, Setting> rows, bool changed, bool anew, CancellationToken ct)
    {
        if (!changed)
        {
            return;
        }

        if (anew)
        {
            foreach (var key in PaperSettings.Seen)
            {
                Set(companyId, rows, key, null);
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        finally
        {
            _store.Forget(companyId, KernelManifest.ModuleId);
        }

        if (anew)
        {
            await _checks.ClearAsync(ConnectionId, ct);
        }

        await _audit.WriteAsync(SettingsService.ChangedAction, summary: $"{KernelManifest.ModuleId} ({SettingsService.LevelName(SettingScope.Company)}): {string.Join(", ", PaperSettings.Entered.Select(d => d.Key))}", ct: ct);
    }

    /// <summary>
    /// With a new address or key what waits or gave up for the old one is tried at once, also what the old key was not allowed to do; with another document type
    /// (<paramref name="onlyRefused"/>) only the latter, for a type MatPaper does not have is refused the same way. A file on its way keeps its lease, so nobody sends it twice.
    /// </summary>
    private async Task WakeAsync(bool onlyRefused, CancellationToken ct)
    {
        var now = _host.Clock.GetUtcNow().UtcDateTime;
        var cured = onlyRefused
            ? [KeyOf(PaperProblem.NotAllowed)]
            : Enum.GetValues<PaperProblem>().Where(p => p == PaperProblem.NotAllowed || new PaperException(p).MayPass).Select(KeyOf).ToList();
        await _db.Set<ArchiveJob>()
            .Where(j => (!onlyRefused && j.Status == ArchiveJobStatus.Pending) || (j.Status == ArchiveJobStatus.Failed && cured.Contains(j.Error!)))
            .ExecuteUpdateAsync(
                set => set.SetProperty(j => j.Status, ArchiveJobStatus.Pending).SetProperty(j => j.Attempts, 0).SetProperty(j => j.NextAttempt, now)
                    .SetProperty(j => j.UpdateDate, now).SetProperty(j => j.Revision, j => j.Revision + 1),
                ct);
    }
}
