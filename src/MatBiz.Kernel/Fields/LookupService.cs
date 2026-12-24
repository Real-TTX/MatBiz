using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Fields;

/// <summary>The value lists of the actor's company, for every module: the values of a list and the label of a key.</summary>
public interface ILookups
{
    /// <summary>The values of <paramref name="list"/> in their order (only the active ones unless <paramref name="includeInactive"/>); empty without a company or for an unknown list.</summary>
    Task<IReadOnlyList<LookupValueDto>> ValuesAsync(string list, bool includeInactive = false, CancellationToken ct = default);

    /// <summary>The label of <paramref name="key"/> in <paramref name="list"/> (the key itself when the value is unknown; null for null).</summary>
    Task<string?> LabelAsync(string list, string? key, CancellationToken ct = default);

    /// <summary>
    /// The labels of all values of <paramref name="list"/> by their key, those switched off included. It writes nothing, so a handler may ask inside the
    /// transaction of another change: a list nobody read yet has the values of its module in the language of the company.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> LabelsAsync(string list, CancellationToken ct = default);
}

/// <summary>
/// The value lists of the actor's company (port of <c>Lookups</c> of generation 2): the lists the modules that are on bring, and the
/// company's own lists (<c>custom.*</c>). A list of a module starts with the module's values the first time it is read in a company, in the
/// company's language; from then on the company owns it: rename, reorder, switch off, add. A value is never deleted, only switched off: it is no
/// longer offered, but still shown where it is used. Its key comes from its label (<see cref="KeyOf"/>) and never changes. Reading needs a
/// company only, changing <see cref="KernelRights.LookupsManage"/>.
/// </summary>
public sealed partial class LookupService : ILookups
{
    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;

    internal LookupService(IBizHost host, KernelDbContext db, IModules modules)
    {
        _host = host;
        _db = db;
        _modules = modules;
    }

    /// <summary>A key: a lower case letter or digit, then lower case letters, digits, <c>_</c> and <c>-</c>, at most 60 characters.</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,59}$", RegexOptions.CultureInvariant)]
    public static partial Regex KeyPattern();

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex NotKey();

