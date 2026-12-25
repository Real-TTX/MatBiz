using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace MatBiz.Kernel.Texts;

/// <summary>The languages of the interface: German (the default) and English.</summary>
public static class BizLanguages
{
    /// <summary>The language when nobody says otherwise.</summary>
    public const string Default = "de";

    /// <summary>Every language a text has to exist in.</summary>
    public static IReadOnlyList<string> Codes { get; } = ["de", "en"];

    /// <summary>Whether <paramref name="code"/> is one of <see cref="Codes"/> (case ignored).</summary>
    public static bool IsSupported(string? code) => code is not null && Codes.Contains(code, StringComparer.OrdinalIgnoreCase);

    /// <summary>The two letters of a supported language from a code like <c>en-GB</c>; <see cref="Default"/> otherwise.</summary>
    public static string Normalize(string? code)
    {
        var two = code is { Length: >= 2 } ? code[..2].ToLowerInvariant() : string.Empty;
        return IsSupported(two) ? two : Default;
    }

    /// <summary>The language of the current flow (<see cref="CultureInfo.CurrentUICulture"/>).</summary>
    public static string Current => Normalize(CultureInfo.CurrentUICulture.Name);
}

/// <summary>
/// The texts of the interface, from embedded JSON files <c>Resources/Texts/&lt;file&gt;.&lt;language&gt;.json</c> of every assembly added
/// with <see cref="AddSource"/> (MatBiz.Web for the modules, MatBiz.Domain for <c>tax</c>, the host for its own). A file is a flat object key → text; a key begins with the
/// name of its file (<c>sample.Title</c> lives in <c>sample.de.json</c> and <c>sample.en.json</c>). Placeholders are <c>{0}</c>, <c>{1}</c>
/// (string.Format). A missing key comes back as the key itself, which the tests catch before it ships.
/// </summary>
public static class TextCatalog
{
    private const string Folder = ".Resources.Texts.";
    private static readonly AsyncLocal<ITextOverlay?> CurrentOverlay = new();
    private static readonly List<Assembly> Sources = [];
    private static readonly Lock Gate = new();
    private static FrozenDictionary<string, FrozenDictionary<string, string>>? _all;

    /// <summary>One text of one file: its file (<c>sample</c>), language, key and text.</summary>
    public sealed record Entry(Assembly Assembly, string File, string Language, string Key, string Text);

    /// <summary>The assemblies the texts come from, in the order they were added.</summary>
    public static IReadOnlyList<Assembly> Assemblies
    {
        get
        {
            lock (Gate)
            {
                return [.. Sources];
            }
        }
    }

    /// <summary>Adds the texts of an assembly (its embedded <c>Resources/Texts/*.json</c>); adding it twice changes nothing.</summary>
    public static void AddSource(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        lock (Gate)
        {
            if (!Sources.Contains(assembly))
            {
                Sources.Add(assembly);
                _all = null;
            }
        }
    }

    /// <summary>
    /// Lays <paramref name="overlay"/> over the catalogue for the asynchronous flow of the caller until the result is disposed (K-06: the terms of
    /// the company's industry); <see cref="Find"/>, <see cref="Text.T"/>, <see cref="Text.In"/> and the localizer ask it first. Null takes the
    /// overlay away for that flow. Scopes nest.
    /// </summary>
    public static IDisposable UseOverlay(ITextOverlay? overlay)
    {
        var before = CurrentOverlay.Value;
        CurrentOverlay.Value = overlay;
        return new OverlayScope(before);
    }

    /// <summary>The overlay of the current flow; null for none.</summary>
    public static ITextOverlay? Overlay => CurrentOverlay.Value;

    /// <summary>
    /// The text of <paramref name="key"/> in <paramref name="language"/>: the overlay's (<see cref="UseOverlay"/>) when it has one, else the
    /// catalogue's, else the catalogue's in <see cref="BizLanguages.Default"/>; null when the key is unknown.
    /// </summary>
    public static string? Find(string key, string language)
    {
        if (CurrentOverlay.Value?.Find(key, BizLanguages.Normalize(language)) is { } over)
        {
            return over;
        }

        return FindInCatalog(key, language);
    }

    /// <summary>Whether the catalogue itself (no overlay, no other language) has <paramref name="key"/> in <paramref name="language"/>.</summary>
    public static bool Has(string key, string language) =>
        All.TryGetValue(key, out var texts) && texts.ContainsKey(language);

