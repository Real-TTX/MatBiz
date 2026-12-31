using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Editions;

/// <summary>
/// An industry (edition) as its file says it (ARCHITECTURE 4.5, K-06): <c>src/MatBiz.Kernel/Editions/&lt;id&gt;.json</c>, embedded in the
/// assembly. The head (<c>id</c>, <c>version</c>, <c>icon</c>, <c>order</c>, <c>sample</c>) and the sections, each one the
/// <see cref="JsonElement"/> its step reads (<see cref="IEditionStep"/>). Name and short text are in the text catalogue
/// (<c>editions.&lt;id&gt;.Name</c>, <c>.Text</c>). <see cref="Read"/> takes any text; <see cref="EditionRules.Problems"/> says what is wrong.
/// </summary>
public sealed class EditionFile
{
    private EditionFile(string source, string id, int version, string icon, int order, string? sample, IReadOnlyList<KeyValuePair<string, JsonElement>> sections, IReadOnlyList<string> readProblems)
    {
        Source = source;
        Id = id;
        Version = version;
        Icon = icon;
        Order = order;
        Sample = sample;
        Sections = sections;
        ReadProblems = readProblems;
        Modules = ReadModules(Section(EditionRules.Modules));
        Terms = ReadTerms(Section(EditionRules.Terms));
        AreaOrder = ReadAreaOrder(Section(EditionRules.Menu));
        MenuWithout = ReadWithout(Section(EditionRules.Menu));
        MenuFirst = ReadFirst(Section(EditionRules.Menu));
        MenuMoved = ReadMoved(Section(EditionRules.Menu));
    }

    /// <summary>Where the file came from (<c>handel.json</c>).</summary>
    public string Source { get; }

    /// <summary>The id: lower case, German (<c>handel</c>, <c>dienstleistung</c>, <c>handwerk</c>).</summary>
    public string Id { get; }

    /// <summary>The version: rises with every change of the file.</summary>
    public int Version { get; }

    /// <summary>An icon of the MatUi sprite.</summary>
    public string Icon { get; }

    /// <summary>The place among the industries: lower first.</summary>
    public int Order { get; }

    /// <summary>The key of the sample company (<c>klangwerk</c>): a note for <c>--demo</c>; applying never makes sample data.</summary>
    public string? Sample { get; }

    /// <summary>The sections in the order of the file (each one a copy that lives as long as this object).</summary>
    public IReadOnlyList<KeyValuePair<string, JsonElement>> Sections { get; }

    /// <summary>What was wrong while reading (not JSON, a head of the wrong kind); <see cref="EditionRules.Problems"/> adds them.</summary>
    public IReadOnlyList<string> ReadProblems { get; }

    /// <summary>The text key of the name.</summary>
    public string NameKey => NameKeyOf(Id);

    /// <summary>The text key of the short text.</summary>
    public string TextKey => TextKeyOf(Id);

    /// <summary>The section <c>modules</c>, read.</summary>
    public EditionModules Modules { get; }

    /// <summary>The section <c>terms</c>, read: language → text key → term.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Terms { get; }

    /// <summary>The order of the areas of the menu (<c>menu.areaOrder</c>); null when the file names none (or not all four).</summary>
    public IReadOnlyList<ModuleArea>? AreaOrder { get; }

    /// <summary>
    /// What the menu leaves out while a module is off (<c>menu.without</c>): module → the text keys of the entries, of whichever module they are
    /// ("Lieferscheine" without the stock). Only the menu: the pages and the rights stay.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> MenuWithout { get; }

    /// <summary>
    /// The entries that stand first in their area, in this order (<c>menu.first</c>), by their text keys, of whichever module they are. The others follow in the order
    /// of their modules.
    /// </summary>
    public IReadOnlyList<string> MenuFirst { get; }

    /// <summary>The entries that stand in another area than the one of their module (<c>menu.move</c>: area → entries): entry → area.</summary>
    public IReadOnlyDictionary<string, ModuleArea> MenuMoved { get; }

    /// <summary>The text key of the name of the industry <paramref name="id"/>.</summary>
    public static string NameKeyOf(string id) => "editions." + id + ".Name";

    /// <summary>The text key of the short text of the industry <paramref name="id"/>.</summary>
    public static string TextKeyOf(string id) => "editions." + id + ".Text";

