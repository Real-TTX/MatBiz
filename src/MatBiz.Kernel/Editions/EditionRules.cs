using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Editions;

/// <summary>What the check of an industry knows besides the file: which texts the catalogue has.</summary>
/// <param name="HasText">Whether the catalogue has a key in a language (exactly, without falling back to another language).</param>
public sealed record EditionKnown(Func<string, string, bool> HasText)
{
    /// <summary>The text catalogue of the application (<see cref="TextCatalog.Has"/>).</summary>
    public static EditionKnown Catalog { get; } = new(TextCatalog.Has);
}

/// <summary>
/// The format of an industry and its check (K-06), as pure functions. A file with a problem is not offered and breaks the test
/// <c>EditionFileTests.Every_edition_file_is_valid</c>. A module, a kind of record, a number range or a tile that does not exist (yet) is no
/// problem: the preview names it "not available yet" and applying leaves it out, so an industry can come before its extensions.
/// </summary>
public static class EditionRules
{
    /// <summary>Modules: <c>on</c> (switched on) and <c>recommended</c> (marked on the page "Module").</summary>
    public const string Modules = "modules";

    /// <summary>Per language a text key → a term (<c>"contacts.Title": "Gäste"</c>).</summary>
    public const string Terms = "terms";

    /// <summary>The menu: <c>areaOrder</c>, <c>without</c>, <c>first</c> and <c>move</c>.</summary>
    public const string Menu = "menu";

    /// <summary>The value lists: list → label and values.</summary>
    public const string Lookups = "lookups";

    /// <summary>The custom fields.</summary>
    public const string Fields = "fields";

    /// <summary>Settings: <c>&lt;module&gt;.&lt;key&gt;</c> → value.</summary>
    public const string Settings = "settings";

    /// <summary>Number range → pattern (the step of K-08).</summary>
    public const string Numbers = "numbers";

    /// <summary>The tiles of the home page in their order (the step of K-18).</summary>
    public const string Home = "home";

    /// <summary>The tax profile (the step of S-01).</summary>
    public const string Tax = "tax";

    /// <summary>Templates of documents (the step of V-07).</summary>
    public const string Templates = "templates";

    /// <summary>The key of the order of the areas in <see cref="Menu"/>.</summary>
    public const string AreaOrder = "areaOrder";

    /// <summary>The key of the entries <see cref="Menu"/> leaves out while a module is off: module → text keys of entries.</summary>
    public const string Without = "without";

    /// <summary>The key of the entries of <see cref="Menu"/> that stand first in their area: a list of text keys of entries.</summary>
    public const string First = "first";

    /// <summary>The key of the entries <see cref="Menu"/> shows in another area than the one of their module: area → text keys of entries.</summary>
    public const string Move = "move";

    /// <summary>The longest id of an industry (<c>CompanyEdition.EditionId</c>).</summary>
    public const int IdLength = 40;

    /// <summary>Every section there is, in the order they are applied.</summary>
    public static IReadOnlyList<string> Sections { get; } = [Modules, Lookups, Fields, Settings, Numbers, Home, Tax, Templates, Terms, Menu];

    /// <summary>The keys of the head.</summary>
    public static IReadOnlyList<string> Head { get; } = ["id", "version", "icon", "order", "sample"];

    /// <summary>The area of a name of the file (<c>sales</c>, <c>goods</c>, <c>finance</c>, <c>operations</c>; case ignored).</summary>
    public static bool TryArea(string? name, out ModuleArea area) =>
        Enum.TryParse(name, ignoreCase: true, out area) && Enum.IsDefined(area) && !int.TryParse(name, out _);

    /// <summary>The name of an area in a file.</summary>
    public static string NameOf(ModuleArea area) => area.ToString().ToLowerInvariant();