    [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorPattern();

    /// <summary>A key from a label: lower case, umlauts spelt out, everything else a hyphen (<c>Groß- und Außenhandel</c> → <c>gross-und-aussenhandel</c>).</summary>
    public static string KeyOf(string? label)
    {
        var text = (label ?? string.Empty).Trim().ToLowerInvariant()
            .Replace("\u00e4", "ae", StringComparison.Ordinal)
            .Replace("\u00f6", "oe", StringComparison.Ordinal)
            .Replace("\u00fc", "ue", StringComparison.Ordinal)
            .Replace("\u00df", "ss", StringComparison.Ordinal);
        var key = NotKey().Replace(text, "-").Trim('-');
        return key.Length == 0 ? "value" : key.Length > LookupEntry.KeyLength ? key[..LookupEntry.KeyLength].TrimEnd('-') : key;
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    public async Task<IReadOnlyList<LookupValueDto>> ValuesAsync(string list, bool includeInactive = false, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || string.IsNullOrEmpty(list))
        {
            return [];
        }

        var rows = await EntriesAsync(list, ct);
        return [.. Ordered(rows).Where(r => includeInactive || r.Active).Select(ToDto)];
    }

    public async Task<string?> LabelAsync(string list, string? key, CancellationToken ct = default)
    {
        if (key is null)
        {
            return null;
        }

        return (await ValuesAsync(list, true, ct)).FirstOrDefault(v => v.Key == key)?.Label ?? key;
    }

    /// <summary>Every list of the company with its values: those of the modules that are on (by name), then the own lists (by name).</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<IReadOnlyList<LookupListDto>> ListsAsync(CancellationToken ct = default)
    {
        var companyId = RequireCompany();
        var language = _host.Actor.Language;
        var lists = new List<LookupListDto>();
        foreach (var definition in _modules.Contributions<LookupDefinition>(companyId))
        {
            lists.Add(new LookupListDto(definition.Key, Text.In(language, definition.LabelKey), definition.ModuleId, false, await ValuesAsync(definition.Key, true, ct)));
        }

        var own = await _db.Set<LookupList>().AsNoTracking().ToListAsync(ct);
        var ownLists = new List<LookupListDto>();
        foreach (var list in own)
        {
            ownLists.Add(new LookupListDto(list.Key, list.Label, null, true, await ValuesAsync(list.Key, true, ct)));
        }

        return
        [
            .. lists.OrderBy(l => l.Label, StringComparer.CurrentCultureIgnoreCase),
            .. ownLists.OrderBy(l => l.Label, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    /// <summary>One list with its values; null when the company has no such list (unknown, or its module is off).</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public async Task<LookupListDto?> GetListAsync(string key, CancellationToken ct = default)
    {
        var companyId = RequireCompany();
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (_modules.Contributions<LookupDefinition>(companyId).FirstOrDefault(d => d.Key == key) is { } definition)
        {
            return new LookupListDto(definition.Key, Text.In(_host.Actor.Language, definition.LabelKey), definition.ModuleId, false, await ValuesAsync(key, true, ct));
        }

        var own = await _db.Set<LookupList>().AsNoTracking().FirstOrDefaultAsync(l => l.Key == key, ct);
        return own is null ? null : new LookupListDto(own.Key, own.Label, null, true, await ValuesAsync(key, true, ct));
    }

    /// <summary>Whether the company has the list <paramref name="key"/> (a list of a module that is on, or an own list).</summary>
    internal async Task<bool> ExistsAsync(string key, CancellationToken ct)
    {
        var companyId = RequireCompany();
        return _modules.Contributions<LookupDefinition>(companyId).Any(d => d.Key == key)
               || await _db.Set<LookupList>().AnyAsync(l => l.Key == key, ct);
    }

    // ------------------------------------------------------------------------------------------------------------- changing

    /// <summary>Makes a new own list (key <c>custom.&lt;key of the label&gt;</c>) or renames one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>; at <c>Label</c>: <c>required</c>, <c>too_long</c>, <c>key_taken</c>.</exception>
    public async Task<LookupListDto> SaveListAsync(LookupListInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireManage();
        var label = Label(input.Label, nameof(LookupListInput.Label));
        LookupList list;
        if (input.Key is null)
        {
            var key = LookupList.OwnPrefix + KeyOf(label);
            if (await _db.Set<LookupList>().AnyAsync(l => l.Key == key, ct))
            {
                throw new BizException("key_taken", "fields.Error.KeyTaken", key) { Field = nameof(LookupListInput.Label) };
            }

            list = new LookupList { Key = key, Label = label };
            _db.Add(list);
        }
        else
        {
            list = await _db.Set<LookupList>().FirstOrDefaultAsync(l => l.Key == input.Key, ct) ?? throw NotFound();
            list.Label = label;
        }

        await _db.SaveChangesAsync(ct);
        return (await GetListAsync(list.Key, ct))!;
    }

    /// <summary>Adds a value to <paramref name="list"/> (<see cref="LookupValueInput.Key"/> null: its key comes from the label, it goes to the end) or changes one.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c> (the list or the value); at <c>Label</c>: <c>required</c>, <c>too_long</c>,
    /// <c>key_taken</c>; at <c>Color</c>: <c>invalid</c>.
    /// </exception>
    public async Task<LookupValueDto> SaveValueAsync(string list, LookupValueInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireManage();
        if (!await ExistsAsync(list, ct))
        {
            throw NotFound();
        }

        var label = Label(input.Label, nameof(LookupValueInput.Label));
        var color = Color(input.Color);
        var rows = await EntriesAsync(list, ct);
        LookupEntry entry;
        if (input.Key is null)
        {
            var key = KeyOf(label);
            if (rows.Any(r => r.Key == key))
            {
                throw new BizException("key_taken", "fields.Error.KeyTaken", key) { Field = nameof(LookupValueInput.Label) };
            }

            entry = new LookupEntry { ListKey = list, Key = key, SortOrder = input.SortOrder ?? NextOrder(rows) };
            _db.Add(entry);
        }
        else
        {
            entry = rows.FirstOrDefault(r => r.Key == input.Key) ?? throw NotFound();
            if (input.SortOrder is { } order)
            {
                entry.SortOrder = order;
            }
        }

        entry.Label = label;
        entry.Active = input.Active;
        entry.Color = color;
        await _db.SaveChangesAsync(ct);
        return ToDto(entry);
    }

    /// <summary>Puts the values of <paramref name="list"/> in the order of <paramref name="keys"/>; values not named follow in their order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<LookupValueDto>> ReorderAsync(string list, IReadOnlyList<string> keys, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        RequireManage();
        if (!await ExistsAsync(list, ct))
        {
            throw NotFound();
        }

        var rows = Ordered(await EntriesAsync(list, ct)).ToList();
        var named = keys.Distinct(StringComparer.Ordinal).Select(k => rows.FirstOrDefault(r => r.Key == k)).OfType<LookupEntry>().ToList();
        var order = 10;
        foreach (var row in named.Concat(rows.Except(named)))
        {
            row.SortOrder = order;
            order += 10;
        }

        await _db.SaveChangesAsync(ct);
        return [.. Ordered(rows).Select(ToDto)];
    }

    /// <summary>Switches a value on or off; one that is off is no longer offered but stays where it is used.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<LookupValueDto> SetActiveAsync(string list, string key, bool active, CancellationToken ct = default)
    {
        RequireManage();
        if (!await ExistsAsync(list, ct))
        {
            throw NotFound();
        }

        var entry = (await EntriesAsync(list, ct)).FirstOrDefault(r => r.Key == key) ?? throw NotFound();
        entry.Active = active;
        await _db.SaveChangesAsync(ct);
        return ToDto(entry);
    }

    /// <summary>
    /// Lays out what is missing of <paramref name="values"/> in <paramref name="list"/> and changes nothing that is there (an edition, K-06):
    /// a value whose key exists keeps its label, order and state. An own list (<c>custom.*</c>) that does not exist yet is made with
    /// <paramref name="listLabel"/>. A value without a key takes it from its label. Returns how many values were added.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c> (a list of no installed module), <c>required</c>, <c>invalid</c>.</exception>
    public async Task<int> EnsureAsync(string list, IReadOnlyList<LookupValueInput> values, string? listLabel = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(list);
        ArgumentNullException.ThrowIfNull(values);
        RequireManage();
        if (list.StartsWith(LookupList.OwnPrefix, StringComparison.Ordinal))
        {
            if (!KeyPattern().IsMatch(list[LookupList.OwnPrefix.Length..]))
            {
                throw new BizException("invalid", "fields.Error.Key", list) { Field = "Key" };
            }

            if (!await _db.Set<LookupList>().AnyAsync(l => l.Key == list, ct))
            {
                _db.Add(new LookupList { Key = list, Label = Label(listLabel ?? list[LookupList.OwnPrefix.Length..], nameof(LookupListInput.Label)) });
            }
        }
        else if (!_modules.AllContributions<LookupDefinition>().Any(d => d.Key == list))
        {
            throw NotFound();
        }

        var rows = await EntriesAsync(list, ct);
        var keys = rows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var order = NextOrder(rows);
        var added = 0;
        foreach (var value in values)
        {
            var label = Label(value.Label, nameof(LookupValueInput.Label));
            var key = value.Key ?? KeyOf(label);
            if (!KeyPattern().IsMatch(key))
            {
                throw new BizException("invalid", "fields.Error.Key", key) { Field = nameof(LookupValueInput.Key) };
            }

            if (!keys.Add(key))
            {
                continue;
            }

            _db.Add(new LookupEntry { ListKey = list, Key = key, Label = label, Active = value.Active, Color = Color(value.Color), SortOrder = value.SortOrder ?? order });
            order = Math.Max(order, value.SortOrder ?? order) + 10;
            added++;
        }

        await _db.SaveChangesAsync(ct);
        return added;
    }

    // ------------------------------------------------------------------------------------------------------------- the rows

    /// <summary>
    /// The rows of <paramref name="list"/> in the actor's company, tracked; a list of a module that has none yet in the company is laid out from
    /// the module's values first, in the company's language. Two first reads at once: the unique index lets one of them in, the other reads
    /// what the first laid out.
    /// </summary>
    internal async Task<List<LookupEntry>> EntriesAsync(string list, CancellationToken ct)
    {
        var rows = await _db.Set<LookupEntry>().Where(e => e.ListKey == list).ToListAsync(ct);
        if (rows.Count > 0
            || _host.Actor.CompanyId is not { } companyId
            || _modules.AllContributions<LookupDefinition>().FirstOrDefault(d => d.Key == list) is not { Defaults.Count: > 0 } definition)
        {
            return rows;
        }

        var language = await _db.Set<Company>().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct) ?? CompanyDefaults.Language;
        rows = [.. definition.Defaults.Select((d, i) => new LookupEntry
        {
            ListKey = list,
            Key = d.Key,
            Label = Cut(Text.In(language, d.LabelKey), LookupEntry.LabelLength),
            Color = d.Color,
            SortOrder = (i + 1) * 10,
        })];
        _db.AddRange(rows);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            foreach (var row in rows)
            {
                _db.Entry(row).State = EntityState.Detached;
            }

            rows = await _db.Set<LookupEntry>().Where(e => e.ListKey == list).ToListAsync(ct);
        }

        return rows;
    }

    public async Task<IReadOnlyDictionary<string, string>> LabelsAsync(string list, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is not { } companyId || string.IsNullOrEmpty(list))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var rows = await _db.Set<LookupEntry>().AsNoTracking().Where(e => e.ListKey == list).Select(e => new { e.Key, e.Label }).ToListAsync(ct);
        if (rows.Count > 0 || _modules.AllContributions<LookupDefinition>().FirstOrDefault(d => d.Key == list) is not { } definition)
        {
            return rows.ToDictionary(r => r.Key, r => r.Label, StringComparer.Ordinal);
        }

        var language = await _db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct) ?? CompanyDefaults.Language;
        return definition.Defaults.ToDictionary(d => d.Key, d => Text.In(language, d.LabelKey), StringComparer.Ordinal);
    }

    private static IEnumerable<LookupEntry> Ordered(IEnumerable<LookupEntry> rows) =>
        rows.OrderBy(r => r.SortOrder).ThenBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase);

    private static int NextOrder(IReadOnlyCollection<LookupEntry> rows) => rows.Count == 0 ? 10 : rows.Max(r => r.SortOrder) + 10;

    internal static LookupValueDto ToDto(LookupEntry e) => new(e.Key, e.Label, e.Active, e.Color, e.SortOrder);

    private long RequireCompany() => _host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    private void RequireManage()
    {
        RequireCompany();
        if (!_host.Actor.Has(KernelRights.LookupsManage))
        {
            throw new BizException("forbidden", "fields.Error.LookupsForbidden");
        }
    }

    private static string Label(string? value, string field)
    {
        var label = value?.Trim();
        if (string.IsNullOrEmpty(label))
        {
            throw new BizException("required", "fields.Error.LabelRequired") { Field = field };
        }

        return label.Length > LookupEntry.LabelLength
            ? throw new BizException("too_long", "fields.Error.LabelTooLong", LookupEntry.LabelLength) { Field = field }
            : label;
    }

    private static string? Color(string? value)
    {
        var color = value?.Trim();
        if (string.IsNullOrEmpty(color))
        {
            return null;
        }

        return ColorPattern().IsMatch(color) ? color.ToLowerInvariant() : throw new BizException("invalid", "fields.Error.Color") { Field = nameof(LookupValueInput.Color) };
    }

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;

    private static BizException NotFound() => new("not_found", "fields.Error.NotFound");
}
