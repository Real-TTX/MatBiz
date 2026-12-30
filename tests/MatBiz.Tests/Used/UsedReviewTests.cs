using System.Net;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Transfer;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using MatBiz.Tests.Documents.Editing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Used.UsedKit;

namespace MatBiz.Tests.Used;

/// <summary>What the review of the used goods found beside the margins themselves (E-01): the voucher and its paper, exports, the file, the pages.</summary>
[Collection(PaymentsCollection.Name)]
public sealed class UsedReviewTests(PaymentsFactory app)
{
    private const string Declaration = "Input.Fields[declaration]";

    [DatabaseFact]
    public async Task Several_of_a_kind_under_the_margin_scheme_have_one_price()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.SinglePieceAsync(admin, "Tonabnehmer", 50m, i => i with { IsUnique = false });
        await app.BuyAsync(admin, item, 20m);

        // another price would change what the pieces sold later cost; the same one is a purchase like the first
        var other = await app.VoucherDraftAsync(admin, item, 25m);
        Assert.True(Assert.Single(other.Problems, p => p.Code == UsedError.OtherPrice).Blocking);
        Assert.Equal([UsedError.OtherPrice], await ProblemsAsync(() => app.ActAsync(admin, other, VoucherActions.Issue)));
        Assert.Equal(20m, (await app.PieceAsync(admin, item)).PurchasePrice);
        await app.BuyAsync(admin, item, 20m);

        // 3 for 10.00 are 3.3333 each; one more for 3.33 has the same price, to the cent
        var needles = await app.SinglePieceAsync(admin, "Nadeln", 9m, i => i with { IsUnique = false });
        await BuyAsync(admin, needles, 3m, 10m / 3m);
        await BuyAsync(admin, needles, 1m, 3.33m);
        Assert.Equal(3.3333m, (await app.PieceAsync(admin, needles)).PurchasePrice);

