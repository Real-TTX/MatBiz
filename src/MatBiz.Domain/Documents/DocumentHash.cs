using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Documents;

/// <summary>
/// The content of an issued document as its hash sees it (<see cref="DocumentHash.Compute"/>): company, type, kind, number, dates, every
/// snapshot, texts, fields, lines with their tax decisions, tax lines, totals and who issued it when. Not in it are the state fields that may
/// change after the issue (state, reason, dates of sending) and the columns every table has. A snapshot or a field set is the stored JSON; it is put into a
/// canonical form first (<see cref="DocumentHash.CanonicalJson"/>), so the order of keys, white space and fields without a value do not count.
/// </summary>
public sealed record DocumentHashContent
{
    public required Guid Company { get; init; }

    public required Guid Document { get; init; }

    public required string TypeId { get; init; }

    public required DocumentKind Kind { get; init; }

    public string? Number { get; init; }

    public string? NumberRange { get; init; }

    /// <summary>The counter the number was made of (R-07); null for documents from before it was stored, which so keep their hash.</summary>
    public long? NumberCounter { get; init; }

    /// <summary>The period of that counter (<c>2026</c>, <c>2026-10</c>, empty for one that never starts again); null like <see cref="NumberCounter"/>.</summary>
    public string? NumberPeriod { get; init; }

    public required DateOnly DocumentDate { get; init; }

    public DateOnly? SupplyDate { get; init; }

    public DateOnly? SupplyDateTo { get; init; }

    public DateOnly? DueDate { get; init; }

    public DateOnly? ValidUntil { get; init; }

    public Guid? ContactAppId { get; init; }

    public string? Contact { get; init; }

    public string? BillingAddress { get; init; }

    public string? ShippingAddress { get; init; }

    public string? Seller { get; init; }

    public required string Currency { get; init; }

    public required PriceMode PriceMode { get; init; }

    public string? TaxCase { get; init; }

    public string? ExemptionReason { get; init; }

    /// <summary>The format of the e-invoice (V-08) as text; null for none, so documents without one keep their hash.</summary>
    public string? EInvoiceFormat { get; init; }

    /// <summary>The buyer reference of the e-invoice (Leitweg-ID, V-08).</summary>
    public string? BuyerReference { get; init; }

    /// <summary>The amounts the partner stated on its own paper (<see cref="StatedTotals"/> as JSON, W-04); null for none, so documents without them keep their hash.</summary>
    public string? Stated { get; init; }

    /// <summary>The wording of the tax notes the document was issued with as JSON (R-07); null for none and for documents from before it was stored, which so keep their hash.</summary>
    public string? TaxNotes { get; init; }

    public decimal? DiscountPercent { get; init; }

    public decimal? DiscountAmount { get; init; }

    public string? DiscountLabel { get; init; }

    public int PaymentTermDays { get; init; }

    public decimal CashDiscountPercent { get; init; }

    public int CashDiscountDays { get; init; }

    public string? Reference { get; init; }

    public string? Subject { get; init; }

    public string? IntroText { get; init; }

    public string? ClosingText { get; init; }

    public string? Language { get; init; }

    public string? Fields { get; init; }

    public Guid? CounterOf { get; init; }

    /// <summary>The moment of the issue (UTC); it counts to the microsecond, which is what the database keeps. Not in the first version.</summary>
    public DateTime? IssuedAt { get; init; }

    /// <summary>The person who issued it. Not in the first version.</summary>
    public long? IssuedBy { get; init; }

    public IReadOnlyList<DocumentHashLine> Lines { get; init; } = [];

    public IReadOnlyList<TaxLine> TaxLines { get; init; } = [];

    public decimal LinesTotal { get; init; }

    public decimal DiscountTotal { get; init; }

    public decimal NetTotal { get; init; }

    public decimal TaxTotal { get; init; }

    public decimal GrossTotal { get; init; }
}

/// <summary>A line of <see cref="DocumentHashContent"/>.</summary>
public sealed record DocumentHashLine
{
    public required Guid Line { get; init; }

    public required int Position { get; init; }

    public required DocumentLineKind Kind { get; init; }

    public Guid? ItemAppId { get; init; }

