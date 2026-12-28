using System.Text.Json;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Todos;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Used.UsedKit;

namespace MatBiz.Tests.Used;

/// <summary>The entries of the margins over the whole life of an invoice (E-01).</summary>
[Collection(PaymentsCollection.Name)]
public sealed class MarginTests(PaymentsFactory app)
{
    [DatabaseFact]
    public async Task Issuing_the_invoice_writes_the_margin_and_the_counter_document_reverses_it()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        var invoice = await app.SellAsync(admin, item);

        // there with the issue, before any event went out
        var sale = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal((MarginRecordKind.Sale, 449m, 249m, 200m, 168.07m, 31.93m, 19m), (sale.Kind, sale.SalePrice, sale.PurchasePrice, sale.Margin, sale.MarginNet, sale.MarginVat, sale.RatePercent));
        Assert.Equal((invoice.Id, invoice.Number, (Guid?)item), (sale.DocumentId, sale.DocumentNumber, sale.ItemAppId));

        await app.DispatchAsync();
        await AgainAsync(invoice.Id);
        Assert.Single(await app.EntriesAsync(admin));

        // the item changes afterwards: the counter document takes back what was booked, not what would come out today
        await app.CancelAsync(admin, invoice.Id);
        await app.DispatchAsync();
        await AgainAsync(invoice.Id);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(2, entries.Count);
        var back = entries[1];
        Assert.Equal((MarginRecordKind.CreditNote, -449m, -249m, -200m, -168.07m, -31.93m), (back.Kind, back.SalePrice, back.PurchasePrice, back.Margin, back.MarginNet, back.MarginVat));
        Assert.Equal(InvoicingDocuments.CreditNote, back.DocumentType);
        var totals = await app.TotalsAsync(admin);
        Assert.Equal((0m, 0m, 0m), (totals.Margin, totals.MarginNet, totals.MarginVat));

        Task AgainAsync(Guid id) => app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<MarginBook>().DocumentAsync(id, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task Part_of_several_comes_back_and_the_rest_to_the_cent()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);

