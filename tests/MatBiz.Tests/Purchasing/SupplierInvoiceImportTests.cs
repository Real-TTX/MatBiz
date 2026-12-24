using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tests.Purchasing;

/// <summary>The files of suppliers and the drafts they become (W-04).</summary>
[Collection(PurchasingCollection.Name)]
public sealed class SupplierInvoiceImportTests(PurchasingFactory app)
{
    private const string Api = PurchasingFactory.Api;

    [DatabaseFact]
    public async Task An_e_invoice_becomes_a_draft_with_its_supplier_its_order_and_a_match_without_deviation()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, items, order, receipt) = await app.BoughtAsync(admin);
        var paper = SupplierInvoiceKit.PaperOf(order) with { Terms = "#SKONTO#TAGE=14#PROZENT=2.00#" };

        var import = await app.ImportAsync(admin, paper.Xml(), "XRechnung.xml");
        var draft = import.Document;

        // the paper as it is: supplier by its VAT id, number, days, terms and amounts of the supplier
        Assert.Equal((false, ContactMatch.ByVatId, true), (import.AlreadyThere, import.SupplierBy, import.Read!.Exact));
        Assert.Equal((PurchasingDocuments.Invoice, PurchaseInvoiceStates.Draft, (string?)null, (Guid?)supplier.Id), (draft.TypeId, draft.State, draft.Number, draft.ContactId));
        Assert.Equal((paper.Date, paper.Supply, paper.Due), (draft.DocumentDate, draft.SupplyDate, draft.DueDate));
        Assert.Equal(("RE-4711", order.Number, "DE89370400440532013000"), (draft.Field(PurchasingDocuments.ExternalNumber), draft.Field(PurchasingDocuments.OrderReference), draft.Field(PurchasingDocuments.Iban)));
        Assert.Equal("2026-06-15", draft.Field(PurchasingDocuments.ReceivedDate));
        Assert.Equal((275m, 52.25m, 327.25m, 327.25m), (draft.Totals.Net, draft.Totals.Tax, draft.Totals.Gross, draft.Totals.Payable));
        Assert.Equal((2m, new DateOnly(2026, 6, 24)), (draft.Totals.CashDiscount!.Percent, draft.Totals.CashDiscount.Until));

        // our items by the numbers of the supplier, the tax as input tax, goods as what it is spent on
        Assert.Equal([items[0].Id, items[1].Id], draft.Lines.Select(l => l.ItemId!.Value));
        Assert.All(draft.Lines, l => Assert.Equal((TaxCaseKeys.Input, 19m, "goods"), (l.TaxCase, l.TaxPercent, l.Fields[PurchasingDocuments.CostCategory].GetString())));

        var match = await app.MatchAsync(admin, draft.Id);
        Assert.Equal([order.Lines[0].Id, order.Lines[1].Id], match.Lines.Select(l => l.OrderLineId!.Value));
        Assert.All(match.Lines, l => Assert.Equal((Domain.Purchasing.InvoiceMatchResult.Ok, false), (l.Result, l.IsDeviation)));
        Assert.Equal((2m, 2m, 0m, 100m, 100m), (match.Lines[0].Ordered, match.Lines[0].Received, match.Lines[0].BilledBefore, match.Lines[0].UnitPrice, match.Lines[0].OrderPrice!.Value));
        Assert.False(match.HasDeviation);

        // nothing to say against it
        var checks = (await app.InvoicesAsync(admin, i => i.ChecksAsync(draft.Id)))!;
        Assert.Equal((false, true), (checks.NeedsReason, checks.CanApprove));
        Assert.All(checks.Checks, c => Assert.True(c.Severity < InvoiceCheckSeverity.Deviation, c.Code + ": " + c.Text));

        // the chain knows the order and the goods receipt, both ways
        var chain = await app.DocsAsync(admin, d => d.ChainAsync(draft.Id));
        Assert.Equal(new[] { order.Id, receipt.Id }.Order(), chain.Predecessors.Select(p => p.Id).Order());
        Assert.Contains((await app.DocsAsync(admin, d => d.ChainAsync(order.Id))).Successors, s => s.Id == draft.Id);

        var received = Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceReceived));
        Assert.Equal((draft.Id, supplier.Id, order.Id, 327.25m, PurchaseInvoiceStates.Draft), (received.InvoiceId, received.SupplierId!.Value, received.OrderId!.Value, received.Payable, received.State));
        Assert.Equal(275m, received.Lines.Sum(l => l.Net));
        Assert.Empty(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceApproved));
    }

    [DatabaseFact]
    public async Task The_original_file_is_kept_unchanged()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var client = app.ClientAs(admin);

        // bytes nobody would write like that: a comment, odd line ends, a file name that wants to be a path
        var bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(new SupplierPaper().Xml()).Replace("?>\n", "?>\r\n<!-- erzeugt: Programm   X -->\r\n\r\n", StringComparison.Ordinal));
        using var posted = await client.UploadAsync(Api + "invoices/import", bytes, "..\\..\\Rechnung <4711>.xml");
        Assert.Equal(HttpStatusCode.Created, posted.StatusCode);
        var import = JsonSerializer.Deserialize<InvoiceImportDto>(await posted.Content.ReadAsStringAsync(), PageKit.Json)!;
        Assert.Equal($"purchasing/invoices/{import.Document.Id}", posted.Headers.Location!.ToString());

        async Task SameAsync()
        {
            using var original = await client.GetAsync(new Uri($"{Api}invoices/{import.Document.Id}/original", UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, original.StatusCode);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), Convert.ToHexString(SHA256.HashData(await original.Content.ReadAsByteArrayAsync())));

            // it never opens as a page
            Assert.Equal("attachment", original.Content.Headers.ContentDisposition!.DispositionType);
            Assert.Equal("nosniff", original.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.DoesNotContain("html", original.Content.Headers.ContentType!.MediaType!, StringComparison.Ordinal);
        }

        await SameAsync();

        // a change of the draft touches neither the file nor what says which one it is
        var input = DocumentInputs.From(import.Document) with { Subject = "geprueft", Fields = new Dictionary<string, JsonElement> { [PurchasingDocuments.OriginalHash] = JsonSerializer.SerializeToElement("0000") } };
        var changed = await app.DocsAsync(admin, d => d.UpdateAsync(import.Document.Id, input, import.Document.Revision));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), changed.Field(PurchasingDocuments.OriginalHash));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(changed.Id));
        await SameAsync();
    }

    [DatabaseFact]
    public async Task A_file_that_cannot_be_read_becomes_a_draft_all_the_same()
    {
        var (_, admin) = await app.CompanyAsync();
        foreach (var (name, content) in new[]
        {
            ("kaputt.pdf", "%PDF-1.7\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\nxref broken"u8.ToArray()),
            ("fremd.xml", "<?xml version=\"1.0\"?><order><id>1</id></order>"u8.ToArray()),
            ("bombe.xml", "<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY b \"bbbb\"><!ENTITY c \"&b;&b;&b;\">]><a>&c;</a>"u8.ToArray()),
            ("scan.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52]),
        })
        {
            var import = await app.ImportAsync(admin, content, name);
            Assert.Null(import.Read);
            Assert.Equal((PurchasingDocuments.Invoice, 0, DocumentPhase.Draft), (import.Document.TypeId, import.Document.Lines.Count, import.Document.Phase));
            Assert.Equal(InvoiceSources.File, import.Document.Field(PurchasingDocuments.SourceFormat));
            Assert.Equal(InvoiceCheckSeverity.Info, (await app.ChecksAsync(admin, import.Document.Id))["not_read"]);
            await using var original = (await app.InvoicesAsync(admin, i => i.OriginalAsync(import.Document.Id)))!.Content;
            using var copy = new MemoryStream();
            await original.CopyToAsync(copy);
            Assert.Equal(content, copy.ToArray());

            // whoever reads the paper itself writes it into the draft, and it goes its way like any other
            Assert.False((await app.InvoicesAsync(admin, i => i.ChecksAsync(import.Document.Id)))!.CanApprove);
        }
    }

    [DatabaseFact]
    public async Task A_file_that_is_not_what_its_name_says_is_refused()
    {
        var (_, admin) = await app.CompanyAsync();
        var client = app.ClientAs(admin);
        foreach (var (name, content, code) in new[]
        {
            ("rechnung.pdf", "<html><script>alert(1)</script></html>"u8.ToArray(), "type_not_allowed"),
            ("rechnung.pdf", new SupplierPaper().Xml(), "type_mismatch"),
            ("rechnung.xml", "%PDF-1.4\n"u8.ToArray(), "type_mismatch"),
            ("rechnung.html", "<html><body>Rechnung</body></html>"u8.ToArray(), "type_not_allowed"),
            ("rechnung.txt", "Rechnung 1"u8.ToArray(), "type_not_allowed"),
            ("leer.xml", [], "empty"),
        })
        {
            using var answer = await client.UploadAsync(Api + "invoices/import", content, name);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.StatusCode);
            using var problem = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            Assert.Equal((code, "file"), (problem.RootElement.GetProperty("code").GetString(), problem.RootElement.GetProperty("field").GetString()));
        }

        // nothing at all is no file either
        using var none = await client.PostAsync(new Uri(Api + "invoices/import", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, none.StatusCode);
        Assert.Equal(0, (await app.InvoicesAsync(admin, i => i.SummaryAsync())).Drafts);
    }

    [DatabaseFact]
    public async Task The_same_file_twice_gives_the_draft_it_has_also_at_the_same_moment()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var bytes = new SupplierPaper().Xml();
        var both = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.ImportAsync(admin, bytes)));
        Assert.Single(both.Select(b => b.Document.Id).Distinct());
        Assert.Single(both, b => !b.AlreadyThere);
        Assert.Single(await app.EventsAsync<PurchaseInvoiceEvent>(company.Id, PurchasingEvents.InvoiceReceived));

        // under another name it is the same file; another company has its own
        Assert.True((await app.ImportAsync(admin, bytes, "anders.xml")).AlreadyThere);
        var (_, other) = await app.CompanyAsync("Andere");
        Assert.False((await app.ImportAsync(other, bytes)).AlreadyThere);

        // deleted, it may come in again: before the event that says so arrived, and after
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(both[0].Document.Id, both[0].Document.Revision);
            return true;
        });
        var again = await app.ImportAsync(admin, bytes);
        Assert.False(again.AlreadyThere);
        await app.DispatchAsync();
        Assert.True((await app.ImportAsync(admin, bytes)).AlreadyThere);
        Assert.Equal(1, await app.DbAsync(company.Id, db => db.InvoiceImport.CountAsync(i => !i.Released)));
    }

    [DatabaseFact]
    public async Task The_supplier_is_proposed_by_vat_id_then_account_then_name_and_nobody_is_made_up()
    {
        var (_, admin) = await app.CompanyAsync();
        var byVat = await app.VendorAsync(admin, "Umbenannt GmbH", iban: null);
        var byIban = await app.VendorAsync(admin, "Konto GmbH", vatId: null, iban: "DE02120300000000202051");
        var byName = await app.VendorAsync(admin, "Nur Name GmbH", vatId: null, iban: null);
        async Task<(Guid?, string?)> FoundAsync(SupplierPaper paper)
        {
            var import = await app.ImportAsync(admin, paper.Xml());
            return (import.Document.ContactId, import.SupplierBy);
        }

        Assert.Equal((byVat.Id, ContactMatch.ByVatId), await FoundAsync(new SupplierPaper { Number = "1", Iban = byIban.Iban, Seller = byName.Name }));
        Assert.Equal((byIban.Id, ContactMatch.ByIban), await FoundAsync(new SupplierPaper { Number = "2", SellerVat = null, Iban = byIban.Iban, Seller = byName.Name }));
        Assert.Equal((byName.Id, ContactMatch.ByName), await FoundAsync(new SupplierPaper { Number = "3", SellerVat = null, Iban = null, Seller = "nur name gmbh" }));

        // nobody: the names of the paper stand in the draft until a person chooses the supplier
        var unknown = await app.ImportAsync(admin, new SupplierPaper { Number = "4", SellerVat = "DE811569869", Iban = null, Seller = "Fremd GmbH" }.Xml());
        Assert.Equal((null, null, "Fremd GmbH", "80339"), (unknown.Document.ContactId, unknown.SupplierBy, unknown.Document.Contact!.Name, unknown.Document.BillingAddress!.PostalCode));
        Assert.Equal(InvoiceCheckSeverity.Blocking, (await app.ChecksAsync(admin, unknown.Document.Id))["supplier_missing"]);
        Assert.Equal("document_problems", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(unknown.Document.Id))));
    }

    [DatabaseFact]
    public async Task A_credit_note_of_the_supplier_is_a_document_type_of_its_own()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var import = await app.ImportAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Preceding = "RE-4711", Lines = [new("Rabatt", 1m, 50m)] }.Xml());
        Assert.Equal((PurchasingDocuments.CreditNote, DocumentKind.Regular, -1m, 50m, -59.5m), (import.Document.TypeId, import.Document.Kind, import.Document.Lines[0].Quantity, import.Document.Lines[0].UnitPrice, import.Document.Totals.Payable));
        Assert.Equal("RE-4711", import.Document.Field(PurchasingDocuments.InvoiceReference));
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(import.Document.Id));
        Assert.Equal(("EG-2026-0001", PurchaseInvoiceStates.Approved), (approved.Number, approved.State));
    }

    [DatabaseFact]
    public async Task Several_rates_with_an_allowance_and_a_charge_add_up_to_the_paper()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var paper = new SupplierPaper
        {
            Lines = [new("Verstaerker", 1m, 333.33m), new("Fachbuch", 3m, 19.99m, Percent: 7m), new("Gratismuster", 0m, 5m)],
            Allowances = [new(33.33m, "Mengenrabatt"), new(6.9m, "Versand", IsCharge: true), new(1.5m, "Buecherrabatt", Percent: 7m)],
        };
        var draft = await app.ImportAsync(admin, paper);
        Assert.Equal((paper.Net, paper.Payable), (draft.Totals.Net, draft.Totals.Payable));
        Assert.Equal(paper.Taxes.Select(t => (t.Percent, t.Net, t.Tax)).Order(), draft.Totals.TaxLines.Select(t => (t.Percent, t.Net, t.Tax)).Order());
        Assert.DoesNotContain(await app.ChecksAsync(admin, draft.Id), c => c.Value >= InvoiceCheckSeverity.Deviation);

        // one rate only: the allowance is the discount of the document, so the lines know their price after it
        var one = await app.ImportAsync(admin, new SupplierPaper { Number = "2", Lines = [new("Geraet", 1m, 200m)], Allowances = [new(20m, "Aktion")] });
        Assert.Equal((20m, "Aktion", 180m), (one.DiscountAmount, one.DiscountLabel, one.Totals.Net));
        Assert.Equal(180m, (await app.MatchAsync(admin, one.Id)).Lines[0].UnitPrice);
    }

    [DatabaseFact]
    public async Task Rounding_of_the_supplier_stays_and_a_wrong_sum_needs_a_reason()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);

        // a cent more tax than ours: his amount counts, nobody is stopped
        var cent = await app.ImportAsync(admin, new SupplierPaper { TaxOff = 0.01m });
        Assert.Equal((38.01m, 238.01m), (cent.Totals.Tax, cent.Totals.Payable));
        Assert.DoesNotContain(await app.ChecksAsync(admin, cent.Id), c => c.Value >= InvoiceCheckSeverity.Deviation);

        // five cents: his amount all the same, never changed silently, but somebody has to say why it is right
        var wrong = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-2", TaxOff = 0.05m });
        Assert.Equal(238.05m, wrong.Totals.Payable);
        Assert.Contains(await app.ChecksAsync(admin, wrong.Id), c => c.Value == InvoiceCheckSeverity.Deviation);
        Assert.Equal("reason_required", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(wrong.Id))));
        Assert.Equal(238.05m, (await app.InvoicesAsync(admin, i => i.ApproveAsync(wrong.Id, "telefonisch geklaert"))).Totals.Payable);

        // rounded to pay and paid in advance as the paper says; ours is never rounded for cash
        var prepaid = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-3", Lines = [new("Teil", 1m, 99.99m)], Rounding = 0.01m, Prepaid = 19m });
        Assert.Equal((118.99m, 0.01m, 19m, 100m), (prepaid.Totals.Gross, prepaid.Totals.Rounding, prepaid.Totals.Prepaid, prepaid.Totals.Payable));
    }

    [DatabaseFact]
    public async Task Tax_that_the_supplier_does_not_charge_is_owed_by_the_company_and_foreign_tax_is_a_cost()
    {
        var (_, admin) = await app.CompanyAsync();

        // section 13b: the paper has no tax, the company owes it
        var reverse = await app.ImportAsync(admin, new SupplierPaper { Number = "1", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Montage", 1m, 1000m, Percent: 0m, Category: "AE")], ExemptionReason = "Reverse charge" });
        var tax = Assert.Single(reverse.Totals.TaxLines);
        Assert.Equal((TaxCaseKeys.InputReverseCharge, 1000m, 0m, 190m, 1000m), (tax.TaxCase, tax.Net, tax.Tax, tax.SelfAssessedTax, reverse.Totals.Payable));

        // goods from another country of the EU
        var intra = await app.ImportAsync(admin, new SupplierPaper { Number = "2", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Ware", 2m, 50m, Percent: 0m, Category: "K")], ExemptionReason = "Intra-EU" });
        Assert.Equal((TaxCaseKeys.InputIntraEu, 19m, 100m), (intra.Totals.TaxLines[0].TaxCase, intra.Totals.TaxLines[0].SelfAssessedTax, intra.Totals.Payable));

        // French VAT is no input tax here
        var foreign = await app.ImportAsync(admin, new SupplierPaper { Number = "3", SellerVat = "FR40303265045", SellerCountry = "FR", Lines = [new("Hotel", 1m, 100m, Percent: 20m)] });
        Assert.Equal((0m, 120m, 120m), (foreign.Totals.Tax, foreign.Totals.Net, foreign.Totals.Payable));
        Assert.All(foreign.Totals.TaxLines, t => Assert.Equal(TaxCaseKeys.InputNone, t.TaxCase));
        Assert.Contains("foreign_tax", (await app.ChecksAsync(admin, foreign.Id)).Keys);

        // a small business of ours: no tax, and no reason named is a note
        var small = await app.ImportAsync(admin, new SupplierPaper { Number = "4", SellerVat = null, SellerTax = "143/123/45678", Seller = "Kleinunternehmer", Lines = [new("Text", 1m, 400m, Percent: 0m, Category: "E")] });
        Assert.Equal((TaxCaseKeys.InputNone, 400m), (small.Totals.TaxLines[0].TaxCase, small.Totals.Payable));
        Assert.Contains("exemption_reason_missing", (await app.ChecksAsync(admin, small.Id)).Keys);
    }

    [DatabaseFact]
    public async Task An_invoice_in_another_currency_keeps_it()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var draft = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order) with { Currency = "CHF" });
        Assert.Equal(("CHF", 327.25m), (draft.Currency, draft.Totals.Payable));

        // MatBiz knows no rate: quantities are compared, prices are not
        var match = await app.MatchAsync(admin, draft.Id);
        Assert.All(match.Lines, l => Assert.Equal((null, Domain.Purchasing.InvoiceMatchResult.Ok), (l.OrderPrice, l.Result)));
    }

    [DatabaseFact]
    public async Task What_the_law_asks_of_an_invoice_is_a_note_and_a_small_one_needs_less()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin, "Ohne Nummern GmbH", vatId: null, iban: null);
        var bare = new SupplierPaper { Number = null, Seller = "Ohne Nummern GmbH", SellerVat = null, Iban = null, Supply = null, Buyer = "Jemand anderes GmbH", Lines = [new("Arbeit", 1m, 500m)] };
        var draft = await app.ImportAsync(admin, bare);
        var checks = await app.ChecksAsync(admin, draft.Id);
        foreach (var code in new[] { "supplier_number_missing", "supplier_tax_id_missing", "supply_date_missing", "buyer_differs" })
        {
            Assert.Equal(InvoiceCheckSeverity.Warning, checks[code]);
        }

        // notes stop nothing
        Assert.Equal(PurchaseInvoiceStates.Approved, (await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id))).State);
        var stored = (await app.InvoicesAsync(admin, i => i.ChecksAsync(draft.Id)))!;
        Assert.Contains(stored.Checks, c => c.Code == "supplier_number_missing");
        Assert.False(stored.CanApprove);

        // up to 250 euros gross: no number, no tax number, no buyer (section 33 UStDV)
        var small = await app.ImportAsync(admin, bare with { Lines = [new("Arbeit", 1m, 210m)] });
        Assert.Equal(249.9m, small.Totals.Gross);
        Assert.DoesNotContain((await app.ChecksAsync(admin, small.Id)).Keys, c => c is "supplier_number_missing" or "supplier_tax_id_missing" or "supply_date_missing" or "buyer_differs");

        // the same one without a number again: same day, same amount
        var twin = await app.ImportAsync(admin, bare with { Terms = "sofort" });
        Assert.Equal(InvoiceCheckSeverity.Warning, (await app.ChecksAsync(admin, twin.Id))["duplicate_possible"]);
    }

    [DatabaseFact]
    public async Task An_invoice_written_by_hand_may_have_gross_prices()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var input = await app.PreparedAsync(admin, PurchasingDocuments.Invoice, supplier.Id);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(PurchasingDocuments.Invoice, input with
        {
            PriceMode = PriceMode.Gross,
            Fields = new Dictionary<string, JsonElement> { [PurchasingDocuments.ExternalNumber] = JsonSerializer.SerializeToElement("B-17") },
            Lines = [new DocumentLineInput { Name = "Druckerpapier", Quantity = 3m, UnitPrice = 4.99m, Fields = new Dictionary<string, JsonElement> { [PurchasingDocuments.CostCategory] = JsonSerializer.SerializeToElement("office") } }],
        }));
        Assert.Equal((14.97m, 2.39m, 12.58m), (draft.Totals.Gross, draft.Totals.Tax, draft.Totals.Net));
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        Assert.Equal((14.97m, "ER-2026-0001"), (approved.Totals.Payable, approved.Number));
        Assert.Null(await app.InvoicesAsync(admin, i => i.OriginalAsync(draft.Id)));
    }

    [DatabaseFact]
    public async Task Every_endpoint_asks_for_its_right_and_another_company_sees_nothing()
    {
        var (company, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var draft = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order));
        var body = JsonContent(new { revision = draft.Revision, lines = Array.Empty<object>() });
        (HttpMethod Method, string Url, string Right)[] calls =
        [
            (HttpMethod.Get, "invoices", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, "invoices/summary", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, $"invoices/{draft.Id}", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, $"invoices/{draft.Id}/original", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, $"invoices/{draft.Id}/report", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, $"invoices/{draft.Id}/checks", PurchasingRights.InvoicesRead),
            (HttpMethod.Get, $"invoices/{draft.Id}/match", PurchasingRights.InvoicesRead),
            (HttpMethod.Put, $"invoices/{draft.Id}/match", PurchasingRights.InvoicesWrite),
            (HttpMethod.Post, $"invoices/{draft.Id}/match/propose", PurchasingRights.InvoicesWrite),
            (HttpMethod.Post, "invoices/import", PurchasingRights.InvoicesWrite),
            (HttpMethod.Post, $"orders/{order.Id}/invoices", PurchasingRights.InvoicesWrite),
            (HttpMethod.Post, $"invoices/{draft.Id}/actions/approve", PurchasingRights.InvoicesApprove),
            (HttpMethod.Post, $"invoices/{draft.Id}/actions/reject", PurchasingRights.InvoicesApprove),
            (HttpMethod.Get, "credit-notes", PurchasingRights.InvoicesRead),
        ];
        string[] all = [PurchasingRights.Read, PurchasingRights.Receive, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite, PurchasingRights.InvoicesApprove, PurchasingRights.InvoicesPay];
        var (_, stranger) = await app.CompanyAsync("Fremd");
        foreach (var (method, url, right) in calls)
        {
            var without = app.ClientAs(TestActors.Person(company.Id, [.. all.Where(r => r != right)]));
            using var refused = await without.SendAsync(new HttpRequestMessage(method, new Uri(Api + url, UriKind.Relative)) { Content = method == HttpMethod.Get ? null : body() });
            Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"{method} {url} without {right}: {refused.StatusCode}");

            if (url.Contains(draft.Id.ToString(), StringComparison.Ordinal) || url.Contains(order.Id.ToString(), StringComparison.Ordinal))
            {
                using var other = await app.ClientAs(stranger).SendAsync(new HttpRequestMessage(method, new Uri(Api + url, UriKind.Relative)) { Content = method == HttpMethod.Get ? null : body() });
                Assert.True(other.StatusCode == HttpStatusCode.NotFound, $"{method} {url} from another company: {other.StatusCode}");
            }
        }

        Assert.Empty((await app.ClientAs(stranger).GetJsonAsync<Contracts.Lists.PageResult<PurchaseInvoiceListItem>>(Api + "invoices")).Items);

        static Func<HttpContent> JsonContent(object value) => () => new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
    }
}