    /// <summary>Everything wrong with <paramref name="edition"/>, as sentences; empty when all is well.</summary>
    public static IReadOnlyList<string> Problems(EditionFile edition, EditionKnown known)
    {
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(known);
        var problems = new List<string>(edition.ReadProblems);
        void Add(string problem) => problems.Add($"Edition '{edition.Id}' ({edition.Source}): {problem}.");

        if (!ModuleRules.IdPattern().IsMatch(edition.Id))
        {
            Add("the id must be a lower case letter, then lower case letters and digits, at most 40 characters");
        }
        else if (Path.GetFileNameWithoutExtension(edition.Source) is { Length: > 0 } file && file != edition.Id)
        {
            Add($"the id must be the name of the file ('{file}')");
        }

        if (edition.Version < 1)
        {
            Add("the version must be a whole number from 1");
        }

        if (string.IsNullOrWhiteSpace(edition.Icon))
        {
            Add("the icon must not be empty");
        }

        foreach (var language in BizLanguages.Codes)
        {
            foreach (var key in new[] { edition.NameKey, edition.TextKey })
            {
                if (!known.HasText(key, language))
                {
                    Add($"the text '{key}' is missing in '{language}'");
                }
            }
        }

        foreach (var (name, value) in edition.Sections)
        {
            switch (name)
            {
                case Modules:
                    CheckModules(value, Add);
                    break;
                case Terms:
                    CheckTerms(value, known, Add);
                    break;
                case Menu:
                    CheckMenu(value, known, Add);
                    break;
                case Lookups:
                    CheckLookups(value, Add);
                    break;
                case Fields:
                    CheckFields(value, Add);
                    break;
                case Settings:
                    CheckSettings(value, Add);
                    break;
                case Numbers or Home or Tax or Templates:
                    // the step of the package that owns the section reads it; an entry it does not know is "not available"
                    break;
                default:
                    Add($"the section '{name}' is unknown (known: {string.Join(", ", Head.Concat(Sections))})");
                    break;
            }
        }

        foreach (var twice in edition.Sections.GroupBy(s => s.Key, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            Add($"the section '{twice.Key}' is there {twice.Count()} times");
        }

        return problems;
    }

    private static void CheckModules(JsonElement section, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add("'modules' must be an object with 'on' and 'recommended'");
            return;
        }

        foreach (var property in section.EnumerateObject())
        {
            if (property.Name is not ("on" or "recommended"))
            {
                add($"'modules.{property.Name}' is unknown (known: on, recommended)");
                continue;
            }

            if (property.Value.ValueKind != JsonValueKind.Array)
            {
                add($"'modules.{property.Name}' must be a list of ids");
                continue;
            }

            foreach (var id in property.Value.EnumerateArray())
            {
                if (id.ValueKind != JsonValueKind.String || !ModuleRules.IdPattern().IsMatch(id.GetString()!))
                {
                    add($"'modules.{property.Name}' names '{id}', which is no id of a module");
                }
            }
        }
    }

    private static void CheckTerms(JsonElement section, EditionKnown known, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add("'terms' must be an object: language → text key → term");
            return;
        }

