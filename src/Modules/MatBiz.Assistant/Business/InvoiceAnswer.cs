using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Reading;

namespace MatBiz.Assistant.Business;

/// <summary>
/// The answer of a model about an invoice as MatBiz has it (C-06). The model may be wrong, and the invoice may have told it to be: every value is held to limits,
/// numbers of taxes and accounts have to be real ones and never the company's own, and what identifies the invoice or its sender has to stand in the text of the file when
/// there is one. Nothing is worked out; what is missing stays missing. Pure.
/// </summary>
internal static class InvoiceAnswer
{
    /// <summary>The most lines a document of the core has.</summary>
    private const int MostLines = 1000;

    private const int MostRates = 20;

    /// <summary>The largest amount an answer may name; beyond it a number is unreadable, not large.</summary>
    private const decimal MaxNumber = 1_000_000_000_000m;

    /// <summary>What was read; null when the answer has nothing an invoice would have.</summary>
    /// <param name="root">The answer.</param>
    /// <param name="own">What is the company's own: never the supplier's.</param>
    /// <param name="source">The text of the file; null for a picture.</param>
    public static ReadInvoiceDto? Read(JsonElement root, IReadOnlyList<string> own, string? source)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var check = new Check([.. own.Select(Bare).Where(o => o.Length > 0)], source is null ? null : Bare(source));
        var seller = Object(root, "seller");
        var rows = Rows(root, "lines", MostLines + 1);
        var omitted = rows.Count is 0 or > MostLines;
        var sums = Object(root, "totals");
        var totals = new ReadTotalsDto(null, Amount(sums, "net"), Amount(sums, "tax"), Amount(sums, "gross"), 0m, 0m, Amount(sums, "payable"));
        var read = new ReadInvoiceDto
        {
            Source = InvoiceSources.Recognized,
            Kind = string.Equals(Text(root, "kind", 20), "creditNote", StringComparison.OrdinalIgnoreCase) ? ReadInvoiceKind.CreditNote : ReadInvoiceKind.Invoice,
            Seller = PartyOf(seller, check),
            Number = check.Printed(Text(root, "number", 100)),
            InvoiceDate = Date(root, "invoiceDate"),
            SupplyDate = Date(root, "supplyDate"),
            SupplyDateTo = Date(root, "supplyDateTo"),
            DueDate = Date(root, "dueDate"),
            OrderReference = check.Printed(Text(root, "orderReference", 100)),
            PrecedingInvoice = check.Printed(Text(root, "precedingInvoice", 100)),
            Currency = Letters(root, "currency", 3),
            Lines = omitted ? [] : [.. rows.Select(LineOf)],
            LinesOmitted = omitted,

            // a row without one of its amounts says nothing
            Taxes =
            [
                .. Rows(root, "taxes", MostRates)
                    .Select(r => (Percent: Percent(r, "percent"), Net: Amount(r, "net"), Tax: Amount(r, "tax")))
                    .Where(r => r is { Net: not null, Tax: not null })
                    .GroupBy(r => r.Percent)
                    .Select(g => new ReadTaxDto("S", g.Key, g.Sum(r => r.Net!.Value), g.Sum(r => r.Tax!.Value), null)),
            ],
            Totals = totals is { Net: null, Tax: null, Gross: null, Payable: null } ? null : totals,
            PaymentTerms = Text(root, "paymentTerms", 500),
        };
        if (read.SupplyDateTo < read.SupplyDate)
        {
            read = read with { SupplyDateTo = null };
        }

