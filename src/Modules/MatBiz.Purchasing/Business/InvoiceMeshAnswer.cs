using System.Globalization;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Kernel.Texts;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The answers of InvoiceMesh as MatBiz has them (W-04): <c>/extracted</c> is an invoice in the business terms of EN 16931 (<c>BT-1</c>, <c>BG-25</c>), every value a
/// text (dates <c>yyyy-MM-dd</c>, numbers with a point). It comes from another program and is held to limits; what is missing stays missing. Pure.
/// </summary>
internal static class InvoiceMeshAnswer
{
    /// <summary>The most lines a document of the core has.</summary>
    private const int MostLines = 1000;

    private const int MostRows = 100;

    private const int MostFindings = 500;

    /// <summary>The largest amount an answer may name; beyond it a number is unreadable, not large.</summary>
    private const decimal MaxNumber = 1_000_000_000_000m;

    /// <summary>What was read; null when the answer has nothing an invoice would have.</summary>
    public static ReadInvoiceDto? Read(JsonElement answer)
    {
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("corrected", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var head = Terms(data);
        var rows = Rows(data, "BG-25", MostLines + 1);
        var omitted = rows.Count is 0 or > MostLines;
        var supply = head.Date("BT-72");
        var totals = new ReadTotalsDto(
            head.Amount("BT-106"), head.Amount("BT-109"), head.Amount("BT-110"), head.Amount("BT-112"), head.Amount("BT-113") ?? 0m, head.Amount("BT-114") ?? 0m, head.Amount("BT-115"));
        var read = new ReadInvoiceDto
        {
            Source = InvoiceSources.Recognized,
            Kind = InvoiceTerms.IsCreditNote(head.Text("BT-3", 10)) ? ReadInvoiceKind.CreditNote : ReadInvoiceKind.Invoice,
            Seller = new ReadPartyDto
            {
                Name = head.Text("BT-27", 200),
                Street = head.Text("BT-35", 200),
                Street2 = head.Text("BT-36", 200),
                PostalCode = head.Text("BT-38", 20),
                City = head.Text("BT-37", 100),
                Country = head.Country("BT-40"),
                VatId = head.Compact("BT-31", 50),
                TaxNumber = head.Text("BT-32", 50),
                Email = head.Text("BT-43", 200),
                Iban = head.Compact("BT-84", 50),
                Bic = head.Compact("BT-86", 20),
            },
            Buyer = new ReadPartyDto
            {
                Name = head.Text("BT-44", 200),
                Street = head.Text("BT-50", 200),
                Street2 = head.Text("BT-51", 200),
                PostalCode = head.Text("BT-53", 20),
                City = head.Text("BT-52", 100),
                Country = head.Country("BT-55"),
                VatId = head.Compact("BT-48", 50),
            },
            Number = head.Text("BT-1", 100),
            InvoiceDate = head.Date("BT-2"),
            SupplyDate = supply ?? head.Date("BT-73"),
            SupplyDateTo = supply is null ? head.Date("BT-74") : null,
            DueDate = head.Date("BT-9"),
            OrderReference = head.Text("BT-13", 100),
            PrecedingInvoice = head.Text("BT-25", 100),
            Currency = head.Compact("BT-5", 3),
            Lines = omitted ? [] : [.. rows.Select(LineOf)],
            LinesOmitted = omitted,
            Allowances =
            [
                .. Rows(data, "BG-20", MostRows).Select(r => new ReadAllowanceDto(false, r.Amount("BT-92") ?? 0m, r.Text("BT-97", 200), r.Compact("BT-95", 3), r.Percent("BT-96"))),
                .. Rows(data, "BG-21", MostRows).Select(r => new ReadAllowanceDto(true, r.Amount("BT-99") ?? 0m, r.Text("BT-104", 200), r.Compact("BT-102", 3), r.Percent("BT-103"))),
            ],

            // a row without one of its amounts says nothing: nothing is worked out here
            Taxes =
            [
                .. Rows(data, "BG-23", MostRows)
                    .Select(r => (Category: r.Compact("BT-118", 3) ?? "S", Percent: r.Percent("BT-119"), Net: r.Amount("BT-116"), Tax: r.Amount("BT-117"), Reason: r.Text("BT-120", 500)))
                    .Where(r => r is { Net: not null, Tax: not null })
                    .GroupBy(r => (r.Category, r.Percent))
                    .Select(g => new ReadTaxDto(g.Key.Category, g.Key.Percent, g.Sum(r => r.Net!.Value), g.Sum(r => r.Tax!.Value), g.Select(r => r.Reason).FirstOrDefault(r => r is not null))),
            ],
            Totals = totals == new ReadTotalsDto(null, null, null, null) ? null : totals,
            PaymentTerms = head.Text("BT-20", 2000),
            Note = head.Text("BT-22", 5000),
        };
        read = read with { Allowances = [.. read.Allowances.Where(a => a.Amount != 0m)] };
        return read is { Number: null, Seller.Name: null, Seller.VatId: null, Totals: null, Lines.Count: 0, Taxes.Count: 0 } ? null : Signed(read);
    }

    /// <summary>The report as a text a person reads: how many findings, then each one; null when the answer is no report.</summary>
    public static string? Report(JsonElement answer, string language)
    {
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("findings", out var findings) || findings.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var rows = findings.EnumerateArray().Take(MostFindings)
            .Select(f => (
                Severity: Text(f, "severity", 20)?.ToLowerInvariant() is "error" or "warning" ? Text(f, "severity", 20)!.ToLowerInvariant() : "info",
                Rule: Text(f, "ruleId", 50), Message: Text(f, "message", 1000), Location: Text(f, "location", 200)))
            .Where(f => f.Message is not null)
            .ToList();
        var text = new StringBuilder()
            .AppendLine(Kernel.Texts.Text.In(language, "purchasing.InvoiceMesh.Report"))
            .AppendLine(Kernel.Texts.Text.In(language, "purchasing.InvoiceMesh.Count", rows.Count(r => r.Severity == "error"), rows.Count(r => r.Severity == "warning")));
        foreach (var row in rows.OrderBy(r => r.Severity switch { "error" => 0, "warning" => 1, _ => 2 }))
        {
            text.AppendLine().Append(Kernel.Texts.Text.In(language, "purchasing.InvoiceMesh.Severity." + row.Severity));
            if (row.Rule is not null)
            {
                text.Append(' ').Append(row.Rule);
            }

            text.Append(": ").Append(row.Message);
            if (row.Location is not null)
            {
                text.Append(" (").Append(row.Location).Append(')');
            }
        }

        return text.AppendLine().ToString();
    }

    /// <summary>The text <paramref name="name"/> of an object, without control characters and not longer than <paramref name="max"/>; null for none.</summary>
    public static string? Text(JsonElement parent, string name, int max) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? Clean(value.GetString(), max) : null;

    private static ReadLineDto LineOf(Row row)
    {
        var net = row.Amount("BT-131");
        var quantity = row.Number("BT-129") ?? 1m;
        var price = row.Number("BT-146");
        var per = row.Number("BT-149") is { } basis and > 0m ? basis : 1m;
        return new ReadLineDto
        {
            SellerSku = row.Text("BT-155", 100),
            BuyerSku = row.Text("BT-156", 100),
            Barcode = row.Text("BT-157", 50),
            Name = row.Text("BT-153", 1000),
            Description = row.Text("BT-154", 5000) ?? row.Text("BT-127", 5000),
            Quantity = quantity,
            Unit = InvoiceTerms.Unit(row.Text("BT-130", 40)),
            UnitPrice = price ?? (quantity == 0m || net is null ? 0m : net.Value / quantity * per),
            PriceQuantity = per,
            Net = net ?? Cents(quantity * (price ?? 0m) / per),
            TaxCategory = row.Compact("BT-151", 3),
            TaxPercent = row.Percent("BT-152"),
        };
    }

    /// <summary>The amounts of a credit note are below zero here, whatever sign the paper has.</summary>
    private static ReadInvoiceDto Signed(ReadInvoiceDto read)
    {
        var gross = read.Totals?.Gross ?? read.Totals?.Net ?? read.Totals?.Payable
            ?? (read.Taxes.Count > 0 ? read.Taxes.Sum(t => t.Net + t.Tax) : read.Lines.Sum(l => l.Net));
        if (read.Kind == ReadInvoiceKind.Invoice)
        {
            return gross < 0m ? read with { Kind = ReadInvoiceKind.CreditNote } : read;
        }

        return gross <= 0m ? read : read with
        {
            Lines = [.. read.Lines.Select(l => l with { Quantity = -l.Quantity, Net = -l.Net })],
            Allowances = [.. read.Allowances.Select(a => a with { Amount = -a.Amount })],
            Taxes = [.. read.Taxes.Select(t => t with { Net = -t.Net, Tax = -t.Tax })],
            Totals = read.Totals is not { } s ? null : new ReadTotalsDto(-s.Lines, -s.Net, -s.Tax, -s.Gross, -s.Prepaid, -s.Rounding, -s.Payable),
        };
    }

    private static List<Row> Rows(JsonElement data, string group, int most) =>
        data.TryGetProperty("groups", out var groups) && groups.ValueKind == JsonValueKind.Object && groups.TryGetProperty(group, out var rows) && rows.ValueKind == JsonValueKind.Array
            ? [.. rows.EnumerateArray().Take(most).Select(Terms)]
            : [];

    /// <summary>The terms of the invoice or of one row: <c>{"fields": {"BT-1": {"value": "…"}}}</c>.</summary>
    private static Row Terms(JsonElement parent)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty("fields", out var fields) && fields.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in fields.EnumerateObject().Take(500))
            {
                if (InvoiceMeshAnswer.Text(field.Value, "value", 5000) is { } value)
                {
                    values[field.Name] = value;
                }
            }
        }

        return new Row(values);
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string? Clean(string? text, int max)
    {
        if (text is null)
        {
            return null;
        }

        var clean = new string([.. text.Where(c => c == '\n' || !char.IsControl(c))]).Trim();
        if (clean.Length > max)
        {
            clean = clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)];
        }

        return clean.Length == 0 ? null : clean;
    }

    /// <summary>The terms of one place.</summary>
    private sealed class Row(Dictionary<string, string> values)
    {
        public string? Text(string term, int max) => Clean(values.GetValueOrDefault(term), max);

        public string? Compact(string term, int max) =>
            values.GetValueOrDefault(term)?.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant() is { Length: > 0 } text && text.Length <= max ? text : null;

        public string? Country(string term) => Compact(term, 2) is { Length: 2 } code && code.All(char.IsAsciiLetterUpper) ? code : null;

        public decimal? Number(string term) =>
            decimal.TryParse(values.GetValueOrDefault(term), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            && Math.Abs(number) < MaxNumber
                ? number
                : null;

        public decimal? Amount(string term) => Number(term) is { } number ? Cents(number) : null;

        public decimal Percent(string term) => Number(term) is { } rate and >= 0m and <= 100m ? Cents(rate) : 0m;

        public DateOnly? Date(string term) =>
            DateOnly.TryParseExact(values.GetValueOrDefault(term), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) && day.Year is >= 1990 and <= 2200 ? day : null;
    }
}
