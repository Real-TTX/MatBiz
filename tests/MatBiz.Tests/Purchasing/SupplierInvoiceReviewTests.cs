using System.Net;
using System.Text;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Documents;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What the review of the supplier invoices (W-04) found: the paper keeps what it says, the supplier is recognised with care, goods are billed once.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class SupplierInvoiceReviewTests(PurchasingFactory app)
{
    private const string Invoices = "/purchasing/Invoices";
    private const string Credits = SupplierInvoiceTypes.CreditNotePages;

    [DatabaseFact]
    public Task Choosing_an_item_with_the_script_keeps_what_the_paper_says() => ChooseAsync(script: true);

    [DatabaseFact]
    public Task Choosing_an_item_without_the_script_keeps_what_the_paper_says() => ChooseAsync(script: false);

    private async Task ChooseAsync(bool script)
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var item = await app.ItemAsync(admin, "Sechskantschraube");
        await app.ConditionAsync(admin, supplier, item, 10m, least: 10m, sku: "UNSER-8");
        var draft = await app.ImportAsync(admin, new SupplierPaper { Lines = [new("Schraube M8", 5m, 10.5m, "S-8")] });
        Assert.Null(draft.Lines[0].ItemId);
        using var client = app.ClientAs(admin);
        var page = Invoices + "/Line?id=" + draft.Id + "&line=" + draft.Lines[0].Id;
        var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)), "line-form");
        var before = new Dictionary<string, string>(fields);
        fields["Line.ItemId"] = item.Id.ToString("D");
        if (script)
        {
            // the script writes what the answer says into the form
            var (status, answer) = await client.PostForJsonAsync(page, fields, page + "&handler=Item");
            Assert.Equal(HttpStatusCode.OK, status);
            var line = answer.GetProperty("line");
            foreach (var (name, key) in new[] { ("name", "Line.Name"), ("quantity", "Line.Quantity"), ("unit", "Line.Unit"), ("unitPrice", "Line.UnitPrice") })
            {
                Assert.Equal((name, before[key]), (name, line.GetProperty(name).GetString() ?? string.Empty));
            }

            Assert.Equal("S-8", line.GetProperty("fields").GetProperty(PurchasingDocuments.SupplierSku).GetString());
            (fields["Line.ItemOf"], fields["Line.ItemNumber"]) = (line.GetProperty("itemOf").GetString() ?? string.Empty, line.GetProperty("itemNumber").GetString() ?? string.Empty);
        }

        using (var saved = await client.PostFormAsync(page, fields, page + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var stored = await StoredAsync(admin, draft.Id);
        var kept = stored.Lines[0];
        Assert.Equal((item.Id, "Schraube M8", 5m, 10.5m, draft.Lines[0].Unit), (kept.ItemId, kept.Name, kept.Quantity, kept.UnitPrice, kept.Unit));
        Assert.Equal("S-8", kept.Fields[PurchasingDocuments.SupplierSku].GetString());
        Assert.Equal((52.5m, draft.Totals.Payable), (stored.Totals.Net, stored.Totals.Payable));
        Assert.DoesNotContain(await app.ChecksAsync(admin, draft.Id), c => c.Value >= InvoiceCheckSeverity.Deviation);
    }

    [DatabaseFact]
    public async Task Another_supplier_leaves_the_terms_of_the_paper()
    {
        var (_, admin) = await app.CompanyAsync();
        var right = await app.VendorAsync(admin, "Richtig GmbH", vatId: null, iban: null);
        await app.VendorAsync(admin);
        var paper = new SupplierPaper { Due = new DateOnly(2026, 7, 3), Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" };
        var known = await app.ImportAsync(admin, paper);
        var unknown = await app.ImportAsync(admin, paper with { Number = "RE-2", Seller = "Fremd GmbH", SellerVat = "DE811569869", Iban = null });
        Assert.NotNull(known.ContactId);
        Assert.Null(unknown.ContactId);
        using var client = app.ClientAs(admin);
        foreach (var draft in new[] { known, unknown })
        {
            // the picker cleared first, then the right one, each as the script posts it
            var page = Invoices + "/Edit?id=" + draft.Id;
            var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)));
            foreach (var contact in new[] { string.Empty, right.Id.ToString("D") })
            {
                fields["Input.ContactId"] = contact;
                using var drawn = await client.PostFormAsync(page, fields, Invoices + "/Edit?handler=Contact&again=true");
                Assert.Equal(HttpStatusCode.OK, drawn.StatusCode);
                fields = EditorForms.FormOf(await drawn.Content.ReadAsStringAsync());
            }

            using (var saved = await client.PostFormAsync(page, fields, Invoices + "/Edit?handler=Save"))
            {
                Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            }

            var stored = await StoredAsync(admin, draft.Id);
            Assert.Equal(right.Id, stored.ContactId);
            Assert.Equal((new DateOnly(2026, 7, 3), 2m, 10), (stored.DueDate!.Value, stored.CashDiscountPercent, stored.CashDiscountDays));
        }
    }

    [DatabaseFact]
    public async Task Days_proposed_from_a_supplier_go_with_it()
    {
        var (_, admin) = await app.CompanyAsync();
        var (wrong, right, none) = (await AgreedAsync(admin, "Falsch GmbH", 60), await AgreedAsync(admin, "Richtig GmbH", 10), await app.VendorAsync(admin, "Ohne GmbH", vatId: null, iban: null));
        var date = new DateOnly(2026, 6, 10);

        // by hand, never saved in between: directly, over a cleared picker, and to one with whom nothing is agreed
        using var client = app.ClientAs(admin);
        foreach (var (choices, days) in new[] { (new Guid?[] { wrong, right }, 10), (new Guid?[] { wrong, null, right }, 10), (new Guid?[] { wrong, none.Id }, 0), (new Guid?[] { wrong, null }, 0) })
        {
            var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(Invoices + "/Edit", UriKind.Relative)));
            fields["Input.DocumentDate"] = "2026-06-10";
            foreach (var contact in choices)
            {
                fields = await ChosenAsync(client, fields, contact);
            }

            Assert.Equal((days.ToString(System.Globalization.CultureInfo.InvariantCulture), string.Empty), (fields["Input.PaymentTermDays"], fields.GetValueOrDefault("Input.DueDate") ?? string.Empty));
        }

        // read from a paper that names no due date, and corrected after it was stored; its cash discount stays
        await app.VendorAsync(admin, "Papier GmbH");
        var profile = (await app.InvoicesAsync(admin, i => i.ImportAsync(Upload(new SupplierPaper { Number = "A", Seller = "Papier GmbH", Due = null })))).Document;
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(profile.ContactId!.Value, new SupplierProfileInput { PaymentTermDays = 60 }));
        var draft = await app.ImportAsync(admin, new SupplierPaper { Number = "B", Seller = "Papier GmbH", Due = null, Terms = "#SKONTO#TAGE=5#PROZENT=2.00#" });
        Assert.Equal((date.AddDays(60), 2m), (draft.DueDate, draft.CashDiscountPercent));
        var stored = await CorrectedAsync(client, admin, draft.Id, right);
        Assert.Equal((date.AddDays(10), 2m, 5), (stored.DueDate, stored.CashDiscountPercent, stored.CashDiscountDays));
        await client.AssertPageAsync(Invoices + "/Details?id=" + draft.Id);
        Assert.DoesNotContain("Herkunft des Zahlungsziels", await client.GetStringAsync(new Uri(Invoices + "/Details?id=" + draft.Id, UriKind.Relative)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Terms_somebody_stated_stay_whatever_is_agreed_with_a_supplier()
    {
        var (_, admin) = await app.CompanyAsync();
        var (sixty, thirty) = (await AgreedAsync(admin, "Sechzig GmbH", 60), await AgreedAsync(admin, "Dreissig GmbH", 30));
        var known = await app.VendorAsync(admin);
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(known.Id, new SupplierProfileInput { PaymentTermDays = 60 }));
        var date = new DateOnly(2026, 6, 10);
        using var client = app.ClientAs(admin);

        // payable at once, from somebody nobody knows; due on the very day the wrong supplier's days would give; a day of its own
        foreach (var (number, paper) in new[]
        {
            ("1", new SupplierPaper { Seller = "Fremd GmbH", SellerVat = "DE811569869", Iban = null, Due = date }),
            ("2", new SupplierPaper { Due = date.AddDays(60) }),
            ("3", new SupplierPaper { Due = date }),
        })
        {
            var draft = await app.ImportAsync(admin, paper with { Number = number });
            Assert.Equal((number, paper.Due), (number, (await CorrectedAsync(client, admin, draft.Id, thirty)).DueDate));
        }

        // typed over the proposal, stored and corrected afterwards: the date of the days themselves, none at all, another number of days
        foreach (var (field, value, due) in new[] { ("Input.DueDate", "2026-08-09", date.AddDays(60)), ("Input.DueDate", "2026-06-10", date), ("Input.PaymentTermDays", "0", date), ("Input.PaymentTermDays", "14", date.AddDays(14)) })
        {
            var fields = await ChosenAsync(client, Dated(EditorForms.FormOf(await client.GetStringAsync(new Uri(Invoices + "/Edit", UriKind.Relative)))), sixty);
            fields[field] = value;
            if (field == "Input.PaymentTermDays")
            {
                fields["Input.PaymentTerm"] = "custom";
            }

            using var saved = await client.PostFormAsync(Invoices + "/Edit", fields, Invoices + "/Edit?handler=Save");
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal((field, value, due), (field, value, (await CorrectedAsync(client, admin, Guid.Parse(fields["Input.Id"]), thirty)).DueDate!.Value));
        }

        static Dictionary<string, string> Dated(Dictionary<string, string> fields) => new(fields) { ["Input.DocumentDate"] = "2026-06-10" };
    }

    [DatabaseFact]
    public Task A_second_item_on_a_new_line_brings_everything_of_its_own_with_the_script() => ReplaceAsync(script: true);

    [DatabaseFact]
    public Task A_second_item_on_a_new_line_brings_everything_of_its_own_without_the_script() => ReplaceAsync(script: false);

    private async Task ReplaceAsync(bool script)
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var book = await RatedAsync(admin, "Fachbuch", "reduced", "Gebunden, zweite Auflage");
        var cable = await RatedAsync(admin, "Kabel", "standard", null);
        await app.ConditionAsync(admin, supplier, book, 100m, sku: "B-1");
        await app.ConditionAsync(admin, supplier, cable, 5m, sku: "K-1");
        var draft = await app.DocsAsync(admin, async d => await d.CreateAsync(PurchasingDocuments.Invoice, await app.PreparedAsync(admin, PurchasingDocuments.Invoice, supplier.Id)));
        using var client = app.ClientAs(admin);
        var page = Invoices + "/Line?id=" + draft.Id + "&new=item";

        // one item: its own rate, for nobody stated the one the empty line begins with
        await SaveAsync(await TakenAsync(await NewAsync(), book));

        // another one first, by mistake, also over a cleared picker; a rate, a name and a unit typed in between stay
        await SaveAsync(await TakenAsync(await TakenAsync(await NewAsync(), cable), book));
        await SaveAsync(await TakenAsync(await TakenAsync(await NewAsync(), book), cable));
        await SaveAsync(await TakenAsync(Cleared(await TakenAsync(await NewAsync(), cable)), book));
        var typed = await TakenAsync(await NewAsync(), cable);
        (typed["Line.Name"], typed["Line.Unit"]) = ("Buch wie besprochen", "Satz");
        await SaveAsync(await TakenAsync(typed, book));

        var lines = (await StoredAsync(admin, draft.Id)).Lines;
        const string Text = "Gebunden, zweite Auflage";
        Assert.Equal(
            [
                (book.Id, "Fachbuch", Text, "reduced", 100m, "B-1"), (book.Id, "Fachbuch", Text, "reduced", 100m, "B-1"), (cable.Id, "Kabel", null, "standard", 5m, "K-1"),
                (book.Id, "Fachbuch", Text, "reduced", 100m, "B-1"), (book.Id, "Buch wie besprochen", Text, "reduced", 100m, "B-1"),
            ],
            lines.Select(l => (l.ItemId!.Value, l.Name, l.Description, l.RateClass, l.UnitPrice, l.Fields[PurchasingDocuments.SupplierSku].GetString())));
        Assert.Equal("Satz", lines[4].Unit);

        // a stored line of a paper keeps its rate, also when it is the one an empty line begins with
        var read = await app.ImportAsync(admin, new SupplierPaper { Lines = [new("Fachbuch", 1m, 100m, "X-9")] });
        var at = Invoices + "/Line?id=" + read.Id + "&line=" + read.Lines[0].Id;
        var form = EditorForms.FormOf(await client.GetStringAsync(new Uri(at, UriKind.Relative)), "line-form");
        form["Line.ItemId"] = book.Id.ToString("D");
        using (var saved = await client.PostFormAsync(at, form, at + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var kept = (await StoredAsync(admin, read.Id)).Lines[0];
        Assert.Equal((book.Id, "standard", "X-9"), (kept.ItemId!.Value, kept.RateClass, kept.Fields[PurchasingDocuments.SupplierSku].GetString()));

        async Task<Dictionary<string, string>> NewAsync() => EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)), "line-form");

        // as the script empties the form when the picker is cleared
        static Dictionary<string, string> Cleared(Dictionary<string, string> form) =>
            new(form) { ["Line.ItemId"] = string.Empty, ["Line.ItemOf"] = "-", ["Line.ItemNumber"] = string.Empty, ["Line.AutoPrice"] = string.Empty, ["Line.PriceSource"] = string.Empty, ["Line.UnitPrice"] = "0" };

        async Task<Dictionary<string, string>> TakenAsync(Dictionary<string, string> form, Contracts.Items.ItemDto item)
        {
            form = new(form) { ["Line.ItemId"] = item.Id.ToString("D") };
            if (!script)
            {
                using var drawn = await client.PostFormAsync(page, form, page + "&handler=Item");
                Assert.Equal(HttpStatusCode.OK, drawn.StatusCode);
                return EditorForms.FormOf(await drawn.Content.ReadAsStringAsync(), "line-form");
            }

            var (status, answer) = await client.PostForJsonAsync(page, form, page + "&handler=Item");
            Assert.Equal(HttpStatusCode.OK, status);
            var line = answer.GetProperty("line");
            foreach (var name in new[] { "ItemOf", "FilledBy", "ItemNumber", "AutoPrice", "PriceSource", "Name", "Description", "Quantity", "Unit", "UnitPrice", "RateClass" })
            {
                form["Line." + name] = line.TryGetProperty(char.ToLowerInvariant(name[0]) + name[1..], out var value) ? value.GetString() ?? string.Empty : string.Empty;
            }

            form["Line.Fields[" + PurchasingDocuments.SupplierSku + "]"] = line.GetProperty("fields").GetProperty(PurchasingDocuments.SupplierSku).GetString() ?? string.Empty;
            return form;
        }

        async Task SaveAsync(Dictionary<string, string> form)
        {
            using var saved = await client.PostFormAsync(page, form, page + "&handler=Save");
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task One_company_can_write_its_vat_id_in_two_ways()
    {
        const string Bank = "DE02120300000000202051";
        var (_, admin) = await app.CompanyAsync();
        var swiss = await app.VendorAsync(admin, "Alpen AG", "CHE-123.456.789 MWST", Bank);
        var greek = await app.VendorAsync(admin, "Attika AE", "GR123456789", null);

        // found by the number itself, however it is written; also when a PDF guess names only the bare UID
        foreach (var (number, seller, vat, id) in new[]
        {
            ("1", "Alpen AG", "CHE-123.456.789", swiss.Id), ("2", "Anders geschrieben", "CHE123456789TVA", swiss.Id), ("3", "Attika", "EL123456789", greek.Id),
        })
        {
            var import = await app.ImportAsync(admin, new SupplierPaper { Number = number, Seller = seller, SellerVat = vat, Iban = null }.Xml());
            Assert.Equal((number, id, ContactMatch.ByVatId), (number, import.Document.ContactId!.Value, import.SupplierBy));
        }

        // another UID stays another company, also with the same account
        var other = await app.ImportAsync(admin, new SupplierPaper { Number = "4", Seller = "Alpen AG", SellerVat = "CHE-987.654.321", Iban = Bank }.Xml());
        Assert.Null(other.Document.ContactId);
    }

    [DatabaseFact]
    public async Task The_company_is_the_buyer_however_its_own_uid_is_written()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.AsAsync(admin, async sp =>
        {
            var current = await sp.GetRequiredService<Contracts.Companies.ICompanyReader>().CurrentAsync();
            return await sp.GetRequiredService<Kernel.Companies.CompanyService>().SaveAsync(current.Id, current.ToInput() with { VatId = "CHE-111.222.333 MWST" }, current.Revision);
        });

        // more than a small invoice, which need not name the buyer
        foreach (var (number, vat, differs) in new[] { ("1", "CHE-111.222.333", false), ("2", "CHE-111.222.333 TVA", false), ("3", "CHE-111.222.334", true) })
        {
            var draft = await app.ImportAsync(admin, new SupplierPaper { Number = number, Buyer = "Anders geschrieben", BuyerVat = vat, Lines = [new("Lautsprecher", 2m, 500m)] });
            Assert.Equal((number, differs), (number, (await app.ChecksAsync(admin, draft.Id)).ContainsKey(InvoiceCheckCodes.BuyerDiffers)));
        }

        // on a PDF without data the first number that is not ours is the one of the supplier
        var pdf = StrangerPdf.Invoice(null, "Alpen AG", "Ihre UID CHE-111.222.333", "Unsere UID CHE-123.456.789 MWST", "Rechnungsnummer: 2026/118", "Gesamtbetrag 119,00");
        Assert.Equal("CHE-123.456.789", (await app.ImportAsync(admin, pdf, "rechnung.pdf")).Read!.Seller!.VatId);
    }

    /// <summary>The form after the page took <paramref name="contact"/> (null: the picker was cleared), as the script posts it.</summary>
    private static async Task<Dictionary<string, string>> ChosenAsync(HttpClient client, Dictionary<string, string> fields, Guid? contact)
    {
        fields["Input.ContactId"] = contact?.ToString("D") ?? string.Empty;
        using var drawn = await client.PostFormAsync(Invoices + "/Edit", fields, Invoices + "/Edit?handler=Contact&again=true");
        Assert.Equal(HttpStatusCode.OK, drawn.StatusCode);
        return EditorForms.FormOf(await drawn.Content.ReadAsStringAsync());
    }

    /// <summary>The stored draft with another supplier, chosen and saved on its page.</summary>
    private async Task<DocumentDto> CorrectedAsync(HttpClient client, BizActor admin, Guid id, Guid supplier)
    {
        var page = Invoices + "/Edit?id=" + id;
        var fields = await ChosenAsync(client, EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative))), supplier);
        using var saved = await client.PostFormAsync(page, fields, Invoices + "/Edit?handler=Save");
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = await StoredAsync(admin, id);
        Assert.Equal(supplier, stored.ContactId);
        return stored;
    }

    private async Task<Guid> AgreedAsync(BizActor admin, string name, int days)
    {
        var supplier = await app.VendorAsync(admin, name, vatId: null, iban: null);
        await app.ConditionsAsync(admin, c => c.SaveProfileAsync(supplier.Id, new SupplierProfileInput { PaymentTermDays = days }));
        return supplier.Id;
    }

    private Task<Contracts.Items.ItemDto> RatedAsync(BizActor admin, string name, string rate, string? description) =>
        app.AsAsync(admin, sp => sp.GetRequiredService<MatBiz.Items.Business.ItemService>().CreateAsync(new Contracts.Items.ItemInput { Name = name, SalesPrice = 999m, RateClass = rate, ShortDescription = description }));

    private static Contracts.Files.FileUpload Upload(SupplierPaper paper)
    {
        var bytes = paper.Xml();
        return new("rechnung.xml", bytes.Length, new MemoryStream(bytes));
    }

    [DatabaseFact]
    public async Task A_cost_on_a_credit_note_keeps_its_sign_when_the_line_is_saved()
    {
        // 100 come back less 20 for the handling
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var draft = await app.ImportAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Lines = [new("Ware", 1m, 100m), new("Bearbeitung", 1m, -20m)] });
        Assert.Equal((1m, 20m, -80m), (draft.Lines[1].Quantity, draft.Lines[1].UnitPrice, draft.Totals.Net));
        using var client = app.ClientAs(admin);
        foreach (var line in draft.Lines)
        {
            var page = Credits + "/Line?id=" + draft.Id + "&line=" + line.Id;
            var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)), "line-form");
            fields["Line.Description"] = "nur ein Wort dazu";
            using var saved = await client.PostFormAsync(page, fields, page + "&handler=Save");
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var stored = await StoredAsync(admin, draft.Id);
        Assert.Equal([(-1m, 100m, -100m), (1m, 20m, 20m)], stored.Lines.Select(l => (l.Quantity, l.UnitPrice, l.Amount)));
        Assert.DoesNotContain(await app.ChecksAsync(admin, draft.Id), c => c.Value >= InvoiceCheckSeverity.Deviation);
    }

    [DatabaseFact]
    public async Task A_discount_as_an_amount_lowers_a_credit_note()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        var input = await app.PreparedAsync(admin, PurchasingDocuments.CreditNote, supplier.Id);
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(PurchasingDocuments.CreditNote, input with
        {
            Lines = [new DocumentLineInput { Name = "Ware", Quantity = -1m, UnitPrice = 100m, RateClass = "standard" }],
        }));
        Assert.Equal(-100m, draft.Totals.Net);
        using var client = app.ClientAs(admin);
        var page = Credits + "/Edit?id=" + draft.Id;

        // typed once, and saved again without a change
        foreach (var typed in new[] { "10", null })
        {
            var fields = EditorForms.FormOf(await client.GetStringAsync(new Uri(page, UriKind.Relative)));
            if (typed is not null)
            {
                (fields["Input.DiscountKind"], fields["Input.Discount"]) = ("amount", typed);
            }

            using var saved = await client.PostFormAsync(page, fields, Credits + "/Edit?handler=Save");
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            Assert.Equal(-90m, (await StoredAsync(admin, draft.Id)).Totals.Net);
        }
    }

    [DatabaseFact]
    public async Task The_cash_discount_is_one_of_what_is_still_to_pay()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var draft = await app.ImportAsync(admin, new SupplierPaper { Lines = [new("Geraet", 1m, 1000m)], Prepaid = 500m, Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" });
        Assert.Equal((690m, 13.8m, 676.2m), (draft.Totals.Payable, draft.Totals.CashDiscount!.Amount, draft.Totals.CashDiscount.Payable));
        var approved = await app.InvoicesAsync(admin, i => i.ApproveAsync(draft.Id));
        Assert.Equal(13.8m, (await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().GetAsync(approved.Id)))!.Balance.CashDiscount);
    }

    [DatabaseFact]
    public async Task A_cash_discount_of_a_part_is_said_and_not_taken()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var part = await app.ImportAsync(admin, new SupplierPaper { Lines = [new("Geraet", 1m, 1000m)], Terms = "#SKONTO#TAGE=14#PROZENT=2.25#BASISBETRAG=357.93#" });
        Assert.Equal((0m, 0), (part.CashDiscountPercent, part.CashDiscountDays));
        Assert.Equal(InvoiceCheckSeverity.Warning, (await app.ChecksAsync(admin, part.Id))["discount_of_part"]);

        // of everything it is one like any other
        var whole = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-2", Lines = [new("Geraet", 1m, 1000m)], Terms = "#SKONTO#TAGE=14#PROZENT=2.25#BASISBETRAG=1190.00#" });
        Assert.Equal((2.25m, 14), (whole.CashDiscountPercent, whole.CashDiscountDays));
        Assert.DoesNotContain("discount_of_part", await app.ChecksAsync(admin, whole.Id));
    }

    [DatabaseFact]
    public async Task An_account_or_a_name_never_decides_against_another_vat_id()
    {
        const string Bank = "DE02120300000000202051";
        var (_, admin) = await app.CompanyAsync();
        var known = await app.VendorAsync(admin, "Alt GmbH", iban: Bank);

        // the bank of a factor: another company with its own VAT id is another supplier, and so is one of the same name
        foreach (var paper in new[]
        {
            new SupplierPaper { Number = "1", Seller = "Neu GmbH", SellerVat = "DE811569869", Iban = Bank },
            new SupplierPaper { Number = "2", Seller = "Alt GmbH", SellerVat = "DE811569869", Iban = null },
        })
        {
            var import = await app.ImportAsync(admin, paper.Xml());
            Assert.Equal((null, null, paper.Seller), (import.Document.ContactId, import.SupplierBy, import.Document.Contact!.Name));
        }

        // no VAT id on the paper: proposed by its account, but a person sees that the name is another one
        var byAccount = await app.ImportAsync(admin, new SupplierPaper { Number = "3", Seller = "Neu GmbH", SellerVat = null, SellerTax = "143/123/45678", Iban = Bank }.Xml());
        Assert.Equal((known.Id, ContactMatch.ByIban), (byAccount.Document.ContactId, byAccount.SupplierBy));
        Assert.Equal(InvoiceCheckSeverity.Warning, (await app.ChecksAsync(admin, byAccount.Document.Id))["supplier_differs"]);
        Assert.Contains("Neu GmbH", (await app.InvoicesAsync(admin, i => i.ChecksAsync(byAccount.Document.Id)))!.Checks.Single(c => c.Code == "supplier_differs").Text, StringComparison.Ordinal);

        // the same name says nothing
        var same = await app.ImportAsync(admin, new SupplierPaper { Number = "4", Seller = "ALT GmbH", SellerVat = null, SellerTax = "143/123/45678", Iban = Bank }.Xml());
        Assert.Equal(known.Id, same.Document.ContactId);
        Assert.DoesNotContain("supplier_differs", await app.ChecksAsync(admin, same.Document.Id));
    }

    [DatabaseFact]
    public async Task Numbers_nobody_can_reckon_with_leave_a_draft_to_write()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var xml = Encoding.UTF8.GetString(new SupplierPaper { Lines = [new("Irrsinn", 1m, 800m)] }.Xml());
        var broken = xml.Replace("</ram:ChargeAmount>", "</ram:ChargeAmount><ram:BasisQuantity>0.0000000000000000000000000001</ram:BasisQuantity>", StringComparison.Ordinal);
        Assert.NotEqual(xml, broken);
        var import = await app.ImportAsync(admin, Encoding.UTF8.GetBytes(broken));
        Assert.Equal((DocumentPhase.Draft, 0), (import.Document.Phase, import.Document.Lines.Count));
        Assert.NotNull(await app.InvoicesAsync(admin, i => i.OriginalAsync(import.Document.Id)));
    }

    [DatabaseFact]
    public async Task A_pdf_that_ends_its_reader_is_a_draft_without_values()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);

        // the first one overflows the stack: whoever reads it is gone. Afterwards an ordinary one is read as ever
        var harmful = await app.ImportAsync(admin, StrangerPdf.Harmful[0].Make(), "fremd.pdf");
        Assert.Null(harmful.Read);
        Assert.Equal((DocumentPhase.Draft, 0, InvoiceSources.File), (harmful.Document.Phase, harmful.Document.Lines.Count, harmful.Document.Field(PurchasingDocuments.SourceFormat)));
        Assert.Equal(InvoiceCheckSeverity.Info, (await app.ChecksAsync(admin, harmful.Document.Id))["not_read"]);
        var fine = await app.ImportAsync(admin, StrangerPdf.Invoice(new SupplierPaper().Xml(), "Rechnung RE-4711"), "gut.pdf");
        Assert.Equal(238m, fine.Document.Totals.Payable);
    }

    [DatabaseFact]
    public async Task Goods_that_are_billed_already_need_a_reason_also_without_an_order_number()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order));

        // the same goods once more, and the paper names no order; something that was never ordered is still nobody's business
        var again = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "RE-2") with { Order = null });
        Assert.All((await app.MatchAsync(admin, again.Id)).Lines, l => Assert.Equal(InvoiceMatchResult.QuantityDeviation, l.Result));
        Assert.Equal("reason_required", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(again.Id))));
        Assert.Equal(PurchaseInvoiceStates.Approved, (await app.InvoicesAsync(admin, i => i.ApproveAsync(again.Id, "Nachlieferung"))).State);
        var rent = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-3", Lines = [new("Miete", 1m, 500m)] });
        Assert.False((await app.InvoicesAsync(admin, i => i.ChecksAsync(rent.Id)))!.NeedsReason);
    }

    [DatabaseFact]
    public async Task Saving_a_draft_does_not_take_its_deviation_away()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, _, order, _) = await app.BoughtAsync(admin);
        var first = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "RE-1") with { Order = null });
        var second = await app.ImportAsync(admin, SupplierInvoiceKit.PaperOf(order, "RE-2") with { Order = null });
        await app.InvoicesAsync(admin, i => i.ApproveAsync(first.Id));
        Assert.True((await app.MatchAsync(admin, second.Id)).HasDeviation);

        // another due date has nothing to do with it
        var stored = await StoredAsync(admin, second.Id);
        await app.DocsAsync(admin, d => d.UpdateAsync(second.Id, DocumentInputs.From(stored) with { DueDate = new DateOnly(2026, 8, 1) }, stored.Revision));
        Assert.True((await app.MatchAsync(admin, second.Id)).HasDeviation);
        Assert.Equal("reason_required", await DeliveryKit.CodeAsync(() => app.InvoicesAsync(admin, i => i.ApproveAsync(second.Id))));
    }

    [DatabaseFact]
    public async Task Only_an_invoice_is_overdue()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var late = await app.ApprovedAsync(admin, new SupplierPaper { Number = "SPAET", Due = new DateOnly(2026, 6, 14) });
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "GS-1", TypeCode = "381", Due = null, Date = new DateOnly(2026, 6, 1), Lines = [new("Rabatt", 1m, 10m)] });
        async Task<List<Guid>> IdsAsync(params (string Key, string Value)[] filters)
        {
            var request = new ListRequest { Filters = filters.ToDictionary(f => f.Key, f => f.Value) };
            var page = await app.InvoicesAsync(admin, i => i.ListAsync(request));
            Assert.Equal(page.Items.Count, page.Matching);
            return [.. page.Items.Select(i => i.Id)];
        }

        Assert.Equal([late.Id], await IdsAsync(("status", "overdue")));
        Assert.Empty(await IdsAsync(("status", "overdue"), ("kind", "creditNote")));
        Assert.Equal(1, (await app.InvoicesAsync(admin, i => i.SummaryAsync())).Overdue);
        Assert.Equal(2, (await IdsAsync(("status", "open"))).Count);
    }

    [DatabaseFact]
    public async Task A_line_has_the_number_it_has_on_the_page()
    {
        var (_, admin) = await app.CompanyAsync();
        var supplier = await app.VendorAsync(admin);
        ItemInOrder[] items = [new(await app.ItemAsync(admin, "Lautsprecher"), 100m), new(await app.ItemAsync(admin, "Kabel"), 5m)];
        foreach (var (item, price) in items)
        {
            await app.ConditionAsync(admin, supplier, item, price);
        }

        // a text above each item of the order goes along into the invoice
        var order = await app.DraftAsync(admin, supplier, (items[0].Item, 1m), (items[1].Item, 2m));
        var input = DocumentInputs.From(order);
        order = await app.DocsAsync(admin, d => d.UpdateAsync(order.Id, input with { Lines = [.. input.Lines.SelectMany(l => new[] { new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Raum" }, l })] }, order.Revision));
        order = await app.ActAsync(admin, order, PurchaseOrderActions.Place);
        await app.ReceiptsAsync(admin, r => r.ReceiveAsync(order.Id));
        var invoice = await app.InvoicesAsync(admin, i => i.CreateFromOrderAsync(order.Id));
        Assert.Contains(invoice.Lines, l => l.Kind == DocumentLineKind.Text);
        var match = await app.MatchAsync(admin, invoice.Id);
        Assert.Equal([1, 2], match.Lines.Select(l => l.Position));
        Assert.Equal([1, 2], match.Candidates.Select(c => c.Position).Order());
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync(Invoices + "/Match?id=" + invoice.Id + "&line=" + match.Lines[1].LineId, "Position 2 zuordnen");
    }

    [DatabaseFact]
    public async Task An_offset_proposes_what_settles_the_invoice_with_its_discount()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        var invoice = await app.ApprovedAsync(admin, new SupplierPaper { Terms = "#SKONTO#TAGE=10#PROZENT=2.00#" });
        await PayAsync(admin, invoice.Id, 233.24m, 4.76m);

        // half of it comes back less its discount: 119.00 - 2.38
        var part = await app.DocsAsync(admin, d => d.CreateCounterAsync(invoice.Id, new CounterInput([new CounterLineInput(invoice.Lines[0].Id, 1m)])));
        await app.InvoicesAsync(admin, i => i.ApproveAsync(part.Id));
        var next = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-2" });
        using var client = app.ClientAs(admin);
        var page = "/purchasing/Offset?id=" + part.Id;
        Assert.Contains("value=\"116,62\"", await client.AssertPageAsync(page), StringComparison.Ordinal);
        using (var sent = await client.PostFormAsync(page, new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["Invoice"] = next.Id.ToString(), ["Amount"] = "116,62" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        }

        var settled = (await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().GetAsync(part.Id)))!.Balance;
        Assert.Equal((0m, -2.38m), (settled.Open, settled.Discount));
        Assert.Equal(238m - 116.62m, (await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().GetAsync(next.Id)))!.Balance.Open);
    }

    private Task PayAsync(BizActor admin, Guid invoice, decimal amount, decimal discount) =>
        app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(invoice, new SupplierPaymentInput { Amount = amount, CashDiscount = discount }));

    private async Task<DocumentDto> StoredAsync(BizActor admin, Guid id) => (await app.DocsAsync(admin, d => d.GetAsync(id)))!;

    private sealed record ItemInOrder(Contracts.Items.ItemDto Item, decimal Price);
}
