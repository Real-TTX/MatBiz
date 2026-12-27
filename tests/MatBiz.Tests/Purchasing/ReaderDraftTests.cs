using System.Globalization;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing;
using MatBiz.Tests.Documents;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;

namespace MatBiz.Tests.Purchasing;

/// <summary>
/// The draft of an ordinary invoice from Germany, whoever read the file (C-06). What is expected of MatBiz alone and of InvoiceMesh was written down by running this class
/// against the state before the assistant: whatever is done for the answers of a model must not change it. The assistant has its own class over the same papers.
/// </summary>
[Collection(PurchasingCollection.Name)]
public sealed class ReaderDraftTests(PurchasingFactory app)
{
    /// <summary>What MatBiz alone makes of the papers of <see cref="TypicalInvoice.Papers"/>.</summary>
    private static readonly string[] Alone =
    [
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Summe zu 19 %: 1 x 200.00 = 200.00 input 19 | 200.00 + 38.00 = 238.00 pay 238.00 stated 238.00 | guessed",
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Summe zu 7 %: 1 x 50.00 = 50.00 input 7 | 50.00 + 3.50 = 53.50 pay 53.50 stated 53.50 | guessed",
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Summe zu 19 %: 1 x 200.00 = 200.00 input 19 | Summe zu 7 %: 1 x 50.00 = 50.00 input 7 | 250.00 + 41.50 = 291.50 pay 291.50 stated 291.50 | guessed",
        "2026-06-10 2026-06-05 EUR input | 2 % 14 of 0 days | Summe zu 19 %: 1 x 200.00 = 200.00 input 19 | 200.00 + 38.00 = 238.00 pay 238.00 stated 238.00 | guessed",
    ];

    /// <summary>What it makes of the answers of InvoiceMesh.</summary>
    private static readonly string[] OfInvoiceMesh =
    [
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Kabel: 1 x 200.00 = 200.00 input 19 | 200.00 + 38.00 = 238.00 pay 238.00 stated 238.00 | guessed",
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Buch: 1 x 50.00 = 50.00 input 7 | 50.00 + 3.50 = 53.50 pay 53.50 stated 53.50 | guessed",
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Kabel: 1 x 200.00 = 200.00 input 19 | Buch: 1 x 50.00 = 50.00 input 7 | 250.00 + 41.50 = 291.50 pay 291.50 stated 291.50 | guessed",
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Kabel: 1 x 200.00 = 200.00 input 19 | 200.00 + 38.00 = 238.00 pay 238.00 stated 238.00 | guessed",

        // a rate at the totals only: the draft is the old one, exemption_reason_missing is the hint that came with C-06
        "2026-06-10 2026-06-05 EUR input | 0 % 0 of 0 days | Kabel: 1 x 200.00 = 200.00 input 0 | 200.00 + 0.00 = 200.00 pay 200.00 stated 238.00 | exemption_reason_missing guessed stated_unusable total_guess_differs",
    ];

    [DatabaseFact]
    public async Task MatBiz_alone_makes_the_draft_it_always_made()
    {
        var made = new List<string>();
        foreach (var paper in TypicalInvoice.Papers)
        {
            var (_, admin) = await app.CompanyAsync();
            await app.VendorAsync(admin);
            made.Add(await TypicalInvoice.DraftAsync(app, admin, paper));
        }

        Assert.Equal(Alone, made);
    }

    [DatabaseFact]
    public async Task InvoiceMesh_makes_the_draft_it_always_made()
    {
        var made = new List<string>();
        foreach (var paper in TypicalInvoice.Papers.Append(TypicalInvoice.RateAtTotals))
        {
            await using var mesh = await InvoiceMeshTests.Mesh.StartAsync(http =>
                http.Request.Path.Value!.EndsWith("/extracted", StringComparison.Ordinal) ? Results.Text(TypicalInvoice.Extracted(paper), "application/json") : null);
            var (company, admin) = await app.CompanyAsync();
            await app.VendorAsync(admin);
            await app.SetAsync(company.Id, ModuleIds.Purchasing, PurchasingModule.RecognizerUrlKey, mesh.Address);
            await app.SetAsync(company.Id, ModuleIds.Purchasing, PurchasingModule.RecognizerKeyKey, "im_only-for-this-test");
            made.Add(await TypicalInvoice.DraftAsync(app, admin, paper));
        }

        Assert.Equal(OfInvoiceMesh, made);
    }
}

