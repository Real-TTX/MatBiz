using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Companies;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Reading;

namespace MatBiz.Assistant.Business;

/// <summary>
/// The answer of a model about an invoice as MatBiz has it (C-06). The model may be wrong, and the invoice may have told it to be: every value is held to limits,
/// numbers of taxes and accounts have to be real ones and never the company's own, and what identifies the invoice or its sender, its totals and why there is no tax have
/// to stand in the text of the file when there is one. What MatBiz read in that text itself completes it. What is known of neither stays missing: a rate nobody named is
/// taken from the only rate of the totals, never for zero without a word. Pure.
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
    /// <param name="guess">What MatBiz read in that text itself; null for nothing.</param>
    /// <param name="partial">The file has more than <paramref name="source"/>.</param>
    public static ReadInvoiceDto? Read(JsonElement root, IReadOnlyList<string> own, string? source, ReadInvoiceDto? guess = null, bool partial = false)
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
        decimal? Total(string name) => check.Printed(Amount(sums, name));
        var totals = new ReadTotalsDto(null, Total("net"), Total("tax"), Total("gross"), 0m, 0m, Total("payable"));
        var (category, reason) = CaseOf(root, check);
        var (discount, days) = DiscountOf(root, check);
        var read = new ReadInvoiceDto
        {
            Source = InvoiceSources.Recognized,
            Kind = Text(root, "kind", 20)?.ToUpperInvariant() switch { "CREDITNOTE" => ReadInvoiceKind.CreditNote, "INVOICE" => ReadInvoiceKind.Invoice, _ => guess?.Kind ?? ReadInvoiceKind.Invoice },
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
            Taxes = TaxesOf(root, totals, category, reason, check),
            Totals = totals is { Net: null, Tax: null, Gross: null, Payable: null } ? null : totals,
            PaymentTerms = Text(root, "paymentTerms", 500),
            CashDiscountPercent = discount,
            CashDiscountDays = days,
        };
        if (read is { Totals: { } said, Taxes.Count: > 0 })
        {
            // a paper with several rates seldom prints the sum of its taxes
            read = read with { Totals = said with { Net = said.Net ?? SumOf(read.Taxes, t => t.Net, check), Tax = said.Tax ?? SumOf(read.Taxes, t => t.Tax, check) } };
        }

        if (read.SupplyDateTo < read.SupplyDate)
        {
            read = read with { SupplyDateTo = null };
        }

        if (read is { Number: null, Seller: null, Totals: null, Lines.Count: 0, Taxes.Count: 0 })
        {
            return null;
        }

        if (category is not null && guess is not null && totals.Tax is null or 0m && read.Taxes.All(t => t.Tax == 0m))
        {
            // a paper without tax that names a rate somewhere: what MatBiz worked out with it is wrong
            guess = guess with { Taxes = [], Totals = guess.Totals is { } sum ? sum with { Net = null, Tax = null } : null };
        }

        read = Rated(InvoiceTerms.Completed(InvoiceTerms.Signed(read), guess), omitted ? [] : [.. rows.Select(r => Percent(r, "taxPercent"))], category, reason);
        read = Net(read, Flag(root, "pricesIncludeTax"));
        read = read with { IsPartial = partial, Totals = partial && !IsWhole(read, check) ? null : read.Totals };

        // a zero without a reason is what nobody knows, not a statement
        return read with
        {
            IsTaxOpen = read.Lines.Count > 0
                ? read.Lines.Any(l => l is { TaxPercent: 0m, TaxCategory: null } && l.Net != 0m)
                : read.Taxes.Any(t => t is { Percent: 0m, Category: "S" } && t.Net != 0m),
        };
    }

    /// <summary>
    /// Whether the totals in a text that is cut off are those of the invoice, with its terms behind them: net, tax (in one or per rate) and total are all printed and add up.
    /// Anything less may be what is carried over to the next page.
    /// </summary>
    private static bool IsWhole(ReadInvoiceDto read, Check check) =>
        check.Printed(read.Totals?.Gross) is { } gross
        && (check.Printed(read.Totals?.Net) ?? SumOf(read.Taxes, t => t.Net, check)) is { } net
        && (check.Printed(read.Totals?.Tax) ?? SumOf(read.Taxes, t => t.Tax, check)) is { } tax and not 0m
        && Same(gross, net + tax);

    /// <summary>The sum of what is printed per rate; null when one of the amounts is not.</summary>
    private static decimal? SumOf(IReadOnlyList<ReadTaxDto> taxes, Func<ReadTaxDto, decimal> amount, Check check) =>
        taxes.Count > 0 && taxes.All(t => check.Printed(amount(t)) is not null) ? taxes.Sum(amount) : null;

    /// <summary>Why there is no tax, as the paper says it: a category (UNTDID 5305) with its sentence. A case without a sentence that is printed is none.</summary>
    private static (string? Category, string? Reason) CaseOf(JsonElement root, Check check)
    {
        var category = Text(root, "noTaxCase", 40)?.ToUpperInvariant() switch
        {
            "REVERSECHARGE" => "AE",
            "INTRAEU" => "K",
            "EXPORT" => "G",
            "SMALLBUSINESS" or "EXEMPT" => "E",
            _ => null,
        };
        return category is not null && check.Printed(Text(root, "noTaxReason", 500)) is { } reason ? (category, reason) : (null, null);
    }

    /// <summary>The cash discount: both of its numbers, and only when the text speaks of one.</summary>
    private static (decimal Percent, int Days) DiscountOf(JsonElement root, Check check) =>
        Number(root, "cashDiscountPercent") is { } percent and > 0m and < 20m && Number(root, "cashDiscountDays") is { } days and >= 1m and <= 365m && days == decimal.Truncate(days)
        && (check.Printed("Skonto") ?? check.Printed("discount")) is not null
            ? (Cents(percent), (int)days)
            : (0m, 0);

    /// <summary>
    /// The amounts per rate. The only rate may lack one of its amounts, which the totals give. When a rate among several lacks one, or an amount has no rate, there are none:
    /// a part of them would pass for all.
    /// </summary>
    private static List<ReadTaxDto> TaxesOf(JsonElement root, ReadTotalsDto totals, string? category, string? reason, Check check)
    {
        var rows = Rows(root, "taxes", MostRates)
            .Select(r => (Percent: Percent(r, "percent"), Net: check.Printed(Amount(r, "net")), Tax: check.Printed(Amount(r, "tax"))))
            .ToList();

        // a line of the form that was not filled in says nothing
        rows.RemoveAll(r => r is { Net: 0m, Tax: 0m or null } or { Net: null, Tax: 0m });
        if (rows.Count > 1)
        {
            rows.RemoveAll(r => r is { Net: null, Tax: null });
        }

        if (rows is [{ Percent: { } rate } only])
        {
            rows = [(rate, only.Net ?? totals.Net ?? (totals.Gross - (only.Tax ?? totals.Tax)) ?? NetOf(totals.Gross, rate), only.Tax ?? totals.Tax)];
            if (rows[0] is { Net: { } net, Tax: null } && totals.Gross is { } gross)
            {
                rows = [(rate, net, gross - net)];
            }

            if (rows[0] is { Net: { } known, Tax: { } tax } && only is not { Net: not null, Tax: not null } && Math.Abs(Cents(known * rate / 100m) - tax) > StatedTotals.Tolerance)
            {
                // a part of the sum has another rate
                return [];
            }
        }

        return rows.Any(r => r is { Net: null } or { Tax: null } || (r.Percent is null && r.Tax != 0m))
            ? []
            : [.. rows.GroupBy(r => r.Percent ?? 0m).Select(g =>
                g.Key == 0m || (category is not null && g.All(r => r.Tax == 0m))
                    ? new ReadTaxDto(category ?? "S", 0m, g.Sum(r => r.Net!.Value), g.Sum(r => r.Tax!.Value), reason)
                    : new ReadTaxDto("S", g.Key, g.Sum(r => r.Net!.Value), g.Sum(r => r.Tax!.Value)))];
    }

    /// <summary>
    /// The lines with the rate the paper has for them. Without a rate of its own a line has the only one of the totals; with several nobody knows whose it is, and the
    /// amounts per rate stand for the lines. A line without tax has the category of the paper; one without either says nothing of its tax, which the draft tells.
    /// </summary>
    private static ReadInvoiceDto Rated(ReadInvoiceDto read, IReadOnlyList<decimal?> rates, string? category, string? reason)
    {
        var totals = read.Totals;
        if (read.Lines.Count == 0)
        {
            return category is not null && read.Taxes.Count == 0 && totals?.Tax is null or 0m && (totals?.Net ?? totals?.Gross ?? totals?.Payable) is { } amount
                ? read with { Taxes = [new ReadTaxDto(category, 0m, amount, 0m, reason)] }
                : read;
        }

        var untaxed = totals?.Tax == 0m || (totals is { Net: { } net, Gross: { } gross } && net == gross) || (read.Taxes.Count > 0 && read.Taxes.All(t => t.Tax == 0m));
        var taxed = read.Taxes.Any(t => t.Tax != 0m) || totals?.Tax is not (null or 0m);
        if (category is null || taxed || !untaxed)
        {
            var known = read.Taxes.Select(t => t.Percent).Distinct().ToList();
            if (known.Count > 1)
            {
                // the zero of the form is no rate either, unless one of the totals is zero or the paper has a reason; a line without an amount has no tax to know
                var zero = category is not null || known.Contains(0m);
                rates = [.. rates.Select((r, i) => r is not null && (zero || r != 0m) ? r : read.Lines[i].Net == 0m ? (decimal?)known.Max() : null)];
                if (rates.Any(r => r is null))
                {
                    return read with { Lines = [], LinesOmitted = true };
                }
            }

            if (known is [var only])
            {
                // a zero at the lines beside a rate for all of them is the form that was not filled in
                var sum = read.Lines.Sum(l => l.Net);
                var whole = only != 0m && (Same(read.Taxes.Sum(t => t.Net), sum) || Same(read.Taxes.Sum(t => t.Net + t.Tax), sum));
                rates = [.. rates.Select(r => r is null || (whole && r == 0m) ? only : r)];
            }
        }
        else
        {
            // the rate that is printed at a line is what the buyer owes itself
            rates = [.. rates.Select(_ => (decimal?)0m)];
        }

        var lines = read.Lines.Select((l, i) => l with { TaxPercent = rates[i] ?? 0m, TaxCategory = rates[i] is null or 0m && !(rates[i] is null && taxed) ? category : null }).ToList();
        return read with
        {
            Lines = lines,

            // the sentence goes with the amounts, so it reaches the document
            Taxes = category is not null && read.Taxes.Count == 0 && lines.All(l => l.TaxCategory == category) ? [new ReadTaxDto(category, 0m, lines.Sum(l => l.Net), 0m, reason)] : read.Taxes,
        };
    }

    /// <summary>
    /// The lines without tax when their prices include it: the paper says so, or they add up to the total with tax and not to the one without. The cents that rounding leaves
    /// go to the largest line of the rate, so the net amount of the paper stays.
    /// </summary>
    private static ReadInvoiceDto Net(ReadInvoiceDto read, bool said)
    {
        var sum = read.Lines.Sum(l => l.Net);
        var gross = read.Totals?.Gross ?? (read.Taxes.Count > 0 ? read.Taxes.Sum(t => t.Net + t.Tax) : null);
        var net = read.Totals?.Net ?? (read.Taxes.Count > 0 ? read.Taxes.Sum(t => t.Net) : (decimal?)null) ?? (gross - read.Totals?.Tax);
        if (read.Lines.All(l => l.TaxPercent == 0m) || Same(net, sum) || !(said || (net is not null && Same(gross, sum))))
        {
            return read;
        }

        var lines = read.Lines.Select(l => l with { Net = NetOf(l.Net, l.TaxPercent)!.Value, UnitPrice = Math.Round(l.UnitPrice / (1m + (l.TaxPercent / 100m)), 6, MidpointRounding.AwayFromZero) }).ToList();
        foreach (var rate in lines.GroupBy(l => l.TaxPercent).ToList())
        {
            var printed = read.Taxes.Where(t => t.Percent == rate.Key).Select(t => (decimal?)t.Net).FirstOrDefault() ?? (rate.Count() == lines.Count ? net ?? NetOf(gross, rate.Key) : null);
            if (printed - rate.Sum(l => l.Net) is { } rest and not 0m && Math.Abs(rest) <= 0.01m * rate.Count())
            {
                var largest = lines.IndexOf(rate.MaxBy(l => Math.Abs(l.Net))!);
                lines[largest] = lines[largest] with { Net = lines[largest].Net + rest };
            }
        }

        return read with { Lines = lines };
    }

    private static bool Same(decimal? total, decimal sum) => total is { } amount && Math.Abs(amount - sum) <= StatedTotals.Tolerance;

    private static decimal? NetOf(decimal? gross, decimal percent) => gross is { } amount ? Cents(amount * 100m / (100m + percent)) : null;

    private static ReadPartyDto? PartyOf(JsonElement seller, Check check)
    {
        var party = new ReadPartyDto
        {
            Name = check.Printed(check.NotOwn(Text(seller, "name", 200))),
            Street = check.Printed(Text(seller, "street", 200)),
            PostalCode = check.Printed(Text(seller, "postalCode", 20)),
            City = check.Printed(Text(seller, "city", 100)),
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

    /// <summary>A rate; null when there is none, which is something else than zero.</summary>
    private static decimal? Percent(JsonElement parent, string name) => Number(parent, name) is { } rate and >= 0m and <= 100m ? Cents(rate) : null;

    private static bool Flag(JsonElement parent, string name) => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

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

        /// <summary>An amount that stands in the file, with or without its cents when it has none. Zero is what a paper often leaves out: it needs no print.</summary>
        public decimal? Printed(decimal? value) =>
            value is not { } amount || amount == 0m || source is null
            || Printed(Math.Abs(amount).ToString("F2", CultureInfo.InvariantCulture)) is not null
            || (amount == decimal.Truncate(amount) && Printed(Math.Abs(amount).ToString("F0", CultureInfo.InvariantCulture)) is not null)
                ? value
                : null;
    }
}
