using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// What <see cref="EditionService"/> tells the kernel's own steps about the run (scoped): the language the company's values are laid out in,
/// the modules the section <c>modules</c> switches on (so the preview of the settings of such a module says what applying does) and the
/// industry the company has now.
/// </summary>
internal sealed class EditionRun
{
    /// <summary>The language of the company (<c>Company.Language</c>).</summary>
    public string Language { get; set; } = BizLanguages.Default;

    /// <summary>The modules that are on, or that applying switches on.</summary>
    public HashSet<string> WillBeOn { get; } = new(StringComparer.Ordinal);

    /// <summary>The company's industry before this run; null for none, empty for own choice.</summary>
    public string? Current { get; set; }

    /// <summary>The industry that is previewed or applied; null for own choice.</summary>
    public EditionFile? Target { get; set; }

    /// <summary>The language of <paramref name="companyId"/>.</summary>
    public static async Task<string> LanguageOfAsync(KernelDbContext db, long companyId, CancellationToken ct) =>
        BizLanguages.Normalize(await db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => c.Language).FirstOrDefaultAsync(ct));
}

/// <summary>Several things a step could not do; the rest of the step stays done.</summary>
internal sealed class EditionStepException(IReadOnlyList<EditionProblemDto> problems)
    : Exception(string.Join(" ", problems.Select(p => p.Message)))
{
    public IReadOnlyList<EditionProblemDto> Problems { get; } = problems;
}

/// <summary>
/// The section <c>modules</c>: switches on what <c>on</c> names, with what it requires, those required first; never switches off. A module
/// that is on already is <c>Skip</c>, one that is not installed <c>Unavailable</c>; a core module the industry does not need is listed as
/// <c>Unused</c> (its value <c>on</c> or <c>off</c>) and stays as it is.
/// </summary>
internal sealed class ModulesEditionStep(IBizHost host, IModules modules, ModuleSwitchService switches, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Modules;

    public Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<EditionChangeDto>>(Plan(section));

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var problems = new List<EditionProblemDto>();
        foreach (var change in Plan(section).Where(c => c.Kind == EditionChangeKind.SwitchOn))
        {
            try
            {
                await switches.EnableAsync(change.Key, withRequirements: true, ct);
            }
            catch (BizException ex)
            {
                problems.Add(new EditionProblemDto(Section, change.Key, Text.In(host.Actor.Language, ex.TextKey, [.. ex.Args])));
            }
        }

        if (problems.Count > 0)
        {
            throw new EditionStepException(problems);
        }
    }

    /// <summary>The changes of <c>on</c> in the order of the register (what others need first), then what is missing, then the unused core modules.</summary>
    private List<EditionChangeDto> Plan(JsonElement section)
    {
        var company = host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        var language = host.Actor.Language;
        var on = section.ValueKind == JsonValueKind.Object && section.Get("on") is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Distinct(StringComparer.Ordinal).ToList()
            : [];

        var wanted = new HashSet<string>(StringComparer.Ordinal);
        var open = new Stack<string>(on.Where(id => modules.Find(id) is not null));
        while (open.TryPop(out var id))
        {
            if (modules.Find(id) is { } module && wanted.Add(id))
            {
                foreach (var required in module.Requires)
                {
                    open.Push(required);
                }
            }
        }

        var plan = new List<EditionChangeDto>();
        foreach (var module in modules.All.Where(m => wanted.Contains(m.Id)))
        {
            var isOn = modules.IsOn(module.Id, company);
            plan.Add(new EditionChangeDto(Section, isOn ? EditionChangeKind.Skip : EditionChangeKind.SwitchOn, module.Id, Name(module, language)));
            run.WillBeOn.Add(module.Id);
        }

        plan.AddRange(on.Where(id => modules.Find(id) is null).Select(id => new EditionChangeDto(Section, EditionChangeKind.Unavailable, id, TextCatalog.Find(id + ".Module.Name", language))));
        foreach (var module in modules.All.Where(m => m.Tier == ModuleTier.Core && !wanted.Contains(m.Id)))
        {
            var isOn = modules.IsOn(module.Id, company);
            plan.Add(new EditionChangeDto(Section, EditionChangeKind.Unused, module.Id, Name(module, language), isOn ? "on" : "off"));
            if (isOn)
            {
                run.WillBeOn.Add(module.Id);
            }
        }

        // the extensions that are on stay on as well
        run.WillBeOn.UnionWith(modules.On(company).Select(m => m.Id));
        return plan;
    }

    private static string Name(ModuleManifest module, string language) => Text.In(language, module.Module.NameKey);
}