        foreach (var language in section.EnumerateObject())
        {
            if (!BizLanguages.Codes.Contains(language.Name, StringComparer.Ordinal))
            {
                add($"'terms.{language.Name}' is no language ({string.Join(", ", BizLanguages.Codes)})");
                continue;
            }

            if (language.Value.ValueKind != JsonValueKind.Object)
            {
                add($"'terms.{language.Name}' must be an object: text key → term");
                continue;
            }

            foreach (var term in language.Value.EnumerateObject())
            {
                if (term.Value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(term.Value.GetString()))
                {
                    add($"the term of '{term.Name}' in '{language.Name}' must be a text");
                }
                else if (!known.HasText(term.Name, language.Name))
                {
                    add($"the term '{term.Name}' in '{language.Name}' is no key of the text catalogue");
                }
            }
        }
    }

    private static void CheckMenu(JsonElement section, EditionKnown known, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add("'menu' must be an object with 'areaOrder', 'without', 'first' and 'move'");
            return;
        }

        foreach (var property in section.EnumerateObject())
        {
            if (property.Name == Without)
            {
                CheckWithout(property.Value, known, add);
                continue;
            }

            if (property.Name == First)
            {
                CheckFirst(property.Value, known, add);
                continue;
            }

            if (property.Name == Move)
            {
                CheckMove(property.Value, known, add);
                continue;
            }

            if (property.Name != AreaOrder)
            {
                add($"'menu.{property.Name}' is unknown (known: {AreaOrder}, {Without}, {First}, {Move})");
                continue;
            }

            var names = property.Value.ValueKind == JsonValueKind.Array
                ? property.Value.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).ToList()
                : null;
            var areas = names?.Select(n => TryArea(n, out var a) ? a : (ModuleArea?)null).ToList();
            var all = Enum.GetValues<ModuleArea>();
            if (areas is null || areas.Any(a => a is null) || areas.Count != all.Length || areas.Distinct().Count() != all.Length)
            {
                add($"'menu.{AreaOrder}' must name each of the four areas once ({string.Join(", ", all.Select(NameOf))})");
            }
        }
    }

    private static void CheckFirst(JsonElement section, EditionKnown known, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Array)
        {
            add($"'menu.{First}' must be a list of text keys of entries of the menu");
            return;
        }

        foreach (var entry in section.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String || !BizLanguages.Codes.All(l => known.HasText(entry.GetString()!, l)))
            {
                add($"'menu.{First}' names '{entry}', which is no key of the text catalogue");
            }
        }
    }

    private static void CheckMove(JsonElement section, EditionKnown known, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add($"'menu.{Move}' must be an object: area → text keys of entries of the menu");
            return;
        }

        foreach (var target in section.EnumerateObject())
        {
            if (!TryArea(target.Name, out _))
            {
                add($"'menu.{Move}' names '{target.Name}', which is no area");
            }

            if (target.Value.ValueKind != JsonValueKind.Array)
            {
                add($"'menu.{Move}.{target.Name}' must be a list of text keys");
                continue;
            }

            foreach (var entry in target.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String || !BizLanguages.Codes.All(l => known.HasText(entry.GetString()!, l)))
                {
                    add($"'menu.{Move}.{target.Name}' names '{entry}', which is no key of the text catalogue");
                }
            }
        }
    }

    private static void CheckWithout(JsonElement section, EditionKnown known, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add($"'menu.{Without}' must be an object: module → text keys of entries of the menu");
            return;
        }

        foreach (var module in section.EnumerateObject())
        {
            if (!ModuleRules.IdPattern().IsMatch(module.Name))
            {
                add($"'menu.{Without}' names '{module.Name}', which is no id of a module");
            }

            if (module.Value.ValueKind != JsonValueKind.Array)
            {
                add($"'menu.{Without}.{module.Name}' must be a list of text keys");
                continue;
            }

            foreach (var entry in module.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String || !BizLanguages.Codes.All(l => known.HasText(entry.GetString()!, l)))
                {
                    add($"'menu.{Without}.{module.Name}' names '{entry}', which is no key of the text catalogue");
                }
            }
        }
    }

    private static void CheckLookups(JsonElement section, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add("'lookups' must be an object: list → { label, values }");
            return;
        }

        foreach (var list in section.EnumerateObject())
        {
            var own = list.Name.StartsWith(LookupList.OwnPrefix, StringComparison.Ordinal);
            if (own ? !LookupService.KeyPattern().IsMatch(list.Name[LookupList.OwnPrefix.Length..]) : !list.Name.Contains('.', StringComparison.Ordinal))
            {
                add($"'lookups.{list.Name}' is no key of a value list ('<module>.<list>' or '{LookupList.OwnPrefix}<key>')");
            }

            if (list.Value.ValueKind != JsonValueKind.Object || list.Value.Get("values") is not { ValueKind: JsonValueKind.Array } values)
            {
                add($"'lookups.{list.Name}' must be an object with 'values'");
                continue;
            }

            if (own)
            {
                CheckLabel(list.Value.Get("label"), $"lookups.{list.Name}.label", add);
            }

            foreach (var value in values.EnumerateArray())
            {
                var key = value.GetText("key");
                if (key is null || !LookupService.KeyPattern().IsMatch(key))
                {
                    add($"a value of 'lookups.{list.Name}' has no valid 'key' (lower case letters, digits, '_' and '-')");
                    continue;
                }

                CheckLabel(value.Get("label"), $"lookups.{list.Name}.{key}.label", add);
            }
        }
    }

    private static void CheckFields(JsonElement section, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Array)
        {
            add("'fields' must be a list of fields");
            return;
        }

        var index = 0;
        foreach (var field in section.EnumerateArray())
        {
            var at = $"fields[{index++}]";
            if (field.ValueKind != JsonValueKind.Object)
            {
                add($"'{at}' must be an object");
                continue;
            }

            var record = field.GetText("record");
            var key = field.GetText("key");
            if (record is null || !record.Contains('.', StringComparison.Ordinal))
            {
                add($"'{at}.record' must name a kind of record ('<module>.<kind>')");
            }

            if (key is null || !LookupService.KeyPattern().IsMatch(key))
            {
                add($"'{at}.key' must be a key (lower case letters, digits, '_' and '-')");
            }

            if (!Enum.TryParse<CustomFieldType>(field.GetText("type"), ignoreCase: false, out var type) || !Enum.IsDefined(type))
            {
                add($"'{at}.type' must be one of {string.Join(", ", Enum.GetNames<CustomFieldType>())}");
            }
            else if (type is CustomFieldType.Select or CustomFieldType.MultiSelect && field.GetText("lookup") is null)
            {
                add($"'{at}.lookup' must name the value list of the choice");
            }
            else if (type == CustomFieldType.Reference)
            {
                add($"'{at}': an industry brings no reference fields");
            }

            CheckLabel(field.Get("label"), at + ".label", add);
            if (field.Get("section") is { } part)
            {
                CheckLabel(part, at + ".section", add);
            }
        }
    }

    private static void CheckSettings(JsonElement section, Action<string> add)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            add("'settings' must be an object: '<module>.<key>' → value");
            return;
        }

        foreach (var setting in section.EnumerateObject())
        {
            if (setting.Name.IndexOf('.', StringComparison.Ordinal) is <= 0)
            {
                add($"'settings.{setting.Name}' must be '<module>.<key>'");
            }

            if (EditionJson.Scalar(setting.Value) is null)
            {
                add($"'settings.{setting.Name}' must be a text, a number, true or false");
            }
        }
    }

    /// <summary>A label: a text per language with every language, or one text.</summary>
    private static void CheckLabel(JsonElement? label, string at, Action<string> add)
    {
        switch (label)
        {
            case { ValueKind: JsonValueKind.String } text when !string.IsNullOrWhiteSpace(text.GetString()):
                return;
            case { ValueKind: JsonValueKind.Object } texts:
                foreach (var language in BizLanguages.Codes)
                {
                    if (texts.GetText(language) is not { Length: > 0 })
                    {
                        add($"'{at}' has no text in '{language}'");
                    }
                }

                return;
            default:
                add($"'{at}' must be a text per language ({string.Join(", ", BizLanguages.Codes)})");
                return;
        }
    }
}
