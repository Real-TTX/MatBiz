using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace MatBiz.Rendering;

/// <summary>
/// The fixed words of the paper ("Pos.", "Menge", "Einzelpreis", "Gesamtbetrag", "Seite" …) in German and English, from the embedded files
/// <c>Resources/labels.de.json</c> and <c>labels.en.json</c> (the package knows no text catalogue of an app). Texts with placeholders
/// (<c>{Days}</c>, <c>{DueDate}</c> …) are filled by <see cref="PrintTexts"/>.
/// </summary>
public sealed record PrintLabels
{
    public string Position { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Quantity { get; init; } = string.Empty;

    public string UnitPriceNet { get; init; } = string.Empty;

    public string UnitPriceGross { get; init; } = string.Empty;

    public string Discount { get; init; } = string.Empty;

    public string TaxRate { get; init; } = string.Empty;

    public string AmountNet { get; init; } = string.Empty;

    public string AmountGross { get; init; } = string.Empty;

    public string Subtotal { get; init; } = string.Empty;

    public string NetTotal { get; init; } = string.Empty;

    public string Vat { get; init; } = string.Empty;

    /// <summary>"auf" in "Umsatzsteuer 19 % auf 100,00 €".</summary>
    public string TaxOn { get; init; } = string.Empty;

    /// <summary>"enthaltene Umsatzsteuer": the tax of gross prices.</summary>
    public string VatIncluded { get; init; } = string.Empty;

    public string GrandTotal { get; init; } = string.Empty;

    public string Page { get; init; } = string.Empty;

    /// <summary>"von" in "Seite 1 von 2".</summary>
    public string PageOf { get; init; } = string.Empty;

    /// <summary>The stamp of a draft.</summary>
    public string Draft { get; init; } = string.Empty;

    /// <summary>What a draft shows for its number.</summary>
    public string NumberPending { get; init; } = string.Empty;

    /// <summary>The heading of the box of the terms.</summary>
    public string TermsTitle { get; init; } = string.Empty;

    /// <summary>Payment terms with days: <c>{Days}</c>, <c>{DueDate}</c>.</summary>
    public string TermsDue { get; init; } = string.Empty;

    /// <summary>Payment terms when the document is due at once (no <c>{Days}</c>).</summary>
    public string TermsImmediately { get; init; } = string.Empty;

    /// <summary>Payment terms with a due date of its own, whatever the days say: <c>{DueDate}</c>.</summary>
    public string TermsDate { get; init; } = string.Empty;

    /// <summary>The line of the cash discount: <c>{Until}</c>, <c>{Percent}</c>, <c>{Amount}</c>, <c>{Payable}</c>.</summary>
    public string CashDiscount { get; init; } = string.Empty;

    /// <summary>The first column of the standard footer (<see cref="DocumentFooter.Placeholders"/>).</summary>
    public string FooterAddress { get; init; } = string.Empty;

    public string FooterContact { get; init; } = string.Empty;

    public string FooterBank { get; init; } = string.Empty;

    public string FooterTax { get; init; } = string.Empty;

    /// <summary>The tax included in gross prices with the word of the country: <c>{Tax}</c> ("enthaltene MWST", X-04).</summary>
    public string VatIncludedOf { get; init; } = string.Empty;

    /// <summary>Payment terms when the Swiss payment part is enclosed: <c>{DueDate}</c> (X-04).</summary>
    public string TermsQrBill { get; init; } = string.Empty;

    /// <summary>Payment terms when the paper names no account to pay to (X-04: a Swiss company whose only account is a QR-IBAN): <c>{DueDate}</c>.</summary>
    public string TermsNoAccount { get; init; } = string.Empty;

    /// <summary>The word in front of the VAT ID in the standard footer ("USt-IdNr."); another country's word replaces it (X-04).</summary>
    public string VatIdWord { get; init; } = string.Empty;

    /// <summary>The line of the rounding of the amount to pay (CHF to 0.05, X-04).</summary>
    public string Rounding { get; init; } = string.Empty;

    /// <summary>The amount to pay after the rounding.</summary>
    public string Payable { get; init; } = string.Empty;

    // The Swiss QR-bill (X-04): the headings of the Swiss Implementation Guidelines QR-bill.
    public string QrSeparate { get; init; } = string.Empty;

    public string QrReceipt { get; init; } = string.Empty;

    public string QrPaymentPart { get; init; } = string.Empty;

    public string QrAccount { get; init; } = string.Empty;

    public string QrReference { get; init; } = string.Empty;

    public string QrInformation { get; init; } = string.Empty;

    public string QrPayableBy { get; init; } = string.Empty;

    public string QrPayableByBlank { get; init; } = string.Empty;

    public string QrCurrency { get; init; } = string.Empty;

    public string QrAmount { get; init; } = string.Empty;

    public string QrAcceptance { get; init; } = string.Empty;

    /// <summary>The languages there are labels for.</summary>
    public static IReadOnlyList<string> Languages { get; } = ["de", "en"];

    /// <summary>The four columns of the standard footer, with placeholders.</summary>
    public IReadOnlyList<string> DefaultFooter => [FooterAddress, FooterContact, FooterBank, FooterTax];

    private static readonly ConcurrentDictionary<string, PrintLabels> Cache = new(StringComparer.Ordinal);

    /// <summary>The labels of <paramref name="language"/> (<c>en</c>, <c>en-GB</c> … English; anything else German).</summary>
    public static PrintLabels For(string? language) => Cache.GetOrAdd(LanguageOf(language), Load);

    /// <summary>The two-letter language the labels exist in for <paramref name="language"/>.</summary>
    public static string LanguageOf(string? language) =>
        language is not null && language.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "en" : "de";

    /// <summary>The names and values of every label (for the test that each exists in both languages).</summary>
    public IReadOnlyDictionary<string, string> All() =>
        typeof(PrintLabels).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string))
            .ToDictionary(p => p.Name, p => (string?)p.GetValue(this) ?? string.Empty, StringComparer.Ordinal);

    private static PrintLabels Load(string language)
    {
        var name = $"MatBiz.Rendering.Resources.labels.{language}.json";
        using var stream = typeof(PrintLabels).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The embedded file {name} is missing.");
        return JsonSerializer.Deserialize<PrintLabels>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException($"The embedded file {name} is empty.");
    }
}