        // three of the same kind: no single piece, 33.33 each bought for 20.01
        var item = await app.SinglePieceAsync(admin, "Tonabnehmer", 33.33m, i => i with { IsUnique = false });
        await app.BuyAsync(admin, item, 20.01m);
        var invoice = await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => d with { Lines = [d.Lines![0] with { Quantity = 3m }] }));
        for (var i = 0; i < 3; i++)
        {
            await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        }

        var entries = await app.EntriesAsync(admin);
        Assert.Equal([3m, -1m, -1m, -1m], entries.Select(e => e.Quantity));
        Assert.Equal((99.99m, 60.03m, 39.96m), (entries[0].SalePrice, entries[0].PurchasePrice, entries[0].Margin));
        Assert.Equal(0m, entries.Sum(e => e.SalePrice));
        Assert.Equal(0m, entries.Sum(e => e.PurchasePrice));
        Assert.Equal(0m, entries.Sum(e => e.Margin));
        Assert.Equal(0m, entries.Sum(e => e.MarginNet));
        Assert.Equal(0m, entries.Sum(e => e.MarginVat));
        Assert.All(entries, e => Assert.Equal(e.Margin, e.MarginNet + e.MarginVat));
    }

    [DatabaseFact]
    public async Task A_loss_counts_as_zero_and_does_not_lower_the_other_margins()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SellAsync(admin, await app.BoughtAsync(admin, "Mit Verlust", 100m, 300m), await app.BoughtAsync(admin));
        var totals = await app.TotalsAsync(admin);
        var rate = Assert.Single(totals.Rates);
        Assert.Equal((549m, 549m, 200m, 168.07m, 31.93m), (rate.SalePrice, rate.PurchasePrice, rate.Margin, rate.MarginNet, rate.MarginVat));
    }

    [DatabaseFact]
    public async Task A_discount_of_the_document_is_shared_by_its_lines()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [await app.BoughtAsync(admin), await app.BoughtAsync(admin, "Dual", 151m, 60m)], d => d with { DiscountPercent = 10m });
        var invoice = await app.IssueAsync(admin, draft);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(540m, invoice.Totals.Gross);
        Assert.Equal(invoice.Totals.Gross, entries.Sum(e => e.SalePrice));
        Assert.Equal([155.10m, 75.90m], entries.Select(e => e.Margin));
    }

    [DatabaseFact]
    public async Task A_cash_discount_lowers_the_margin_on_the_day_of_the_payment_and_its_reversal_brings_it_back()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var may = new DateOnly(2026, 5, 28);
        var item = await app.SinglePieceAsync(admin, "Thorens TD 160", 449m);
        await app.BuyAsync(admin, item, 249m, may);
        var invoice = await app.IssueAsync(admin, await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], d => WithDiscount(d) with { DocumentDate = may }));
        await app.DispatchAsync();
        var payment = await app.PayAsync(admin, invoice.Id, 440.02m, 8.98m, new DateOnly(2026, 6, 2));
        await app.DispatchAsync();

        // 2 % of 449.00, in the month of the payment
        var discount = Assert.Single(await app.EntriesAsync(admin));
        Assert.Equal((MarginRecordKind.CashDiscount, -8.98m, 0m, -8.98m), (discount.Kind, discount.SalePrice, discount.PurchasePrice, discount.Margin));
        Assert.Equal((invoice.Id, new DateOnly(2026, 6, 2)), (discount.DocumentId, discount.SupplyDate));
        Assert.Equal(31.93m, (await app.TotalsAsync(admin, new MarginQuery(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 31)))).MarginVat);
        var whole = new MarginQuery(new DateOnly(2026, 5, 1), new DateOnly(2026, 12, 31));
        Assert.Equal((191.02m, 160.52m, 30.50m), await app.TotalsAsync(admin, whole) is var t ? (t.Margin, t.MarginNet, t.MarginVat) : default);

        await app.PayAsync(admin, p => p.ReverseAsync(payment.Id, new ReverseInput("Falsch gebucht")));
        await app.DispatchAsync();
        Assert.Equal((200m, 168.07m, 31.93m), await app.TotalsAsync(admin, whole) is var r ? (r.Margin, r.MarginNet, r.MarginVat) : default);
    }

    [DatabaseFact]
    public async Task A_piece_bought_back_is_sold_again_and_the_first_invoice_can_still_be_cancelled()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        var first = await app.SellAsync(admin, item);

        await app.BuyAsync(admin, item, 300m, Today);
        Assert.Equal((UsedItemStatus.Available, 300m), await app.PieceAsync(admin, item) is var back ? (back.Status, back.PurchasePrice!.Value) : default);
        var second = await app.SellAsync(admin, item);
        Assert.Equal([200m, 149m], (await app.EntriesAsync(admin)).Select(e => e.Margin));

        // the first sale is taken back with its own purchase price; the piece stays sold with the second one
        await app.CancelAsync(admin, first.Id);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal([200m, 149m, -200m], entries.Select(e => e.Margin));
        Assert.Equal(-249m, entries[2].PurchasePrice);
        Assert.Equal((UsedItemStatus.Sold, (Guid?)second.Id), await app.PieceAsync(admin, item) is var sold ? (sold.Status, sold.SoldDocumentId) : default);
    }

    [DatabaseFact]
    public async Task What_happened_while_the_module_was_off_is_caught_up_once()
    {
        var company = await app.UsedCompanyAsync(requireVoucher: false);
        var admin = TestActors.Admin(company);
        var item = await app.BoughtAsync(admin);
        var kept = await app.SellAsync(admin, await app.BoughtAsync(admin, "Bleibt", 300m, 200m));
        var draft = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [item], WithDiscount);
        await app.SwitchAsync(company, on: false);
        var invoice = await app.IssueAsync(admin, draft);
        await app.CancelAsync(admin, kept.Id);
        await app.DispatchAsync();
        await app.PayAsync(admin, invoice.Id, 440.02m, 8.98m);
        await app.DispatchAsync();

        await app.SwitchAsync(company, on: true);
        var entries = await app.EntriesAsync(admin);
        Assert.Equal(191.02m, entries.Sum(e => e.Margin));
        Assert.Equal(4, entries.Count);
        Assert.Equal((UsedItemStatus.Sold, (Guid?)invoice.Id), await app.PieceAsync(admin, item) is var piece ? (piece.Status, piece.SoldDocumentId) : default);

        await app.SwitchAsync(company, on: false);
        await app.SwitchAsync(company, on: true);
        Assert.Equal(entries.Select(e => e.Id), (await app.EntriesAsync(admin)).Select(e => e.Id));
    }

    [DatabaseFact]
    public async Task A_sale_whose_purchase_price_nobody_knew_is_missing_until_it_is_added()
    {
        // sold under the margin scheme before the module was on: nobody asked for a price
        var company = await app.CompanyAsync("Vorher");
        var admin = TestActors.Admin(company);
        var invoice = await app.IssueAsync(admin, await app.SaleDraftAsync(
            admin, InvoicingDocuments.Invoice, [], null, Line("Thorens ohne Artikel", 1m, 449m) with { TaxCase = TaxCaseKeys.Margin }));
        await app.SwitchAsync(company, on: true);

        var totals = await app.TotalsAsync(admin);
        Assert.Empty(totals.Rates);
        var gap = Assert.Single(totals.Missing);
        Assert.Equal((invoice.Id, MarginGapReason.Item, 449m), (gap.DocumentId, gap.Reason, gap.SalePrice));
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        Assert.Contains("used.gaps", await TodosAsync());

        Assert.Equal("required", await CodeAsync(() => app.CloseAsync(admin, gap.Id, null)));
        Assert.Equal("invalid_price", await CodeAsync(() => app.CloseAsync(admin, gap.Id, -1m)));
        await app.CloseAsync(admin, gap.Id, 249m);
        Assert.Equal((200m, 0), await app.TotalsAsync(admin) is var full ? (full.Margin, full.Missing.Count) : default);
        Assert.Equal("not_found", await CodeAsync(() => app.CloseAsync(admin, gap.Id, 1m)));
        await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
        Assert.DoesNotContain("used.gaps", await TodosAsync());

        // cancelled afterwards, it is zero again
        await app.CancelAsync(admin, invoice.Id);
        Assert.Equal(0m, (await app.TotalsAsync(admin)).Margin);

        async Task<IEnumerable<string?>> TodosAsync() => (await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Select(t => t.Key);
    }

    [DatabaseFact]
    public async Task An_export_stays_one_whatever_was_added_first()
    {
        var admin = TestActors.Admin(await app.UsedCompanyAsync());
        var piece = await app.BoughtAsync(admin);
        var service = await app.ItemAsync(admin, "Verpackung", 20m, ItemKind.Service);
        foreach (var (kind, forService) in new[] { (ContactKind.Company, TaxCaseKeys.OutsideScope), (ContactKind.Person, TaxCaseKeys.Taxable) })
        {
            var zurich = await app.CustomerAsync(admin, c => c with
            {
                Kind = kind, Name = kind == ContactKind.Company ? "Seeklang AG" : null, FirstName = "Urs", LastName = "Keller", Street = "Bahnhofstrasse 10", PostalCode = "8001", City = "Zuerich", Country = "CH",
            });
            foreach (var items in new[] { new[] { service, piece }, [piece, service] })
            {
                // each line is saved before the next one is added, as on the pages
                var draft = await app.DocsAsync(admin, async d => await d.CreateAsync(InvoicingDocuments.Invoice, await app.InputAsync(admin, InvoicingDocuments.Invoice, zurich)));
                foreach (var item in items)
                {
                    draft = await AddAsync(draft, item);
                }

                Assert.Equal((kind, TaxCaseKeys.Export), (kind, draft.Lines.Single(l => l.ItemId == piece).TaxCase));
                Assert.Equal((kind, forService), (kind, draft.Lines.Single(l => l.ItemId == service).TaxCase));
            }
        }

        // at home it is sold under the margin scheme as ever, also beside a service
        var home = await app.SaleDraftAsync(admin, InvoicingDocuments.Invoice, [service, piece]);
        Assert.Equal([TaxCaseKeys.Taxable, TaxCaseKeys.Margin], home.Lines.Select(l => l.TaxCase));

        Task<DocumentDto> AddAsync(DocumentDto draft, Guid item) => app.AsAsync(admin, async sp =>
        {
            var editor = sp.GetRequiredService<IDocumentEditor>();
            var line = await editor.ResolveLineAsync(draft.TypeId, DocumentInputs.From(draft), item, 1m);
            return await editor.ChangeLineAsync(draft.Id, draft.Revision, new LineChange(LineChangeKind.Add, Line: line));
        });
    }

    [DatabaseFact]
    public async Task A_booked_entry_is_never_changed_or_deleted()
    {
        var company = await app.UsedCompanyAsync();
        var admin = TestActors.Admin(company);
        await app.SellAsync(admin, await app.BoughtAsync(admin));
        await app.AsAsync(admin, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Used.Data.UsedDbContext>();
            var entry = await db.MarginRecord.SingleAsync();
            entry.Margin = 1m;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
            db.Remove(await db.MarginRecord.SingleAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        });
    }
}

internal static class GapKit
{
    public static Task CloseAsync(this InvoicingFactory app, Kernel.Hosting.BizActor actor, Guid gap, decimal? price) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<MarginService>().CloseGapAsync(gap, new MarginGapInput(price)));
}
