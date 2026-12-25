namespace MatBiz.Domain.Tax;

/// <summary>
/// The texts of the tax engine in German and English: the mandatory notes on documents and the names of the tax cases and rate classes.
/// They live in this package (embedded <c>Resources/Texts/tax.*.json</c>, the format of the text catalogue) so that server, PDF and desktop client print the same wording.
/// </summary>
/// <remarks>
/// The wording of every note is to be checked by a tax adviser (S-04, field <c>NoteKey</c> in <see cref="TaxCase.ToCheck"/>). Keys:
/// <c>tax.note.&lt;name&gt;</c>, <c>tax.case.&lt;case key&gt;</c> (<see cref="CaseName"/>), <c>tax.class.&lt;class&gt;</c> (<see cref="ClassName"/>).
/// </remarks>
public static class TaxTexts
{
    public const string NoteSmallBusiness = "tax.note.small-business";
    public const string NoteReverseCharge = "tax.note.reverse-charge";
    public const string NoteIntraEuSupply = "tax.note.intra-eu-supply";
    public const string NoteExport = "tax.note.export";
    public const string NoteOutsideScope = "tax.note.outside-scope";
    public const string NoteMargin = "tax.note.margin";

    // Austria and Switzerland (X-04): only where the wording differs from the German note
    public const string NoteAtSmallBusiness = "tax.note.at.small-business";
    public const string NoteAtIntraEuSupply = "tax.note.at.intra-eu-supply";
    public const string NoteAtExport = "tax.note.at.export";
    public const string NoteAtOutsideScope = "tax.note.at.outside-scope";
    public const string NoteAtMargin = "tax.note.at.margin";
    public const string NoteChExport = "tax.note.ch.export";
    public const string NoteChOutsideScope = "tax.note.ch.outside-scope";
    public const string NoteChMargin = "tax.note.ch.margin";

    /// <summary>The word for the tax on Swiss documents ("MWST").</summary>
    public const string NameCh = "tax.name.ch";

    /// <summary>The word for the VAT number of the company on Austrian ("UID-Nr.") and Swiss ("MWST-Nr.") paper.</summary>
    public const string VatIdAt = "tax.vatid.at";
    public const string VatIdCh = "tax.vatid.ch";

    /// <summary>All texts by key: German and English, from the embedded files <c>Resources/Texts/tax.de.json</c> and <c>tax.en.json</c>.</summary>
    public static IReadOnlyDictionary<string, (string De, string En)> Texts => All.Value;

    private static readonly Lazy<IReadOnlyDictionary<string, (string De, string En)>> All = new(Load);

    private static IReadOnlyDictionary<string, (string De, string En)> Load()
    {
        var de = Read("de");
        var en = Read("en");
        var texts = new Dictionary<string, (string De, string En)>(StringComparer.Ordinal);
        foreach (var key in de.Keys.Union(en.Keys, StringComparer.Ordinal))
            texts[key] = (de.GetValueOrDefault(key) ?? "", en.GetValueOrDefault(key) ?? "");
        return texts;
    }

    private static Dictionary<string, string> Read(string language)
    {
        var name = $"MatBiz.Domain.Resources.Texts.tax.{language}.json";
        using var stream = typeof(TaxTexts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded text file {name} is missing.");
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
            texts[property.Name] = property.Value.GetString() ?? "";
        return texts;
    }

    /// <summary>The key of the name of a tax case.</summary>
    public static string CaseName(string caseKey) => "tax.case." + caseKey;

    /// <summary>The key of the mark a line of a tax case has on paper in place of a rate; most cases have none (<see cref="TaxProfile.CaseMarkKey"/>).</summary>
    public static string CaseMark(string caseKey) => "tax.mark." + caseKey;

    /// <summary>The key of the name of a rate class.</summary>
    public static string ClassName(string rateClass) => "tax.class." + rateClass;

    /// <summary>Whether there is a text for <paramref name="key"/> in both languages.</summary>
    public static bool Has(string? key)
        => key is not null && Texts.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text.De) && !string.IsNullOrWhiteSpace(text.En);

    /// <summary>The text of <paramref name="key"/> in <paramref name="language"/> (<c>en</c> for English, German otherwise); the key itself when it is unknown.</summary>
    public static string Get(string key, string? language = "de")
        => Texts.TryGetValue(key, out var text)
            ? (language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? text.En : text.De)
            : key;
}