/// <summary>Ordinary invoices of a supplier from Germany, as text, as InvoiceMesh reads them and as a model does.</summary>
internal static class TypicalInvoice
{
    /// <summary>With 19 %, with 7 %, with both and with a cash discount.</summary>
    public static IReadOnlyList<string> Papers { get; } = ["19", "7", "both", "discount"];

    /// <summary>With 19 %, which InvoiceMesh finds at the totals and at no line.</summary>
    public const string RateAtTotals = "rate at the totals";

    private static readonly (string Name, decimal Net, decimal Percent)[] Cable = [("Kabel", 200m, 19m)];

    private static readonly (string Name, decimal Net, decimal Percent)[] Book = [("Buch", 50m, 7m)];

    /// <summary>The file: the invoice on its first page, the terms of the supplier on the others.</summary>
    public static byte[] Pdf(string paper, int pages)
    {
        var items = Items(paper);
        string[] first =
        [
            "HiFi-Versand GmbH", "Landsberger Str. 101", "80339 Muenchen", "Rechnungsnummer: TR-1", "Rechnungsdatum: 10.06.2026", "Lieferdatum: 05.06.2026", "USt-IdNr. DE136695976",
            .. items.Select(i => $"{i.Name} 1 {German(i.Net)} {German(i.Net)}"),
            "Summe netto " + German(items.Sum(i => i.Net)),
            .. items.Select(i => $"MwSt {i.Percent:0} % auf {German(i.Net)} {German(TaxOf(i))}"),
            $"Gesamtbetrag {German(Gross(items))} EUR",
            .. paper == "discount" ? ["2 % Skonto innerhalb von 14 Tagen"] : Array.Empty<string>(),
            "IBAN DE89 3704 0044 0532 0130 00",
        ];
        return StrangerPdf.Pages([first, .. Enumerable.Range(2, pages - 1).Select(p => new[] { "Allgemeine Bedingungen", $"Seite {p}: Es gilt, was vereinbart ist." })]);
    }

    /// <summary>What InvoiceMesh says of it.</summary>
    public static string Extracted(string paper)
    {
        var items = Items(paper);
        var lines = items.Select(i => $$"""{ "fields": { "BT-153": { "value": "{{i.Name}}" }, "BT-129": { "value": "1" }, "BT-146": { "value": "{{Point(i.Net)}}" }, "BT-131": { "value": "{{Point(i.Net)}}" }, "BT-151": { "value": "S" }{{(paper == RateAtTotals ? string.Empty : $", \"BT-152\": {{ \"value\": \"{Point(i.Percent)}\" }}")}} } }""");
        var taxes = items.Select(i => $$"""{ "fields": { "BT-116": { "value": "{{Point(i.Net)}}" }, "BT-117": { "value": "{{Point(TaxOf(i))}}" }, "BT-118": { "value": "S" }, "BT-119": { "value": "{{Point(i.Percent)}}" } } }""");
        return $$"""
            { "corrected": { "fields": {
                "BT-1": { "value": "TR-1" }, "BT-2": { "value": "2026-06-10" }, "BT-3": { "value": "380" }, "BT-5": { "value": "EUR" }, "BT-72": { "value": "2026-06-05" }, "BT-27": { "value": "HiFi-Versand GmbH" },
                "BT-31": { "value": "DE136695976" }, "BT-109": { "value": "{{Point(items.Sum(i => i.Net))}}" }, "BT-110": { "value": "{{Point(items.Sum(TaxOf))}}" },
                "BT-112": { "value": "{{Point(Gross(items))}}" }, "BT-115": { "value": "{{Point(Gross(items))}}" } },
              "groups": { "BG-25": [ {{string.Join(',', lines)}} ], "BG-23": [ {{string.Join(',', taxes)}} ] } } }
            """;
    }