/// <summary>
/// The section <c>terms</c>: no data, the terms hold while the industry is the company's (<see cref="IEditionTerms"/>). The preview lists the
/// terms in the reader's language: <c>Set</c>, or <c>Skip</c> when the company's industry says the same already.
/// </summary>
internal sealed class TermsEditionStep(IBizHost host, EditionCatalog catalog, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Terms;

    public Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct)
    {
        var language = BizLanguages.Normalize(host.Actor.Language);
        var current = catalog.Find(run.Current);
        var plan = new List<EditionChangeDto>();
        if (section.Get(language) is { ValueKind: JsonValueKind.Object } terms)
        {
            foreach (var term in terms.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.String))
            {
                var value = term.Value.GetString();
                var same = current?.Term(term.Name, language) == value;
                plan.Add(new EditionChangeDto(Section, same ? EditionChangeKind.Skip : EditionChangeKind.Set, term.Name, TextCatalog.FindInCatalog(term.Name, language), value));
            }
        }

        return Task.FromResult<IReadOnlyList<EditionChangeDto>>(plan);
    }

    public Task ApplyAsync(JsonElement section, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// The section <c>menu</c>: the order of the areas, the entries that stand first in theirs or in another one and what the menu leaves out while a module is off, all while the industry is
/// the company's (<see cref="EditionMenuAreas"/>). The preview names the entries of a module that is, and stays, off (key <c>without:&lt;module&gt;</c>).
/// </summary>
internal sealed class MenuEditionStep(IBizHost host, IModules modules, EditionCatalog catalog, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Menu;

    /// <summary>A text as the menu says it once the industry is applied: its own term, else the one of the catalogue, never the term of the industry the company has now.</summary>
    private string Word(string key) =>
        run.Target is { } target ? target.Term(key, host.Actor.Language) ?? TextCatalog.FindInCatalog(key, host.Actor.Language) ?? key : Text.In(host.Actor.Language, key);

    public Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct)
    {
        var plan = new List<EditionChangeDto>();
        if (section.Get(EditionRules.AreaOrder) is { ValueKind: JsonValueKind.Array } order)
        {
            var areas = order.EnumerateArray().Select(e => EditionRules.TryArea(e.GetString(), out var a) ? a : (ModuleArea?)null).OfType<ModuleArea>().ToList();
            var same = catalog.Find(run.Current)?.AreaOrder is { } current && current.SequenceEqual(areas);
            var words = string.Join(", ", areas.Select(a => Word("kernel.Area." + a)));
            plan.Add(new EditionChangeDto(Section, same ? EditionChangeKind.Skip : EditionChangeKind.Set, EditionRules.AreaOrder, Text.In(host.Actor.Language, "editions.Menu.Areas"), words));
        }

        if (section.Get(EditionRules.First) is { ValueKind: JsonValueKind.Array } first)
        {
            var entries = first.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
            var same = catalog.Find(run.Current)?.MenuFirst is { Count: > 0 } current && current.SequenceEqual(entries);
            plan.Add(new EditionChangeDto(
                Section,
                same ? EditionChangeKind.Skip : EditionChangeKind.Set,
                EditionRules.First,
                Text.In(host.Actor.Language, "editions.Menu.First"),
                string.Join(", ", entries.Select(Word))));
        }

        if (section.Get(EditionRules.Move) is { ValueKind: JsonValueKind.Object } move)
        {
            foreach (var target in move.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.Array && EditionRules.TryArea(t.Name, out _)))
            {
                _ = EditionRules.TryArea(target.Name, out var area);
                var entries = target.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                var same = catalog.Find(run.Current)?.MenuMoved is { } moved && entries.All(e => moved.TryGetValue(e, out var now) && now == area);
                plan.Add(new EditionChangeDto(
                    Section,
                    same ? EditionChangeKind.Skip : EditionChangeKind.Set,
                    EditionRules.Move + ":" + target.Name,
                    Text.In(host.Actor.Language, "editions.Menu.Move", Word("kernel.Area." + area)),
                    string.Join(", ", entries.Select(Word))));
            }
        }

        // what the industry before moved and this one does not goes back to the area of its module
        if (run.Target is { } next && catalog.Find(run.Current)?.MenuMoved is { Count: > 0 } before)
        {
            var back = before.Keys.Where(e => !next.MenuMoved.ContainsKey(e))
                .Select(e => (Entry: e, Module: modules.All.FirstOrDefault(m => run.WillBeOn.Contains(m.Id) && m.Of<MenuEntry>().Any(x => x.TitleKey == e))))
                .Where(x => x.Module is not null)
                .GroupBy(x => x.Module!.Module.Area);
            plan.AddRange(back.Select(g => new EditionChangeDto(
                Section,
                EditionChangeKind.Set,
                EditionRules.Move + ":" + g.Key.ToString().ToLowerInvariant(),
                Text.In(host.Actor.Language, "editions.Menu.Move", Word("kernel.Area." + g.Key)),
                string.Join(", ", g.Select(x => Word(x.Entry))))));
        }

        if (section.Get(EditionRules.Without) is { ValueKind: JsonValueKind.Object } without)
        {
            foreach (var module in without.EnumerateObject().Where(m => m.Value.ValueKind == JsonValueKind.Array && !run.WillBeOn.Contains(m.Name)))
            {
                var entries = module.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList();
                var same = catalog.Find(run.Current)?.MenuWithout.GetValueOrDefault(module.Name) is { } current && current.SequenceEqual(entries);
                var name = modules.Find(module.Name) is { } known ? Text.In(host.Actor.Language, known.Module.NameKey) : module.Name;
                plan.Add(new EditionChangeDto(
                    Section,
                    same ? EditionChangeKind.Skip : EditionChangeKind.Set,
                    EditionRules.Without + ":" + module.Name,
                    Text.In(host.Actor.Language, "editions.Menu.Without", name),
                    string.Join(", ", entries.Select(Word))));
            }
        }

        return Task.FromResult<IReadOnlyList<EditionChangeDto>>(plan);
    }

    public Task ApplyAsync(JsonElement section, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// The section <c>lookups</c>: list → <c>{ "label": …, "values": [ { "key": …, "label": { "de": …, "en": … } } ] }</c>. Adds the values a
/// list lacks (in the company's language) through <see cref="LookupService.EnsureAsync"/>; a value the company has keeps its label, order
/// and state (<c>Skip</c>). A list no installed module declares is <c>Unavailable</c>; an own list (<c>custom.*</c>) is made when missing.
/// Keys: <c>list</c> for a new own list, <c>list:value</c> for a value.
/// </summary>
internal sealed class LookupsEditionStep(IModules modules, LookupService lookups, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Lookups;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        [.. (await PlanAsync(section, ct)).SelectMany(l => l.Changes)];

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        foreach (var list in await PlanAsync(section, ct))
        {
            if (list.Values.Count > 0)
            {
                await lookups.EnsureAsync(list.Key, list.Values, list.Label, ct);
            }
        }
    }

    private async Task<List<(string Key, string? Label, List<LookupValueInput> Values, List<EditionChangeDto> Changes)>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        var plan = new List<(string, string?, List<LookupValueInput>, List<EditionChangeDto>)>();
        if (section.ValueKind != JsonValueKind.Object)
        {
            return plan;
        }

        var language = run.Language;
        foreach (var list in section.EnumerateObject())
        {
            var changes = new List<EditionChangeDto>();
            var values = new List<LookupValueInput>();
            var own = list.Name.StartsWith(LookupList.OwnPrefix, StringComparison.Ordinal);
            var label = EditionJson.Localized(list.Value.Get("label"), language);
            if (!own && !modules.AllContributions<LookupDefinition>().Any(d => d.Key == list.Name))
            {
                changes.Add(new EditionChangeDto(Section, EditionChangeKind.Unavailable, list.Name, label));
                plan.Add((list.Name, label, values, changes));
                continue;
            }

            var existing = (await lookups.ValuesAsync(list.Name, includeInactive: true, ct)).Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
            if (own && existing.Count == 0 && await lookups.GetListAsync(list.Name, ct) is null)
            {
                changes.Add(new EditionChangeDto(Section, EditionChangeKind.Create, list.Name, label ?? list.Name));
            }

            foreach (var value in list.Value.Get("values") is { ValueKind: JsonValueKind.Array } items ? items.EnumerateArray() : [])
            {
                var key = value.GetText("key");
                var text = EditionJson.Localized(value.Get("label"), language);
                if (key is null || text is null)
                {
                    continue;
                }

                var isNew = existing.Add(key);
                changes.Add(new EditionChangeDto(Section, isNew ? EditionChangeKind.Create : EditionChangeKind.Skip, list.Name + ":" + key, text));
                if (isNew)
                {
                    values.Add(new LookupValueInput(key, text));
                }
            }

            plan.Add((list.Name, label, values, changes));
        }

        return plan;
    }
}