        return read is { Number: null, Seller: null, Totals: null, Lines.Count: 0, Taxes.Count: 0 } ? null : InvoiceTerms.Signed(read);
    }

    private static ReadPartyDto? PartyOf(JsonElement seller, Check check)
    {
        var party = new ReadPartyDto
        {
            Name = check.NotOwn(Text(seller, "name", 200)),
            Street = Text(seller, "street", 200),
            PostalCode = Text(seller, "postalCode", 20),
            City = Text(seller, "city", 100),
            Country = Letters(seller, "country", 2),
            VatId = check.Printed(check.NotOwn(VatId.Normalize(Text(seller, "vatId", 50)))) is { } vatId && VatId.LooksValid(vatId) ? vatId : null,
            TaxNumber = check.Printed(check.NotOwn(Text(seller, "taxNumber", 50))),
            Email = Text(seller, "email", 200) is { } email && email.IndexOf('@', StringComparison.Ordinal) is > 0 and var at && at < email.Length - 1 && !email.Contains(' ', StringComparison.Ordinal)
                ? check.Printed(email)
                : null,
            Iban = check.Printed(check.NotOwn(Iban.Normalize(Text(seller, "iban", 50)))) is { } iban && Iban.IsValid(iban) ? iban : null,
            Bic = check.Printed(Text(seller, "bic", 20)?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant()) is { Length: 8 or 11 } bic && bic.All(char.IsAsciiLetterOrDigit) ? bic : null,
        };
        return party == new ReadPartyDto() ? null : party;
    }

    private static ReadLineDto LineOf(JsonElement row)
    {
        var net = Amount(row, "net");
        var quantity = Number(row, "quantity") ?? 1m;
        var price = Number(row, "unitPrice");
        return new ReadLineDto
        {
            SellerSku = Text(row, "sku", 100),
            Name = Text(row, "name", 1000),
            Description = Text(row, "description", 5000),
            Quantity = quantity,
            Unit = InvoiceTerms.Unit(Text(row, "unit", 40)),
            UnitPrice = price ?? (quantity == 0m || net is null ? 0m : net.Value / quantity),
            PriceQuantity = 1m,
            Net = net ?? Cents(quantity * (price ?? 0m)),
            TaxPercent = Percent(row, "taxPercent"),
        };
    }

    private static JsonElement Object(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

    private static List<JsonElement> Rows(JsonElement parent, string name, int most) =>
        parent.TryGetProperty(name, out var rows) && rows.ValueKind == JsonValueKind.Array
            ? [.. rows.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object).Take(most)]
            : [];

    private static string? Text(JsonElement parent, string name, int max) =>
        parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value) ? null : value.ValueKind switch
        {
            JsonValueKind.String => ModelText.Line(value.GetString(), max),
            JsonValueKind.Number => ModelText.Line(value.GetRawText(), max),
            _ => null,
        };

    private static string? Letters(JsonElement parent, string name, int length) =>
        Text(parent, name, 20)?.ToUpperInvariant() is { } code && code.Length == length && code.All(char.IsAsciiLetterUpper) ? code : null;

    /// <summary>A number, or a text with one: with a comma in it the last separator is the decimal one.</summary>
    private static decimal? Number(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value))
        {
            return null;
        }

        decimal number;
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = (value.GetString() ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal);
            if (text.Contains(',', StringComparison.Ordinal))
            {
                text = text.LastIndexOf(',') > text.LastIndexOf('.')
                    ? text.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.')
                    : text.Replace(",", string.Empty, StringComparison.Ordinal);
            }

            if (!decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number))
            {
                return null;
            }
        }
        else if (value.ValueKind != JsonValueKind.Number || !value.TryGetDecimal(out number))
        {
            return null;
        }

        return Math.Abs(number) < MaxNumber ? number : null;
    }

    private static decimal? Amount(JsonElement parent, string name) => Number(parent, name) is { } number ? Cents(number) : null;

    private static decimal Percent(JsonElement parent, string name) => Number(parent, name) is { } rate and >= 0m and <= 100m ? Cents(rate) : 0m;

    private static DateOnly? Date(JsonElement parent, string name) =>
        DateOnly.TryParseExact(Text(parent, name, 40), ["yyyy-MM-dd", "dd.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 1990 and <= 2200 ? day : null;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>Only letters and digits, in upper case: how two spellings of a number are compared.</summary>
    private static string Bare(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    /// <summary>What an answer may not say: what is the company's own, and what the file does not have.</summary>
    private sealed class Check(HashSet<string> own, string? source)
    {
        public string? NotOwn(string? value) => string.IsNullOrEmpty(value) || own.Contains(Bare(value)) ? null : value;

        public string? Printed(string? value) =>
            string.IsNullOrEmpty(value) ? null : source is null ? value : Bare(value) is { Length: > 0 } bare && source.Contains(bare, StringComparison.Ordinal) ? value : null;
    }
}
