namespace MatBiz.Domain.Tax;

/// <summary>
/// The texts of the tax engine in German and English: the mandatory notes on documents and the names of the tax cases and rate classes.
/// They live here (pattern: <c>NumberPattern.Texts</c> in MatBill.Domain) so that server, PDF and desktop client print the same wording.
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

    /// <summary>All texts by key: German and English.</summary>
    public static readonly IReadOnlyDictionary<string, (string De, string En)> Texts = new Dictionary<string, (string De, string En)>(StringComparer.Ordinal)
    {
        // Notes on the document. Small business: MatBill's wording (AppConfig.SmallBusinessNote). Margin: generation 2 (Print.cshtml line 80).
        [NoteSmallBusiness] = ("Gemäß § 19 UStG wird keine Umsatzsteuer berechnet.", "No VAT is charged in accordance with section 19 UStG (small business)."),
        [NoteReverseCharge] = ("Steuerschuldnerschaft des Leistungsempfängers", "Reverse charge: the recipient of the supply is liable for the VAT."),
        [NoteIntraEuSupply] = ("Steuerfreie innergemeinschaftliche Lieferung", "VAT-exempt intra-Community supply"),
        [NoteExport] = ("Steuerfreie Ausfuhrlieferung", "VAT-exempt export supply"),
        [NoteOutsideScope] = ("Nicht im Inland steuerbare Leistung", "Supply not taxable in Germany"),
        [NoteMargin] = (
            "Gebrauchtgegenstände/Sonderregelung: Für die mit § 25a gekennzeichneten Positionen gilt die Differenzbesteuerung nach § 25a UStG; die Umsatzsteuer wird nicht gesondert ausgewiesen.",
            "Second-hand goods/special arrangements: the margin scheme under section 25a UStG applies to the items marked § 25a; VAT is not shown separately."),

        // Names of the tax cases.
        ["tax.case.taxable"] = ("Steuerpflichtig", "Taxable"),
        ["tax.case.exempt"] = ("Steuerfrei", "Exempt"),
        ["tax.case.small-business"] = ("Kleinunternehmer (§ 19 UStG)", "Small business (section 19 UStG)"),
        ["tax.case.reverse-charge"] = ("Steuerschuld des Leistungsempfängers (§ 13b UStG)", "Reverse charge (section 13b UStG)"),
        ["tax.case.eu-service"] = ("Sonstige Leistung im EU-Ausland", "Service to another EU country"),
        ["tax.case.intra-eu-supply"] = ("Innergemeinschaftliche Lieferung", "Intra-Community supply"),
        ["tax.case.export"] = ("Ausfuhr", "Export"),
        ["tax.case.outside-scope"] = ("Nicht steuerbar", "Outside the scope of VAT"),
        ["tax.case.margin"] = ("Differenzbesteuerung (§ 25a UStG)", "Margin scheme (section 25a UStG)"),
        ["tax.case.oss"] = ("Fernverkauf (OSS)", "Distance sale (OSS)"),
        ["tax.case.input"] = ("Vorsteuer", "Input tax"),
        ["tax.case.input-reverse-charge"] = ("Steuerschuld als Leistungsempfänger (§ 13b UStG)", "Reverse charge as recipient (section 13b UStG)"),
        ["tax.case.input-intra-eu"] = ("Innergemeinschaftlicher Erwerb", "Intra-Community acquisition"),
        ["tax.case.input-none"] = ("Ohne Vorsteuer", "No input tax"),

        // Names of the rate classes.
        ["tax.class.standard"] = ("Regelsatz", "Standard rate"),
        ["tax.class.reduced"] = ("Ermäßigter Satz", "Reduced rate"),
        ["tax.class.zero"] = ("Nullsatz", "Zero rate"),
        ["tax.class.restaurant-food"] = ("Speisen in der Gastronomie", "Restaurant food"),
    };

    /// <summary>The key of the name of a tax case.</summary>
    public static string CaseName(string caseKey) => "tax.case." + caseKey;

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