    /// <summary>What a model says of it.</summary>
    public static string Answer(string paper)
    {
        var items = Items(paper);
        var lines = items.Select(i => $$"""{ "name": "{{i.Name}}", "quantity": 1, "unitPrice": {{Point(i.Net)}}, "net": {{Point(i.Net)}}, "taxPercent": {{Point(i.Percent)}} }""");
        var taxes = items.Select(i => $$"""{ "percent": {{Point(i.Percent)}}, "net": {{Point(i.Net)}}, "tax": {{Point(TaxOf(i))}} }""");
        var discount = paper == "discount" ? """, "cashDiscountPercent": 2, "cashDiscountDays": 14""" : string.Empty;
        return $$"""
            { "kind": "invoice", "number": "TR-1", "invoiceDate": "2026-06-10", "supplyDate": "2026-06-05", "currency": "EUR", "seller": { "name": "HiFi-Versand GmbH", "vatId": "DE136695976" },
              "lines": [ {{string.Join(',', lines)}} ], "taxes": [ {{string.Join(',', taxes)}} ],
              "totals": { "net": {{Point(items.Sum(i => i.Net))}}, "tax": {{Point(items.Sum(TaxOf))}}, "gross": {{Point(Gross(items))}} }{{discount}} }
            """;
    }

    /// <summary>
    /// The draft that is made of the file, in a few words, with the codes of what is said of it. The one of five pages has to be the same, except for the codes in
    /// <paramref name="longer"/>, which only it has.
    /// </summary>
    public static async Task<string> DraftAsync(PurchasingFactory app, BizActor actor, string paper, params string[] longer)
    {
        var one = await DraftAsync(app, actor, paper, 1);
        var five = await DraftAsync(app, actor, paper, 5);
        Assert.Equal(one.Draft, five.Draft);
        Assert.Equal(one.Checks.Concat(longer).Order(StringComparer.Ordinal), five.Checks);
        return one.Draft + " | " + string.Join(' ', one.Checks);
    }

    private static async Task<(string Draft, IEnumerable<string> Checks)> DraftAsync(PurchasingFactory app, BizActor actor, string paper, int pages)
    {
        var draft = (await app.ImportAsync(actor, Pdf(paper, pages), "typical.pdf")).Document;
        var checks = await app.ChecksAsync(actor, draft.Id);
        string[] said =
        [
            string.Create(CultureInfo.InvariantCulture, $"{draft.DocumentDate:yyyy-MM-dd} {draft.SupplyDate:yyyy-MM-dd} {draft.Currency} {draft.TaxCase}{(draft.ContactId is null ? " nobody" : string.Empty)}"),
            string.Create(CultureInfo.InvariantCulture, $"{draft.CashDiscountPercent:0.##} % {draft.CashDiscountDays} of {draft.PaymentTermDays} days"),
            .. draft.Lines.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Name}: {l.Quantity:0.##} x {l.UnitPrice:0.00} = {l.StatedAmount:0.00} {l.TaxCase} {l.TaxPercent:0.##}")),
            string.Create(CultureInfo.InvariantCulture, $"{draft.Totals.Net:0.00} + {draft.Totals.Tax:0.00} = {draft.Totals.Gross:0.00} pay {draft.Totals.Payable:0.00} stated {draft.Stated?.Gross:0.00}"),
        ];

        // the second one is a duplicate of the first
        return (string.Join(" | ", said), checks.Keys.Where(k => !k.StartsWith("duplicate", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList());
    }

    private static (string Name, decimal Net, decimal Percent)[] Items(string paper) => paper switch { "7" => Book, "both" => [.. Cable, .. Book], _ => Cable };

    private static decimal TaxOf((string Name, decimal Net, decimal Percent) item) => item.Net * item.Percent / 100m;

    private static decimal Gross((string Name, decimal Net, decimal Percent)[] items) => items.Sum(i => i.Net + TaxOf(i));

    private static string Point(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);

    private static string German(decimal amount) => Point(amount).Replace('.', ',');
}