        // without the margin scheme no margin rests on it
        var plain = await app.SinglePieceAsync(admin, "Nadel", 50m, i => i with { IsUnique = false, MarginScheme = false });
        await app.BuyAsync(admin, plain, 20m);
        await app.BuyAsync(admin, plain, 25m);
        Assert.Equal(25m, (await app.PieceAsync(admin, plain)).PurchasePrice);
    }

    [DatabaseFact]
    public async Task Several_of_a_kind_bought_at_different_prices_do_not_go_under_the_margin_scheme_afterwards()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        async Task<Guid> UnmarkedAsync(string name, bool unique = false) => await app.SinglePieceAsync(admin, name, 50m, i => i with { IsUnique = unique, MarginScheme = false });
        async Task<string?> MarkAsync(Guid item, bool margin = true, bool unique = false) => (await ProblemsAsync(() => app.PiecesAsync(admin, async p =>
            await p.SaveAsync(item, new UsedItemInput { Revision = (await p.GetAsync(item))!.Revision, IsUnique = unique, MarginScheme = margin })))).SingleOrDefault();

        // first bought, then described: 10 for 10.00 each and 10 for 20.00 each
        var needles = await UnmarkedAsync("Nadel");
        await BuyAsync(admin, needles, 10m, 10m);
        var second = await BuyAsync(admin, needles, 10m, 20m);
        Assert.Equal(UsedError.OtherPrice, await MarkAsync(needles));
        var number = (await app.PieceAsync(admin, needles)).ItemNumber;
        var check = await ImportAsync(admin, Encoding.UTF8.GetBytes("Artikelnummer;Einzelst\u00fcck;Differenzbesteuerung\n" + number + ";nein;ja\n"), dryRun: true);
        Assert.Equal((0, "marginScheme"), (check.Valid, Assert.Single(check.Errors).Field));
        Assert.False((await app.PieceAsync(admin, needles)).MarginScheme);

        // the other purchase is cancelled: one price is left
        Assert.Empty(await ProblemsAsync(() => app.ActAsync(admin, second, VoucherActions.Cancel, "Falsch")));
        Assert.Null(await MarkAsync(needles));
        Assert.Equal(10m, (await app.PieceAsync(admin, needles)).PurchasePrice);

        // taking the mark off and buying at another price is no way around it
        Assert.Null(await MarkAsync(needles, margin: false));
        await BuyAsync(admin, needles, 1m, 12m);
        Assert.Equal(UsedError.OtherPrice, await MarkAsync(needles));

        // 3 for 10.00 and one for 3.33 have the same price to the cent, whatever came last
        var belts = await UnmarkedAsync("Riemen");
        await BuyAsync(admin, belts, 3m, 10m / 3m);
        await BuyAsync(admin, belts, 1m, 3.33m);
        Assert.Null(await MarkAsync(belts));
        Assert.Equal(3.3333m, (await app.PieceAsync(admin, belts)).PurchasePrice);

        // a single piece that was sold and bought again: the first purchase is gone with it
        var piece = await app.BoughtAsync(admin);
        await app.SellAsync(admin, piece);
        await app.BuyAsync(admin, piece, 300m);
        Assert.Null(await MarkAsync(piece));
    }

    [DatabaseFact]
    public async Task A_voucher_with_an_impossible_price_says_so_at_its_line()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.SinglePieceAsync(admin, "Thorens", 449m);
        foreach (var price in new[] { -5m, UsedItemService.MaxPrice + 1m })
        {
            var draft = await app.VoucherDraftAsync(admin, item, price);
            var problem = Assert.Single(draft.Problems, p => p.Code == UsedError.VoucherPrice);
            Assert.Equal((true, (Guid?)draft.Lines[0].Id, "Lines.UnitPrice"), (problem.Blocking, problem.LineId, problem.Field));
            Assert.Contains(UsedError.VoucherPrice, await ProblemsAsync(() => app.ActAsync(admin, draft, VoucherActions.Issue)));
        }

        // a gift costs nothing: a notice, no more
        var gift = await app.VoucherDraftAsync(admin, item, 0m);
        Assert.False(Assert.Single(gift.Problems, p => p.Code == UsedError.VoucherWithoutPrice).Blocking);
        await app.ActAsync(admin, gift, VoucherActions.Issue);
        Assert.Equal(0m, (await app.PieceAsync(admin, item)).PurchasePrice);

        // the first step says it at the field, before there is a draft
        var other = await app.SinglePieceAsync(admin, "Dual", 189m);
        using var client = app.ClientAs(admin);
        using var refused = await client.PostFormAsync("/used/Vouchers/New?item=" + other, new Dictionary<string, string>
        {
            ["item"] = other.ToString("D"), ["Date"] = "2026-06-10", ["Seller"] = (await app.CustomerAsync(admin)).ToString("D"), ["Price"] = "-5",
        });
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        Assert.Contains("Trage einen Betrag von 0 bis 10 Millionen ein.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_customer_outside_the_union_buys_the_piece_as_an_export()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.BoughtAsync(admin);
        var swiss = await app.CustomerAsync(admin, c => c with { Name = "Plattenladen Limmat", City = "Zuerich", PostalCode = "8001", Country = "CH" });
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, swiss) with { PriceMode = Domain.PriceMode.Net };

        // 449.00 with 19 % are 377.31 without; the case of the document counts, named or not
        foreach (var named in new[] { input, input with { TaxCase = null } })
        {
            var line = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().ResolveLineAsync(InvoicingDocuments.Invoice, named, item, 1m));
            Assert.Equal((null, 377.31m), (line.TaxCase, decimal.Round(line.UnitPrice, 2)));
        }

        var draft = await app.AsAsync(admin, async sp => await sp.GetRequiredService<IDocuments>().CreateAsync(
            InvoicingDocuments.Invoice,
            input with { Lines = [await sp.GetRequiredService<IDocumentEditor>().ResolveLineAsync(InvoicingDocuments.Invoice, input, item, 1m)] }));
        Assert.Equal(TaxCaseKeys.Export, draft.TaxCase);
        Assert.DoesNotContain(draft.Problems, p => p.Code is UsedError.MarginExpected or UsedError.MarginExport);

        // under the margin scheme all the same: somebody should look at it
        var margin = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input with { Lines = [.. DocumentInputs.From(draft).Lines!.Select(l => l with { Id = null, TaxCase = TaxCaseKeys.Margin, UnitPrice = 449m })] }));
        Assert.False(Assert.Single(margin.Problems, p => p.Code == UsedError.MarginExport).Blocking);

        var invoice = await app.IssueAsync(admin, draft);
        Assert.Equal((377.31m, 0m, 377.31m), (invoice.Totals.Net, invoice.Totals.Tax, invoice.Totals.Gross));
        Assert.Empty(await app.EntriesAsync(admin));
        Assert.Equal(UsedItemStatus.Sold, (await app.PieceAsync(admin, item)).Status);
    }

    [DatabaseFact]
    public async Task Choosing_the_item_again_keeps_an_export_set_at_the_line()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.BoughtAsync(admin);
        var input = await app.InputAsync(admin, InvoicingDocuments.Invoice, await app.CustomerAsync(admin)) with { PriceMode = Domain.PriceMode.Net };
        var draft = await app.DocsAsync(admin, d => d.CreateAsync(InvoicingDocuments.Invoice, input));
        using var client = app.ClientAs(admin);
        var url = "/invoicing/Invoices/Line?id=" + draft.Id + "&new=item";
        var fields = EditorForms.FormOf(await client.AssertPageAsync(url), "line-form");
        fields["Line.ItemId"] = item.ToString("D");
        Assert.Equal((TaxCaseKeys.Margin, "449,00"), await TakenAsync());

        fields["Line.TaxCase"] = TaxCaseKeys.Export;
        Assert.Equal((TaxCaseKeys.Export, "377,31"), await TakenAsync());

        async Task<(string? Case, string? Price)> TakenAsync()
        {
            var (status, answer) = await client.PostForJsonAsync(url, fields, url + "&handler=Item");
            Assert.Equal(HttpStatusCode.OK, status);
            var line = answer.GetProperty("line");
            return (line.GetProperty("taxCase").GetString(), line.GetProperty("unitPrice").GetString());
        }
    }

    [DatabaseFact]
    public async Task An_exported_file_is_read_again_as_it_was_written()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);

        // 1.125 each: typed for one, from the voucher for the other
        var typed = await app.SinglePieceAsync(admin, "Nadel", 5m, i => i with { IsUnique = false, PurchasePrice = 1.125m });
        var bought = await app.SinglePieceAsync(admin, "Riemen", 5m, i => i with { IsUnique = false });
        await BuyAsync(admin, bought, 8m, 1.125m);

        // sold and no longer offered: it still stands in the list, so its row finds it
        var gone = await app.BoughtAsync(admin);
        await app.SellAsync(admin, gone);

        // what a spreadsheet would take for a formula
        var signs = await app.SinglePieceAsync(admin, "Haube", 5m, i => i with { ConditionNote = "- Haube verkratzt", SerialNumber = "-A123" });
        await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var known = (await items.GetAsync(gone))!;
            return await items.UpdateAsync(gone, new ItemInput { Number = known.Number, Name = known.Name, Kind = known.Kind, SalesPrice = 449m, PriceMode = Domain.PriceMode.Gross, Status = ItemStatus.Discontinued }, known.Revision);
        });

        var file = await app.AsAsync(admin, async sp =>
        {
            var written = await sp.GetRequiredService<ITransfers>().ExportAsync(UsedItemList.Id, null);
            await using var content = written.Content;
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy);
            return copy.ToArray();
        });
        Assert.Contains("1.1250", Encoding.UTF8.GetString(file), StringComparison.Ordinal);
        var run = await ImportAsync(admin, file, dryRun: false);
        Assert.True((run.Rows, run.Imported) == (4, 4), string.Join(" | ", run.Errors.Select(e => $"{e.Line} {e.Field} {e.Message}")));
        Assert.Equal((1.125m, 1.125m, 249m), ((await app.PieceAsync(admin, typed)).PurchasePrice, (await app.PieceAsync(admin, bought)).PurchasePrice, (await app.PieceAsync(admin, gone)).PurchasePrice));
        Assert.Equal(("- Haube verkratzt", "-A123"), await app.PieceAsync(admin, signs) is var read ? (read.ConditionNote, read.SerialNumber) : default);
    }

    [DatabaseFact]
    public async Task The_import_is_offered_only_to_whoever_may_import()
    {
        var company = await app.UsedCompanyAsync();
        await app.BoughtAsync(TestActors.Admin(company));
        foreach (var may in new[] { false, true })
        {
            string[] rights = ["items.read", UsedRights.Read, UsedRights.Write, .. may ? new[] { KernelRights.TransferImport } : []];
            using var client = app.ClientAs(TestActors.Person(company, rights));
            Assert.Equal(may, (await client.AssertPageAsync("/used")).Contains("data-used-import", StringComparison.Ordinal));
        }
    }

    [DatabaseFact]
    public async Task The_test_run_of_a_file_refuses_what_the_import_refuses()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        await app.SellAsync(admin, item);
        var file = Encoding.UTF8.GetBytes("Artikelnummer;Einzelst\u00fcck\n" + (await app.PieceAsync(admin, item)).ItemNumber + ";nein\n");
        var writer = TestActors.Person(company, UsedRights.Read, UsedRights.Write, "items.read", KernelRights.TransferImport);
        foreach (var actor in new[] { admin, writer })
        {
            var check = await ImportAsync(actor, file, dryRun: true);
            Assert.Equal((0, "isUnique"), (check.Valid, Assert.Single(check.Errors).Field));
        }
    }

    [DatabaseFact]
    public async Task The_paper_of_a_voucher_names_the_piece_and_one_amount()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m, i => i with { SerialNumber = "48217" });
        var voucher = await app.BuyAsync(admin, item, 249m);
        var paper = await app.PaperAsync(admin, voucher.Id);
        Assert.Contains("Zustand: Gebraucht", paper, StringComparison.Ordinal);
        Assert.Contains("48217", paper, StringComparison.Ordinal);
        Assert.Contains("249,00", paper, StringComparison.Ordinal);
        string[] foreign = ["netto", "brutto", "Vorsteuer", "Umsatzsteuer", "MwSt", "Zahlungsbedingung"];
        Assert.All(foreign, word => Assert.DoesNotContain(word, paper, StringComparison.OrdinalIgnoreCase));
    }

    [DatabaseFact]
    public async Task A_voucher_is_paid_at_once()
    {
        // the seller has 14 days as a customer; a purchase from a person is paid on the spot
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var item = await app.SinglePieceAsync(admin, "Thorens", 449m);
        var draft = await app.VoucherDraftAsync(admin, item, 249m);
        Assert.Equal((0, 0m, (DateOnly?)null), (draft.PaymentTermDays, draft.CashDiscountPercent, draft.DueDate));

        // whoever sends a term
        draft = await app.DocsAsync(admin, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { PaymentTermDays = 14, CashDiscountPercent = 2m, CashDiscountDays = 7 }, draft.Revision));
        Assert.Equal((0, 0m, 0), (draft.PaymentTermDays, draft.CashDiscountPercent, draft.CashDiscountDays));

        using var client = app.ClientAs(admin);
        var editor = await client.AssertPageAsync("/used/Vouchers/Edit?id=" + draft.Id);
        Assert.DoesNotContain("Input.PaymentTerm", editor, StringComparison.Ordinal);
        using (var saved = await client.PostFormAsync("/used/Vouchers/Edit?id=" + draft.Id, EditorForms.FormOf(editor), "/used/Vouchers/Edit?id=" + draft.Id + "&handler=Save"))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        Assert.Equal(0, (await app.GetAsync(admin, draft.Id)).PaymentTermDays);
        Assert.DoesNotContain("Zahlungsbedingung", await client.AssertPageAsync("/used/Vouchers/Details?id=" + draft.Id), StringComparison.Ordinal);
        Assert.Contains("Input.PaymentTerm", await client.AssertPageAsync("/invoicing/Invoices/Edit"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_declaration_speaks_the_language_of_the_seller()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var english = await app.CustomerAsync(admin, c => c with { Name = "Harbour Records", Language = "en" });
        var german = await app.CustomerAsync(admin);
        Assert.StartsWith("The goods listed", await DraftedAsync(english), StringComparison.Ordinal);
        Assert.StartsWith("Die aufgef\u00fchrte", await DraftedAsync(german), StringComparison.Ordinal);

        // the seller changes in the editor: the standard text goes along, a text of one's own stays
        await app.AsAsync(admin, async sp =>
        {
            var editor = sp.GetRequiredService<IDocumentEditor>();
            var input = await editor.PrepareAsync(UsedDocuments.Voucher, new PrepareInput(german), sp.GetRequiredService<VoucherDefaults>().Voucher);
            input = await editor.ApplyContactAsync(UsedDocuments.Voucher, input, english);
            Assert.StartsWith("The goods listed", input.Fields![UsedDocuments.Declaration].GetString(), StringComparison.Ordinal);
            var own = input with { Fields = new Dictionary<string, JsonElement>(input.Fields) { [UsedDocuments.Declaration] = JsonSerializer.SerializeToElement("Meins.") } };
            Assert.Equal("Meins.", (await editor.ApplyContactAsync(UsedDocuments.Voucher, own, german)).Fields![UsedDocuments.Declaration].GetString());
        });

        await TextAsync(admin, "Ich bin Eigent\u00fcmer.");
        Assert.Equal("Ich bin Eigent\u00fcmer.", await DraftedAsync(english));

        async Task<string?> DraftedAsync(Guid seller) =>
            (await app.AsAsync(admin, sp => sp.GetRequiredService<VoucherDrafts>().CreateAsync(seller, PaymentsFactory.Today, []))).Fields[UsedDocuments.Declaration].GetString();
    }

    [DatabaseFact]
    public async Task A_short_declaration_keeps_its_lines()
    {
        const string Text = "Ich bin Eigent\u00fcmer.\nDie Ware ist nicht gestohlen.";
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        await TextAsync(admin, Text);
        var draft = await app.VoucherDraftAsync(admin, await app.SinglePieceAsync(admin, "Thorens", 449m), 249m);
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/used/Vouchers/Edit?id=" + draft.Id);

        // a browser takes the line breaks out of a field of one line
        var at = page.IndexOf("name=\"" + Declaration + "\"", StringComparison.Ordinal);
        Assert.StartsWith("<textarea", page[page.LastIndexOf('<', at)..], StringComparison.Ordinal);
        Assert.Contains(Text, page.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_empty_period_still_offers_every_date()
    {
        using var client = app.ClientAs(TestActors.Admin(await app.UsedCompanyAsync()));
        var page = await client.AssertPageAsync("/used/Margins?period=month&from=2026-05-05");
        Assert.Contains("used-margins-empty", page, StringComparison.Ordinal);
        Assert.All(Enum.GetValues<InvoiceDateKind>(), by => Assert.Contains($"data-by=\"{by}\"", page, StringComparison.Ordinal));
        Assert.Contains("class=\"mat-seg__btn is-active\" href=\"/used/Margins?period=month&from=2026-05-01&by=TaxDay\"", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_date_has_its_texts_on_the_page()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        await app.SellAsync(admin, await app.BoughtAsync(admin));
        using var client = app.ClientAs(admin);
        foreach (var by in Enum.GetValues<InvoiceDateKind>())
        {
            var page = await client.AssertPageAsync("/used/Margins?period=month&from=2026-06-01&by=" + by);
            Assert.DoesNotContain("used.By.", page, StringComparison.Ordinal);
            Assert.Contains("data-entry-margin=\"200.00\"", page, StringComparison.Ordinal);
        }

        foreach (var language in new[] { "de", "en" })
        {
            var options = MarginList.Definition(language).Filters.Single(f => f.Name == MarginList.By).Options;
            Assert.Equal(Enum.GetValues<InvoiceDateKind>().Length, options.Count);
            Assert.DoesNotContain(options, o => o.Label.StartsWith("used.", StringComparison.Ordinal));
        }
    }

    [DatabaseFact]
    public async Task Nobody_is_asked_for_a_price_that_would_not_help()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var francs = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await app.BoughtAsync(admin)], d => d with { Currency = "CHF" });
        var unknown = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await app.SinglePieceAsync(admin, "Dual", 189m)]);
        await app.SwitchAsync(company, on: false);
        await app.IssueAsync(admin, francs);
        await app.SwitchAsync(company, on: true);
        using var client = app.ClientAs(admin);

        // in francs: named on the page, and nothing to do about it
        Assert.Equal((0, (DateOnly?)null), await GapsAsync());
        var page = await client.AssertPageAsync("/used/Margins?period=month&from=2026-06-01");
        Assert.Contains("data-gap=\"Currency\"", page, StringComparison.Ordinal);
        Assert.Contains("Marge fehlt", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Trage nach", page, StringComparison.Ordinal);

        await app.SwitchAsync(company, on: false);
        await app.IssueAsync(admin, unknown);
        await app.SwitchAsync(company, on: true);
        Assert.Equal((1, (DateOnly?)new DateOnly(2026, 6, 1)), await GapsAsync());
        Assert.Contains("Trage nach", await client.AssertPageAsync("/used/Margins?period=month&from=2026-06-01"), StringComparison.Ordinal);

        Task<(int, DateOnly?)> GapsAsync() => app.MarginAsync(admin, async m => (await m.GapsAsync(default), await m.FirstGapAsync(default)));
    }

    [DatabaseFact]
    public async Task The_proposed_price_is_in_the_currency_of_the_company()
    {
        var company = await app.CompanyAsync("Occasionen", "CH");
        await app.SwitchAsync(company, on: true);
        var admin = TestActors.Admin(company);
        var item = await app.AsAsync(admin, async sp => (await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Thorens", Kind = ItemKind.Goods, SalesPrice = 449m, PurchasePrice = 280m })).Id);
        using var client = app.ClientAs(admin);
        var page = await client.AssertPageAsync("/used/ItemEdit?id=" + item);
        Assert.Contains("Beim Artikel steht", page, StringComparison.Ordinal);
        Assert.DoesNotContain("280,00 \u20ac", page.Replace('\u00a0', ' '), StringComparison.Ordinal);
        Assert.Contains("CHF", page, StringComparison.Ordinal);
    }

    /// <summary>An issued voucher over several of a kind.</summary>
    private async Task<DocumentDto> BuyAsync(BizActor actor, Guid item, decimal quantity, decimal each)
    {
        var draft = await app.VoucherDraftAsync(actor, item, each);
        var lines = DocumentInputs.From(draft).Lines!.Select(l => l with { Quantity = quantity }).ToList();
        return await app.ActAsync(actor, await app.DocsAsync(actor, d => d.UpdateAsync(draft.Id, DocumentInputs.From(draft) with { Lines = lines }, draft.Revision)), VoucherActions.Issue);
    }

    private Task TextAsync(BizActor actor, string text) => app.AsAsync(actor, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        ModuleIds.Used, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { ["used.voucherText"] = text })));

    private Task<ImportSummaryDto> ImportAsync(BizActor actor, byte[] file, bool dryRun) => app.AsAsync(actor, sp =>
        sp.GetRequiredService<ITransfers>().ImportFileAsync(UsedItemList.Id, new FileUpload("gebraucht.csv", file.Length, new MemoryStream(file)), dryRun));
}