/// <summary>
/// The section <c>fields</c>: a list of <c>{ "record", "key", "type", "label", "lookup", "section", "required" }</c>. Adds a field the kind of
/// record lacks through <see cref="CustomFieldService.EnsureAsync"/>; one the company has stays exactly as it is (<c>Skip</c>). A kind of
/// record no installed module declares is <c>Unavailable</c>. Key of a change: <c>record:key</c>.
/// </summary>
internal sealed class FieldsEditionStep(IModules modules, CustomFieldService fields, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Fields;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        [.. (await PlanAsync(section, ct)).Select(p => p.Change)];

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        foreach (var (change, input) in await PlanAsync(section, ct))
        {
            if (change.Kind == EditionChangeKind.Create && input is not null)
            {
                await fields.EnsureAsync(input.RecordType, input, ct);
            }
        }
    }

    private async Task<List<(EditionChangeDto Change, CustomFieldInput? Input)>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        var plan = new List<(EditionChangeDto, CustomFieldInput?)>();
        if (section.ValueKind != JsonValueKind.Array)
        {
            return plan;
        }

        var language = run.Language;
        var sortOrder = 0;
        foreach (var field in section.EnumerateArray())
        {
            var record = field.GetText("record");
            var key = field.GetText("key");
            var label = EditionJson.Localized(field.Get("label"), language);
            if (record is null || key is null || label is null || !Enum.TryParse<CustomFieldType>(field.GetText("type"), out var type))
            {
                continue;
            }

            sortOrder += 10;
            var lookup = field.GetText("lookup");
            var changeKey = record + ":" + key;
            var unknownList = lookup is not null
                && !lookup.StartsWith(LookupList.OwnPrefix, StringComparison.Ordinal)
                && !modules.AllContributions<LookupDefinition>().Any(d => d.Key == lookup);
            if (!modules.AllContributions<FieldTargetDefinition>().Any(t => t.Type == record) || unknownList)
            {
                plan.Add((new EditionChangeDto(Section, EditionChangeKind.Unavailable, changeKey, label), null));
                continue;
            }

            if (await fields.FindAsync(record, key, ct) is not null || plan.Any(p => p.Item1.Key == changeKey))
            {
                plan.Add((new EditionChangeDto(Section, EditionChangeKind.Skip, changeKey, label), null));
                continue;
            }

            var input = new CustomFieldInput
            {
                RecordType = record,
                Key = key,
                Label = label,
                Type = type,
                Section = EditionJson.Localized(field.Get("section"), language),
                SortOrder = sortOrder,
                Required = field.Get("required") is { ValueKind: JsonValueKind.True },
                LookupKey = lookup,
            };
            plan.Add((new EditionChangeDto(Section, EditionChangeKind.Create, changeKey, label), input));
        }

        return plan;
    }
}