    public string? ItemNumber { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public decimal Quantity { get; init; }

    public string? Unit { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal DiscountPercent { get; init; }

    /// <summary>The tax decision of the line; null for a line of text.</summary>
    public TaxDecision? Decision { get; init; }

    public decimal Amount { get; init; }

    /// <summary>The amount the partner stated for the line (W-04); null for none, so documents without one keep their hash.</summary>
    public decimal? StatedAmount { get; init; }

    public Guid? SourceLineAppId { get; init; }

    public string? Fields { get; init; }

    public string? Extensions { get; init; }
}

/// <summary>
/// The hash of an issued document: SHA-256 as 64 characters of lower case hex over a fixed text form (UTF-8; one field per line as
/// <c>name=value</c> in a fixed order; amounts with 2, quantities with 3, prices with 4 places, percents with 2, invariant; dates ISO
/// <c>yyyy-MM-dd</c>, moments in UTC to the microsecond; nothing as <c>~</c>). It secures the single document; a chain over a number range is not part of it (S-03 may add one).
/// </summary>
public static class DocumentHash
{
    /// <summary>The version of the text form; it is the first line, so a later form never gives an old hash.</summary>
    public const string Version = "matbiz-document-2";

    /// <summary>The first version: without the moment of the issue and who issued. Documents that have such a hash keep it.</summary>
    public const string FirstVersion = "matbiz-document-1";

    /// <summary>The hash of <paramref name="content"/>, as a document gets it when it is issued.</summary>
    public static string Compute(DocumentHashContent content) => HashOf(content, Version);

    /// <summary>
    /// The hash of <paramref name="content"/> to compare with the <paramref name="stored"/> one: of the version that was stored (the first one
    /// for a document from before the second), of the current version when neither fits.
    /// </summary>
    public static string ComputeLike(DocumentHashContent content, string? stored) =>
        HashOf(content, FirstVersion) is var first && string.Equals(first, stored, StringComparison.Ordinal) ? first : Compute(content);

    /// <summary>The text form the hash is computed over (for tests and for finding out which field differs).</summary>
    public static string TextForm(DocumentHashContent content) => FormOf(content, Version);

    private static string HashOf(DocumentHashContent content, string version) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(FormOf(content, version))));

    private static string FormOf(DocumentHashContent content, string version)
    {
        ArgumentNullException.ThrowIfNull(content);
        var w = new Writer();
        w.Raw(version);
        w.Id("company", content.Company);
        w.Id("document", content.Document);
        w.Text("type", content.TypeId);
        w.Text("kind", content.Kind.ToString());
        w.Text("number", content.Number);
        w.Text("numberRange", content.NumberRange);
        w.Date("documentDate", content.DocumentDate);
        w.Date("supplyDate", content.SupplyDate);
        w.Date("supplyDateTo", content.SupplyDateTo);
        w.Date("dueDate", content.DueDate);
        w.Date("validUntil", content.ValidUntil);
        w.Id("contactId", content.ContactAppId);
        w.Json("contact", content.Contact);
        w.Json("billingAddress", content.BillingAddress);
        w.Json("shippingAddress", content.ShippingAddress);
        w.Json("seller", content.Seller);
        w.Text("currency", content.Currency);
        w.Text("priceMode", content.PriceMode.ToString());
        w.Text("taxCase", content.TaxCase);
        w.Text("exemptionReason", content.ExemptionReason);

        // V-08: only with a value, so every document without them keeps the text form and the hash it had before (no line, not "~")
        if (content.EInvoiceFormat is { } eInvoiceFormat)
        {
            w.Text("eInvoiceFormat", eInvoiceFormat);
        }

        if (content.BuyerReference is { } buyerReference)
        {
            w.Text("buyerReference", buyerReference);
        }

        // W-04: the same rule
        if (content.Stated is { } stated)
        {
            w.Json("stated", stated);
        }

        // R-07: the same rule
        if (content.NumberCounter is { } counter)
        {
            w.Text("numberCounter", counter.ToString(CultureInfo.InvariantCulture));
        }

        if (content.NumberPeriod is { } period)
        {
            w.Text("numberPeriod", period);
        }

        if (content.TaxNotes is { } taxNotes)
        {
            w.Json("taxNotes", taxNotes);
        }

        w.Percent("discountPercent", content.DiscountPercent);
        w.Amount("discountAmount", content.DiscountAmount);
        w.Text("discountLabel", content.DiscountLabel);
        w.Int("paymentTermDays", content.PaymentTermDays);
        w.Percent("cashDiscountPercent", content.CashDiscountPercent);
        w.Int("cashDiscountDays", content.CashDiscountDays);
        w.Text("reference", content.Reference);
        w.Text("subject", content.Subject);
        w.Text("introText", content.IntroText);
        w.Text("closingText", content.ClosingText);
        w.Text("language", content.Language);
        w.Json("fields", content.Fields);
        w.Id("counterOf", content.CounterOf);
        if (version != FirstVersion)
        {
            w.Moment("issuedAt", content.IssuedAt);
            w.Text("issuedBy", content.IssuedBy?.ToString(CultureInfo.InvariantCulture));
        }

        w.Int("lines", content.Lines.Count);
        foreach (var line in content.Lines.OrderBy(l => l.Position).ThenBy(l => l.Line))
        {
            w.Id("line", line.Line);
            w.Int("line.position", line.Position);
            w.Text("line.kind", line.Kind.ToString());
            w.Id("line.itemId", line.ItemAppId);
            w.Text("line.itemNumber", line.ItemNumber);
            w.Text("line.name", line.Name);
            w.Text("line.description", line.Description);
            w.Quantity("line.quantity", line.Quantity);
            w.Text("line.unit", line.Unit);
            w.Price("line.unitPrice", line.UnitPrice);
            w.Percent("line.discountPercent", line.DiscountPercent);
            var d = line.Decision;
            w.Text("line.taxCase", d?.CaseKey);
            w.Text("line.rateClass", d?.RateClass);
            w.Percent("line.taxPercent", d?.Percent);
            w.Text("line.taxCategory", d?.Category.ToString());
            w.Text("line.exemptionCode", d?.ExemptionCode);
            w.Text("line.noteKey", d?.NoteKey);
            w.Text("line.selfAssessed", d is null ? null : d.SelfAssessed ? "1" : "0");
            w.Amount("line.amount", line.Amount);
            if (line.StatedAmount is { } statedAmount)
            {
                w.Amount("line.statedAmount", statedAmount);
            }

            w.Id("line.sourceLineId", line.SourceLineAppId);
            w.Json("line.fields", line.Fields);
            w.Json("line.extensions", line.Extensions);
        }

        w.Int("taxLines", content.TaxLines.Count);
        foreach (var t in content.TaxLines)
        {
            w.Text("tax.case", t.CaseKey);
            w.Percent("tax.percent", t.Percent);
            w.Text("tax.category", t.Category.ToString());
            w.Amount("tax.net", t.Net);
            w.Amount("tax.tax", t.Tax);
            w.Amount("tax.gross", t.Gross);
            w.Amount("tax.selfAssessed", t.SelfAssessedTax);
        }

        w.Amount("linesTotal", content.LinesTotal);
        w.Amount("discountTotal", content.DiscountTotal);
        w.Amount("netTotal", content.NetTotal);
        w.Amount("taxTotal", content.TaxTotal);
        w.Amount("grossTotal", content.GrossTotal);
        return w.ToString();
    }