    /// <summary>The text of <paramref name="key"/> in the catalogue itself, without an overlay; null when the key is unknown.</summary>
    public static string? FindInCatalog(string key, string language)
    {
        if (!All.TryGetValue(key, out var texts))
        {
            return null;
        }

        return texts.TryGetValue(BizLanguages.Normalize(language), out var text) ? text : texts.GetValueOrDefault(BizLanguages.Default);
    }

    /// <summary>Every key the catalogue knows.</summary>
    public static IEnumerable<string> Keys => All.Keys;

    /// <summary>Every text of every file of every source (the tests check that each key has every language and lives in one file only).</summary>
    public static IEnumerable<Entry> Entries() => Assemblies.SelectMany(Entries);

    /// <summary>The texts of one assembly.</summary>
    public static IEnumerable<Entry> Entries(Assembly assembly)
    {
        foreach (var resource in assembly.GetManifestResourceNames().Where(IsText).Order(StringComparer.Ordinal))
        {
            var (file, language) = Split(resource);
            foreach (var (key, text) in Read(assembly, resource))
            {
                yield return new Entry(assembly, file, language, key, text);
            }
        }
    }

    private static FrozenDictionary<string, FrozenDictionary<string, string>> All
    {
        get
        {
            var all = _all;
            if (all is not null)
            {
                return all;
            }

            lock (Gate)
            {
                return _all ??= Load();
            }
        }
    }

    private static bool IsText(string resource) =>
        resource.Contains(Folder, StringComparison.Ordinal) && resource.EndsWith(".json", StringComparison.Ordinal);

    /// <summary><c>MatBiz.Web.Resources.Texts.sample.de.json</c> → (<c>sample</c>, <c>de</c>).</summary>
    private static (string File, string Language) Split(string resource)
    {
        var name = resource[(resource.LastIndexOf(Folder, StringComparison.Ordinal) + Folder.Length)..^".json".Length];
        var dot = name.LastIndexOf('.');
        return dot < 0 ? (name, string.Empty) : (name[..dot], name[(dot + 1)..]);
    }

    private static FrozenDictionary<string, FrozenDictionary<string, string>> Load()
    {
        var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var entry in Sources.SelectMany(Entries))
        {
            if (!result.TryGetValue(entry.Key, out var texts))
            {
                texts = new Dictionary<string, string>(StringComparer.Ordinal);
                result[entry.Key] = texts;
            }

            texts[entry.Language] = entry.Text;
        }

        return result.ToFrozenDictionary(p => p.Key, p => p.Value.ToFrozenDictionary(StringComparer.Ordinal), StringComparer.Ordinal);
    }

    private static Dictionary<string, string> Read(Assembly assembly, string resource)
    {
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The text file {resource} cannot be read.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream, Json) ?? [];
    }

    private static readonly JsonSerializerOptions Json = new() { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    private sealed class OverlayScope(ITextOverlay? before) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done)
            {
                return;
            }

            _done = true;
            CurrentOverlay.Value = before;
        }
    }
}

/// <summary>
/// Texts that lie over the catalogue for a while (<see cref="TextCatalog.UseOverlay"/>): the terms of a company's industry (K-06,
/// <c>"contacts.Title": "Gäste"</c>). They replace only texts of the interface, never keys of the API, rights or events.
/// </summary>
public interface ITextOverlay
{
    /// <summary>The text of <paramref name="key"/> in <paramref name="language"/> (<c>de</c>, <c>en</c>); null to leave it to the catalogue.</summary>
    string? Find(string key, string language);
}

/// <summary>The texts for code: <c>Text.T("sample.Title")</c> in the language of the current flow, <c>Text.In("en", …)</c> in a named one.</summary>
public static class Text
{
    /// <summary>The text of <paramref name="key"/> in the language of <see cref="CultureInfo.CurrentUICulture"/>, with <paramref name="args"/> for its placeholders.</summary>
    public static string T(string key, params object[] args) => In(BizLanguages.Current, key, args);

    /// <summary>The text of <paramref name="key"/> in <paramref name="language"/> (<c>de</c>, <c>en</c>), with <paramref name="args"/> for its placeholders.</summary>
    public static string In(string language, string key, params object[] args)
    {
        var text = TextCatalog.Find(key, language) ?? key;
        return args.Length == 0 ? text : string.Format(CultureInfo.GetCultureInfo(BizLanguages.Normalize(language)), text, args);
    }
}
