using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Transfer;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Transfer;
using MatBiz.Tests.Documents;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Used.UsedKit;

namespace MatBiz.Tests.Used;

/// <summary>Used goods from the condition to the invoice (E-01).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class UsedTests(PaymentsFactory app)
{
    private const string Note = "Haube mit leichten Kratzern, Tonarm einwandfrei.";

    [DatabaseFact]
    public async Task A_used_single_piece_keeps_its_condition_and_is_sold_under_the_margin_scheme()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.ItemAsync(admin, "Thorens TD 160", 449m);
        using var client = app.ClientAs(admin);

        // nobody described it yet
        Assert.Equal((0, null), await GetAsync(item) is var empty ? (empty.Revision, empty.Condition) : default);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "used_unknown_condition"), await RefusedAsync(item, new UsedItemInput { Condition = "fast neu" }));
        var service = await app.ItemAsync(admin, "Einmessen", 85m, ItemKind.Service);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "used_goods_only"), await RefusedAsync(service, new UsedItemInput { MarginScheme = true }));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(UsedApi + "items/" + service, UriKind.Relative))).StatusCode);

        using (var put = await client.PutAsJsonAsync(
            UsedApi + "items/" + item, new UsedItemInput { Condition = "gebraucht", ConditionNote = Note, SerialNumber = " 48217 ", IsUnique = true, MarginScheme = true }, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var piece = await GetAsync(item);
        Assert.Equal(("gebraucht", "Gebraucht", Note, "48217", true, true, UsedItemStatus.Available), (piece.Condition, piece.ConditionName, piece.ConditionNote, piece.SerialNumber, piece.IsUnique, piece.MarginScheme, piece.Status));

        // an old revision changes nothing
        Assert.Equal((HttpStatusCode.Conflict, "conflict"), await RefusedAsync(item, new UsedItemInput { Revision = piece.Revision + 7, Condition = "neu" }));

        // the quote: the final price in a net document, no tax on it, 19 % on the shipping
        await app.BuyAsync(admin, item, 249m);
        var quote = await app.SaleDraftAsync(admin, SalesDocuments.Quote, [item], d => d with { PriceMode = Domain.PriceMode.Net }, Line("Versand", 1m, 10m));
        AssertSums(quote);
        quote = await app.ActAsync(admin, quote, QuoteActions.Send);
        var accepted = await app.ActAsync(admin, quote, QuoteActions.Accept);
        var order = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Order, [accepted.Id])));
        AssertSums(order);
        order = await app.ActAsync(admin, order, OrderActions.Confirm);
        var draft = await app.PartAsync(admin, order);
        AssertSums(draft);
        var invoice = await app.IssueAsync(admin, draft);
        AssertSums(invoice);
        Assert.Contains(invoice.Notes, n => n.Text.Contains("\u00a7 25a UStG", StringComparison.Ordinal));
        Assert.Equal((UsedItemStatus.Sold, (Guid?)invoice.Id), await GetAsync(item) is var sold ? (sold.Status, sold.SoldDocumentId) : default);

        async Task<UsedItemDto> GetAsync(Guid id) => (await client.GetFromJsonAsync<UsedItemDto>(UsedApi + "items/" + id, PageKit.Json))!;

        async Task<(HttpStatusCode, string?)> RefusedAsync(Guid id, UsedItemInput input)
        {
            using var answer = await client.PutAsJsonAsync(UsedApi + "items/" + id, input, PageKit.Json);
            return (answer.StatusCode, (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        static void AssertSums(DocumentDto document)
        {
            Assert.Equal(TaxCaseKeys.Margin, document.Lines[0].TaxCase);
            Assert.Equal((459m, 1.90m, 460.90m), (document.Totals.Net, document.Totals.Tax, document.Totals.Gross));
        }
    }

    [DatabaseFact]
    public async Task A_price_left_out_of_a_change_stays_and_null_takes_it_away()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.ItemAsync(admin, "Dual 1229", 390m);
        using var client = app.ClientAs(admin);
        await PutAsync("""{ "condition": "gebraucht", "isUnique": true, "marginScheme": true, "purchasePrice": 120.5, "purchaseDate": "2026-06-01" }""");
        await PutAsync("""{ "condition": "neu", "isUnique": true, "marginScheme": true }""");
        var piece = await app.PieceAsync(admin, item);
        Assert.Equal(("neu", 120.5m, new DateOnly(2026, 6, 1)), (piece.Condition, piece.PurchasePrice, piece.PurchaseDate));

        await PutAsync("""{ "condition": "neu", "isUnique": true, "marginScheme": true, "purchasePrice": null, "purchaseDate": null }""");
        piece = await app.PieceAsync(admin, item);
        Assert.Equal((null, null), (piece.PurchasePrice, piece.PurchaseDate));

        async Task PutAsync(string json)
        {
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var answer = await client.PutAsync(new Uri(UsedApi + "items/" + item, UriKind.Relative), content);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task Articles_from_a_spreadsheet_bring_their_condition_and_margin_scheme()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.ItemAsync(admin, "Marantz 2270", 1290m, number: "M-2270");

        var refused = await ImportAsync(admin, "Artikelnummer;Zustand;Einzelst\u00fcck;Differenzbesteuerung;Seriennummer\nM-2270;fast neu;ja;x;2270-1\nM-9999;Gebraucht;ja;x;1\nM-2270;Gebraucht;vielleicht;x;1\n", dryRun: false);
        Assert.Equal((3, 0, 0), (refused.Rows, refused.Valid, refused.Imported));
        Assert.Equal([(2, "condition"), (3, "itemNumber"), (4, "isUnique")], refused.Errors.Select(e => (e.Line, e.Field)));
        Assert.Equal(0, (await app.PieceAsync(admin, item)).Revision);

        const string Good = "Artikelnummer;Zustand;Einzelst\u00fcck;Differenzbesteuerung;Seriennummer;Ankaufpreis\nM-2270;Gebraucht;ja;x;2270-1;820,50\n";
        var check = await ImportAsync(admin, Good, dryRun: true);
        Assert.True((check.Valid, check.Imported) == (1, 0), string.Join(" | ", check.Errors.Select(e => $"{e.Line} {e.Field} {e.Message}")));
        Assert.Equal((1, 1), await ImportAsync(admin, Good, dryRun: false) is var run ? (run.Valid, run.Imported) : default);
        var piece = await app.PieceAsync(admin, item);
        Assert.Equal(("gebraucht", true, true, "2270-1", (decimal?)820.50m), (piece.Condition, piece.IsUnique, piece.MarginScheme, piece.SerialNumber, piece.PurchasePrice));

        // a column the file does not have stays as it is, also the purchase price for one who may not see it
        var writer = TestActors.Person(company, UsedRights.Read, UsedRights.Write, "items.read", Contracts.Rights.KernelRights.TransferImport);
        Assert.Equal(1, (await ImportAsync(writer, "Artikelnummer;Zustand\nM-2270;b-ware\n", dryRun: false)).Imported);
        piece = await app.PieceAsync(admin, item);
        Assert.Equal(("b-ware", true, true, "2270-1", (decimal?)820.50m), (piece.Condition, piece.IsUnique, piece.MarginScheme, piece.SerialNumber, piece.PurchasePrice));

        Task<ImportSummaryDto> ImportAsync(Kernel.Hosting.BizActor actor, string csv, bool dryRun) => app.AsAsync(actor, sp =>
        {
            var bytes = Encoding.UTF8.GetBytes(csv);
            return sp.GetRequiredService<ITransfers>().ImportFileAsync(UsedItemList.Id, new FileUpload("gebraucht.csv", bytes.Length, new MemoryStream(bytes)), dryRun);
        });
    }

    [DatabaseFact]
    public async Task A_voucher_gets_its_number_on_issue_and_sets_the_purchase_price()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m);

        // the invoice waits for price and voucher; the quote only says so
        var sale = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item]);
        Assert.Equal([UsedError.PurchasePriceMissing, UsedError.VoucherMissing], (await ProblemsAsync(() => app.IssueAsync(admin, sale))).Order());
        var quote = await app.SaleDraftAsync(admin, SalesDocuments.Quote, [item]);
        Assert.Equal(QuoteStates.Sent, (await app.ActAsync(admin, quote, QuoteActions.Send)).State);
        await app.PiecesAsync(admin, p => p.SaveAsync(item, Known(249m)));
        Assert.Equal([UsedError.VoucherMissing], await ProblemsAsync(() => app.IssueAsync(admin, sale)));

        var draft = await app.VoucherDraftAsync(admin, item, 260m, Today.AddDays(-3));
        Assert.Null(draft.Number);
        Assert.Equal(TaxCaseKeys.InputNone, draft.TaxCase);
        var voucher = await app.ActAsync(admin, draft, VoucherActions.Issue);
        Assert.Equal("AK-2026-0001", voucher.Number);
        Assert.Equal((0m, 260m), (voucher.Totals.Tax, voucher.Totals.Gross));
        var piece = await app.PieceAsync(admin, item);
        Assert.Equal((260m, Today.AddDays(-3), voucher.Id, "AK-2026-0001", "voucher"), (piece.PurchasePrice, piece.PurchaseDate, piece.VoucherId, piece.VoucherNumber, piece.PurchaseLocked));

        // the price of a voucher is not typed over, and the piece is not bought twice
        Assert.Equal("used_price_locked", await CodeAsync(() => app.PiecesAsync(admin, p => p.SaveAsync(item, Known(1m)))));
        Assert.Equal([UsedError.PieceInStock], await ProblemsAsync(() => app.BuyAsync(admin, item, 10m)));

        // cancelled, the price from before is back
        await app.ActAsync(admin, voucher, VoucherActions.Cancel, "Falscher Verkaeufer");
        Assert.Equal((249m, (Guid?)null), await app.PieceAsync(admin, item) is var before ? (before.PurchasePrice, before.VoucherId) : default);
        await app.BuyAsync(admin, item, 255m);
        await app.IssueAsync(admin, sale);
        Assert.Equal(255m, Assert.Single(await app.EntriesAsync(admin)).PurchasePrice);

        // a voucher whose piece is sold stays
        var last = (await app.PieceAsync(admin, item)).VoucherId!.Value;
        Assert.Equal([UsedError.PieceSold], await ProblemsAsync(async () => await app.ActAsync(admin, await app.GetAsync(admin, last), VoucherActions.Cancel, "Zu spaet")));

        static UsedItemInput Known(decimal price) => new() { Condition = "gebraucht", IsUnique = true, MarginScheme = true, PurchasePrice = price };
    }

    [DatabaseFact]
    public async Task A_single_piece_is_sold_once_and_only_with_quantity_one()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);

        // two of it, or the same twice, are not issued
        Assert.Equal([UsedError.UniqueQuantity], (await IssueNewAsync([item], Twice)).Distinct());
        Assert.Equal([UsedError.UniqueQuantity], (await IssueNewAsync([item, item])).Distinct());

        var first = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item]);
        var second = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item]);
        await app.IssueAsync(admin, first);
        Assert.Equal([UsedError.PieceSold], await ProblemsAsync(() => app.IssueAsync(admin, second)));

        // back again, it can be sold again
        var cancelled = await app.CancelAsync(admin, first.Id);
        Assert.Equal(InvoiceStates.Cancelled, cancelled.State);
        Assert.Equal(UsedItemStatus.Available, (await app.PieceAsync(admin, item)).Status);
        await app.IssueAsync(admin, second);
        Assert.Equal((UsedItemStatus.Sold, (Guid?)second.Id), await app.PieceAsync(admin, item) is var piece ? (piece.Status, piece.SoldDocumentId) : default);

        async Task<IReadOnlyList<string>> IssueNewAsync(Guid[] items, Func<DocumentInput, DocumentInput>? change = null)
        {
            var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, items, change);
            return await ProblemsAsync(() => app.IssueAsync(admin, draft));
        }

        static DocumentInput Twice(DocumentInput input) => input with { Lines = [.. input.Lines!.Select(l => l with { Quantity = 2m })] };
    }

    [DatabaseFact]
    public async Task Of_two_invoices_for_one_piece_at_once_exactly_one_is_issued()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        var drafts = new[] { await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item]), await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item]) };
        app.Probe.IssueDelay[company] = TimeSpan.FromMilliseconds(300);
        var results = await Task.WhenAll(drafts.Select(d => ProblemsAsync(() => app.IssueAsync(admin, d))));
        app.Probe.IssueDelay.TryRemove(company, out _);

        Assert.Single(results, r => r.Count == 0);
        Assert.Equal([UsedError.PieceSold], results.Single(r => r.Count > 0));
        Assert.Single(await app.EntriesAsync(admin));

        // the one that lost used no number: the next invoice has the next one
        var stored = new[] { await app.GetAsync(admin, drafts[0].Id), await app.GetAsync(admin, drafts[1].Id) };
        var won = Assert.Single(stored, d => d.Number is not null);
        Assert.Equal(DocumentPhase.Draft, stored.Single(d => d.Number is null).Phase);
        var next = await app.SellAsync(admin, await app.BoughtAsync(admin, "Dual 1219", 189m, 60m));
        Assert.Equal(int.Parse(won.Number![^4..], System.Globalization.CultureInfo.InvariantCulture) + 1, int.Parse(next.Number![^4..], System.Globalization.CultureInfo.InvariantCulture));
    }

    [DatabaseFact]
    public async Task Only_a_marked_item_is_sold_under_the_margin_scheme_and_a_marked_one_without_it_is_noticed()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var plain = await app.ItemAsync(admin, "Neuware", 100m);
        Assert.Equal([UsedError.NotMarginItem], await ProblemsAsync(async () => await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [plain], AsMargin))));
        Assert.Equal([UsedError.NotMarginItem], await ProblemsAsync(async () =>
            await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [], null, Line("Ohne Artikel", 1m, 50m) with { TaxCase = TaxCaseKeys.Margin }))));

        var marked = await app.BoughtAsync(admin);
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [marked], AsStandard);
        var notice = Assert.Single((await app.GetAsync(admin, draft.Id)).Problems, p => p.Code == UsedError.MarginExpected);
        Assert.False(notice.Blocking);
        await app.IssueAsync(admin, draft);
        Assert.Empty(await app.EntriesAsync(admin));
        Assert.Equal(UsedItemStatus.Sold, (await app.PieceAsync(admin, marked)).Status);

        static DocumentInput AsMargin(DocumentInput input) => input with { Lines = [.. input.Lines!.Select(l => l with { TaxCase = TaxCaseKeys.Margin })] };
        static DocumentInput AsStandard(DocumentInput input) => input with { Lines = [.. input.Lines!.Select(l => l with { TaxCase = TaxCaseKeys.Taxable })] };
    }

    [DatabaseFact]
    public Task A_zugferd_invoice_states_no_tax_for_the_piece_and_never_what_it_cost() => StatesNoTaxAsync(EInvoiceFormat.Zugferd, "used-zugferd");

    [DatabaseFact]
    public Task An_xrechnung_states_no_tax_for_the_piece_and_never_what_it_cost() => StatesNoTaxAsync(EInvoiceFormat.XRechnung, "used-standard");

    [DatabaseFact]
    public async Task Switched_off_the_module_is_gone_and_its_data_stay()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        await app.SellAsync(admin, item);
        using var client = app.ClientAs(admin);
        await app.SwitchAsync(company, on: false);

        foreach (var path in new[] { "items/" + item, "margins", "vouchers" })
        {
            using var answer = await client.GetAsync(new Uri(UsedApi + path, UriKind.Relative));
            Assert.Equal((HttpStatusCode.NotFound, "module_off"), (answer.StatusCode, (await answer.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/used", UriKind.Relative))).StatusCode);
        await app.AsAsync(admin, async sp =>
        {
            var margins = sp.GetRequiredService<IMarginReader>();
            Assert.False(margins.Available);
            Assert.Empty((await margins.TotalsAsync(June.From!.Value, June.To!.Value)).Rates);
            Assert.Null(await sp.GetRequiredService<IUsedItemReader>().FindAsync(item));
        });

        await app.SwitchAsync(company, on: true);
        Assert.Equal(UsedItemStatus.Sold, (await app.PieceAsync(admin, item)).Status);
        Assert.Equal(200m, (await app.TotalsAsync(admin)).Margin);
        Assert.Equal(200m, (await app.AsAsync(admin, sp => sp.GetRequiredService<IMarginReader>().TotalsAsync(June.From!.Value, June.To!.Value))).Margin);
    }

    private async Task StatesNoTaxAsync(EInvoiceFormat format, string keep)
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin, cost: 217.43m);
        var draft = await app.SaleDraftAsync(
            admin,
            InvoicingDocuments.Invoice,
            [item],
            d => d with { EInvoiceFormat = format, BuyerReference = "04011000-12345-03", Contact = d.Contact! with { InvoiceEmail = "rechnung@elbblick.example" }, PriceMode = Domain.PriceMode.Net },
            Line("Versand", 1m, 10m));
        var invoice = await app.IssueAsync(admin, draft);

        var paper = await app.PaperAsync(admin, invoice.Id);
        
        // the text of a page has no space where a line ends
        Assert.Contains("\u00a725aUStG", paper.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\u00a0", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("Zustand: Gebraucht", paper, StringComparison.Ordinal);
        Assert.Contains("SN-1", paper, StringComparison.Ordinal);
        Assert.Contains("460,90", paper, StringComparison.Ordinal);

        // the tax in 449.00, in the margin, the margin itself, its net amount and the purchase price
        string[] secrets = ["71,69", "71.69", "36,98", "36.98", "231,57", "231.57", "194,59", "194.59", "217,43", "217.43"];
        Assert.All(secrets, s => Assert.DoesNotContain(s, paper, StringComparison.Ordinal));

        var xml = Encoding.UTF8.GetString((await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentOutput>().XmlAsync(invoice.Id))).Content);
        EInvoiceIssueTests.Keep(keep, Encoding.UTF8.GetBytes(xml));
        Assert.Contains("VATEX-EU-F", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Zustand: Gebraucht", xml, StringComparison.Ordinal);
        Assert.All(secrets, s => Assert.DoesNotContain(s, xml, StringComparison.Ordinal));
        Assert.DoesNotContain("217", UsedKit.WithoutIds(JsonSerializer.Serialize(invoice.Lines, PageKit.Json)), StringComparison.Ordinal);
    }
}