    /// <summary>
    /// The canonical form of a JSON text: keys of objects in ordinal order, properties whose value is <c>null</c> left out, no white space,
    /// numbers as decimals (<c>1e2</c> is <c>100</c>, <c>1.50</c> stays <c>1.50</c>). An empty object and nothing are both <c>null</c>.
    /// Null or empty text gives null.
    /// </summary>
    public static string? CanonicalJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind == JsonValueKind.Null
            || (document.RootElement.ValueKind == JsonValueKind.Object && !document.RootElement.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.Null)))
        {
            return null;
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            Write(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null).OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    Write(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    Write(writer, item);
                }

                writer.WriteEndArray();
                break;

            case JsonValueKind.Number:
                if (decimal.TryParse(element.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    writer.WriteNumberValue(number);
                }
                else
                {
                    writer.WriteRawValue(element.GetRawText());
                }

                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    /// <summary>Writes the lines of the text form.</summary>
    private sealed class Writer
    {
        private const string Nothing = "~";

        private readonly StringBuilder _text = new();

        public void Raw(string line) => _text.Append(line).Append('\n');

        public void Text(string name, string? value) => Line(name, value is null ? Nothing : Escape(value));

        public void Id(string name, Guid? value) => Line(name, value is { } id ? id.ToString("D", CultureInfo.InvariantCulture) : Nothing);

        public void Date(string name, DateOnly? value) => Line(name, value is { } date ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : Nothing);

        public void Moment(string name, DateTime? value) =>
            Line(name, value is { } moment ? moment.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture) : Nothing);

        public void Int(string name, int value) => Line(name, value.ToString(CultureInfo.InvariantCulture));

        public void Amount(string name, decimal? value) => Number(name, value, "F2");

        public void Quantity(string name, decimal? value) => Number(name, value, "F3");

        public void Price(string name, decimal? value) => Number(name, value, "F4");

        public void Percent(string name, decimal? value) => Number(name, value, "F2");

        public void Json(string name, string? json) => Line(name, CanonicalJson(json) is { } canonical ? Escape(canonical) : Nothing);

        public override string ToString() => _text.ToString();

        private void Number(string name, decimal? value, string format) =>
            Line(name, value is { } number ? number.ToString(format, CultureInfo.InvariantCulture) : Nothing);

        private void Line(string name, string value) => _text.Append(name).Append('=').Append(value).Append('\n');

        // a value never spans lines and never looks like nothing
        private static string Escape(string value) =>
            value.Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\n", "\\n", StringComparison.Ordinal)
                .Replace("\r", "\\r", StringComparison.Ordinal)
                .Replace("~", "\\~", StringComparison.Ordinal);
    }
}
