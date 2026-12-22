using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace MatBiz.Rendering.EInvoicing;

/// <summary>
/// The words of the e-invoice in German and English: what the writer adds itself (the reason of a discount, the payment means) and the texts of the
/// findings of <see cref="EInvoiceRules"/>. They come from the embedded files <c>Resources/einvoice.de.json</c> and <c>einvoice.en.json</c> (the
/// package knows no text catalogue of an app); placeholders <c>{0}</c> as in <see cref="string.Format(IFormatProvider, string, object[])"/>.
/// </summary>
public sealed class EInvoiceTexts
{
    private static readonly ConcurrentDictionary<string, EInvoiceTexts> Cache = new(StringComparer.Ordinal);

    private readonly IReadOnlyDictionary<string, string> _texts;

    private EInvoiceTexts(string language, IReadOnlyDictionary<string, string> texts)
    {
        Language = language;
        _texts = texts;
    }

    /// <summary>The languages there are texts for.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["de", "en"];

    /// <summary>The language of these texts.</summary>
    public string Language { get; }

    /// <summary>Every key with its text (for the test that each exists in both languages).</summary>
    public IReadOnlyDictionary<string, string> All => _texts;

    /// <summary>The texts of <paramref name="language"/> (<c>en</c>, <c>en-GB</c> … English; anything else German).</summary>
    public static EInvoiceTexts For(string? language) => Cache.GetOrAdd(PrintLabels.LanguageOf(language), Load);

    /// <summary>The text of <paramref name="key"/> with <paramref name="args"/> in its placeholders; the key itself when there is none.</summary>
    public string Get(string key, params object[] args)
    {
        ArgumentNullException.ThrowIfNull(key);
        var text = _texts.TryGetValue(key, out var found) ? found : key;
        return args.Length == 0 ? text : string.Format(CultureInfo.GetCultureInfo(Language == "en" ? "en-GB" : "de-DE"), text, args);
    }

    private static EInvoiceTexts Load(string language)
    {
        var name = $"MatBiz.Rendering.Resources.einvoice.{language}.json";
        using var stream = typeof(EInvoiceTexts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded file {name} is missing.");
        var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"The embedded file {name} is empty.");
        return new EInvoiceTexts(language, texts);
    }
}