    /// <summary>The section <paramref name="name"/>; null when the file has none.</summary>
    public JsonElement? Section(string name)
    {
        foreach (var (key, value) in Sections)
        {
            if (key == name)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>The term of <paramref name="key"/> in <paramref name="language"/>; null when the industry has none.</summary>
    public string? Term(string key, string language) =>
        Terms.TryGetValue(language, out var terms) && terms.TryGetValue(key, out var term) ? term : null;

    /// <summary>Reads <paramref name="json"/> (from <paramref name="source"/>); never throws, what is wrong lands in <see cref="ReadProblems"/>.</summary>
    public static EditionFile Read(string source, string json)
    {
        ArgumentNullException.ThrowIfNull(source);
        var problems = new List<string>();
        string id = string.Empty, icon = "layers";
        int version = 0, order = 100;
        string? sample = null;
        var sections = new List<KeyValuePair<string, JsonElement>>();
        try
        {
            using var document = JsonDocument.Parse(json ?? string.Empty, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems.Add("the file is no JSON object");
            }
            else
            {
                foreach (var property in root.EnumerateObject())
                {
                    switch (property.Name)
                    {
                        case "id":
                            id = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : string.Empty;
                            break;
                        case "version":
                            if (!property.Value.TryGetInt32Safe(out version))
                            {
                                problems.Add("'version' is no whole number");
                            }

                            break;
                        case "icon":
                            icon = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() ?? string.Empty : string.Empty;
                            break;
                        case "order":
                            if (!property.Value.TryGetInt32Safe(out order))
                            {
                                problems.Add("'order' is no whole number");
                            }

                            break;
                        case "sample":
                            sample = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                            if (sample is null && property.Value.ValueKind != JsonValueKind.Null)
                            {
                                problems.Add("'sample' is no text");
                            }

                            break;
                        default:
                            sections.Add(new(property.Name, property.Value.Clone()));
                            break;
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            problems.Add("the file is no valid JSON: " + ex.Message);
        }

        return new EditionFile(source, id, version, icon, order, sample, sections, problems);
    }

    public override string ToString() => Id + " (" + Source + ")";

    private static EditionModules ReadModules(JsonElement? section)
    {
        if (section is not { ValueKind: JsonValueKind.Object } modules)
        {
            return new EditionModules([], []);
        }

        return new EditionModules(Strings(modules, "on"), Strings(modules, "recommended"));

        static IReadOnlyList<string> Strings(JsonElement parent, string name) =>
            parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? [.. list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Distinct(StringComparer.Ordinal)]
                : [];
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ReadTerms(JsonElement? section)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        if (section is not { ValueKind: JsonValueKind.Object } terms)
        {
            return result;
        }

        foreach (var language in terms.EnumerateObject().Where(l => l.Value.ValueKind == JsonValueKind.Object))
        {
            result[BizLanguages.Normalize(language.Name)] = language.Value.EnumerateObject()
                .Where(t => t.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.Value.GetString()))
                .GroupBy(t => t.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Last().Value.GetString()!, StringComparer.Ordinal);
        }

        return result;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadWithout(JsonElement? section)
    {
        if (section is not { ValueKind: JsonValueKind.Object } menu || menu.Get(EditionRules.Without) is not { ValueKind: JsonValueKind.Object } without)
        {
            return new Dictionary<string, IReadOnlyList<string>>();
        }

        return without.EnumerateObject()
            .Where(m => m.Value.ValueKind == JsonValueKind.Array)
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                IReadOnlyList<string> (g) => [.. g.SelectMany(m => m.Value.EnumerateArray()).Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Distinct(StringComparer.Ordinal)],
                StringComparer.Ordinal);
    }

    private static IReadOnlyList<string> ReadFirst(JsonElement? section) =>
        section is { ValueKind: JsonValueKind.Object } menu && menu.Get(EditionRules.First) is { ValueKind: JsonValueKind.Array } first
            ? [.. first.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Distinct(StringComparer.Ordinal)]
            : [];

    private static IReadOnlyDictionary<string, ModuleArea> ReadMoved(JsonElement? section)
    {
        var moved = new Dictionary<string, ModuleArea>(StringComparer.Ordinal);
        if (section is not { ValueKind: JsonValueKind.Object } menu || menu.Get(EditionRules.Move) is not { ValueKind: JsonValueKind.Object } move)
        {
            return moved;
        }

        foreach (var target in move.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.Array))
        {
            if (EditionRules.TryArea(target.Name, out var area))
            {
                foreach (var entry in target.Value.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String))
                {
                    moved[entry.GetString()!] = area;
                }
            }
        }

        return moved;
    }

    private static IReadOnlyList<ModuleArea>? ReadAreaOrder(JsonElement? section)
    {
        if (section is not { ValueKind: JsonValueKind.Object } menu
            || !menu.TryGetProperty(EditionRules.AreaOrder, out var order)
            || order.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var areas = new List<ModuleArea>();
        foreach (var name in order.EnumerateArray())
        {
            if (name.ValueKind != JsonValueKind.String || !EditionRules.TryArea(name.GetString(), out var area) || areas.Contains(area))
            {
                return null;
            }

            areas.Add(area);
        }

        return areas.Count == Enum.GetValues<ModuleArea>().Length ? areas : null;
    }
}

/// <summary>The section <c>modules</c> of an industry.</summary>
/// <param name="On">The modules applying switches on (with what they require).</param>
/// <param name="Recommended">The modules the page "Module" marks as recommended while the industry is the company's.</param>
public sealed record EditionModules(IReadOnlyList<string> On, IReadOnlyList<string> Recommended);

/// <summary>Small readers of JSON values.</summary>
internal static class EditionJson
{
    /// <summary>A whole number that fits an <see cref="int"/>.</summary>
    public static bool TryGetInt32Safe(this JsonElement element, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    /// <summary>
    /// A text per language (<c>{ "de": "Gäste", "en": "Guests" }</c>, or one text for all) in <paramref name="language"/>, else German, else
    /// the first; null when there is none.
    /// </summary>
    public static string? Localized(JsonElement? element, string language)
    {
        if (element is not { } value)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? first = null;
        foreach (var text in value.EnumerateObject().Where(t => t.Value.ValueKind == JsonValueKind.String))
        {
            if (text.Name == language)
            {
                return text.Value.GetString();
            }

            first ??= text.Value.GetString();
        }

        return value.TryGetProperty(BizLanguages.Default, out var german) && german.ValueKind == JsonValueKind.String ? german.GetString() : first;
    }

    /// <summary>The property <paramref name="name"/> of an object; null when there is none.</summary>
    public static JsonElement? Get(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    /// <summary>The text of the property <paramref name="name"/>; null when it is no text.</summary>
    public static string? GetText(this JsonElement element, string name) =>
        element.Get(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>A scalar as the text a setting stores: a text as it is, a number as written, true and false.</summary>
    public static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => null,
    };
}