/// <summary>
/// The section <c>settings</c>: <c>&lt;module&gt;.&lt;key&gt;</c> → value on the level of the company, through
/// <see cref="SettingsService.SaveAsync"/>, where the company has no value, or still the one its industry before set. Any other value is the
/// company's own: it stays, and the change says it (<c>Keep</c>). A setting no module declares on the level of a company, of a module that is (and stays) off, or a value its rules refuse is <c>Unavailable</c>. A change says its value in words
/// ("Tabelle", "Ja"), as the page of the settings does; what is saved is the value of the file.
/// </summary>
internal sealed class SettingsEditionStep(IBizHost host, SettingsStore store, SettingsService settings, EditionCatalog catalog, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Settings;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        [.. (await PlanAsync(section, ct)).Select(p => p.Change)];

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var problems = new List<EditionProblemDto>();
        foreach (var module in (await PlanAsync(section, ct)).Where(p => p.Change.Kind == EditionChangeKind.Set).GroupBy(p => p.Module))
        {
            var values = module.ToDictionary(p => p.Change.Key, p => p.Value, StringComparer.Ordinal);
            var result = await settings.SaveAsync(module.Key, SettingScope.Company, new SettingsInput(values), ct);
            problems.AddRange(result.Errors.Select(e => new EditionProblemDto(Section, e.Key, Text.In(host.Actor.Language, e.Value.TextKey, [.. e.Value.Args]))));
        }

        if (problems.Count > 0)
        {
            throw new EditionStepException(problems);
        }
    }

    private async Task<List<(string Module, EditionChangeDto Change, string? Value)>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        var plan = new List<(string, EditionChangeDto, string?)>();
        var company = host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        if (section.ValueKind != JsonValueKind.Object)
        {
            return plan;
        }

        var before = catalog.Find(run.Current)?.Section(Section);
        foreach (var setting in section.EnumerateObject())
        {
            var dot = setting.Name.IndexOf('.', StringComparison.Ordinal);
            var moduleId = dot > 0 ? setting.Name[..dot] : string.Empty;
            var definition = store.Definitions(moduleId).FirstOrDefault(d => d.Key == setting.Name && d.Scope == SettingScope.Company);
            var value = definition is null ? EditionJson.Scalar(setting.Value) : SettingRules.Normalize(definition, EditionJson.Scalar(setting.Value));
            var available = definition is not null
                && definition.Type != SettingType.Secret
                && (moduleId == KernelManifest.ModuleId || run.WillBeOn.Contains(moduleId))
                && value is not null
                && SettingRules.Validate([definition], new Dictionary<string, string?> { [definition.Key] = value }, companyLevel: true).Count == 0;
            var label = definition is null ? null : Text.In(host.Actor.Language, definition.LabelKey);
            var word = WordOf(definition, value);
            if (!available)
            {
                plan.Add((moduleId, new EditionChangeDto(Section, EditionChangeKind.Unavailable, setting.Name, label, word), value));
                continue;
            }

            var own = await store.LevelAsync(company, moduleId, ct);
            var now = SettingRules.Normalize(definition!, store.Plain(own.Values.GetValueOrDefault(setting.Name)));
            var given = before?.Get(setting.Name) is { } old ? SettingRules.Normalize(definition!, EditionJson.Scalar(old)) : null;
            var kind = string.IsNullOrEmpty(now) ? EditionChangeKind.Set
                : now == value ? EditionChangeKind.Skip
                : now == given ? EditionChangeKind.Set
                : EditionChangeKind.Keep;
            plan.Add((moduleId, new EditionChangeDto(Section, kind, setting.Name, label, kind == EditionChangeKind.Keep ? WordOf(definition, now) : word), value));
        }

        return plan;
    }

    /// <summary>The value in words: the label of its option, yes or no; a number and a text stay as they are.</summary>
    private string? WordOf(SettingDefinition? definition, string? value) => definition?.Type switch
    {
        SettingType.Select when definition.Options.FirstOrDefault(o => o.Value == value) is { } option => Text.In(host.Actor.Language, option.LabelKey),
        SettingType.Bool when value is "true" or "false" => Text.In(host.Actor.Language, value == "true" ? "settings.Form.Yes" : "settings.Form.No"),
        _ => value,
    };
}
