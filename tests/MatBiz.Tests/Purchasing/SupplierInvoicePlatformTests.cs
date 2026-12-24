using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Purchasing;

/// <summary>What the platform knows of supplier invoices (W-04): "Zu erledigen", the counts at the menu, the search, the tabs and the CSV files.</summary>
[Collection(PurchasingCollection.Name)]
public sealed class SupplierInvoicePlatformTests(PurchasingFactory app)
{
    private Task RefreshAsync(long company) => app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);

    private async Task<List<TodoDto>> PointsAsync(BizActor actor) =>
        [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Purchasing)];

    private async Task<string?> BadgeAsync(BizActor actor, string href)
    {
        app.Services.GetRequiredService<MenuBadgeCache>().Forget(actor.CompanyId);
        return (await app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync())).AllItems.SingleOrDefault(i => i.Href == href)?.Badge?.Text;
    }

    [DatabaseFact]
    public async Task What_came_in_and_what_is_due_is_to_be_done()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        await RefreshAsync(company.Id);
        Assert.Empty(await PointsAsync(admin));
        Assert.Null(await BadgeAsync(admin, SupplierInvoiceTypes.InvoicePages));

        // one e-invoice, then a second: one point with both
        var first = await app.ImportAsync(admin, new SupplierPaper { Due = new DateOnly(2026, 6, 20) });
        await RefreshAsync(company.Id);
        var point = Assert.Single(await PointsAsync(admin));
        Assert.Equal(
            (InvoiceInboxTodoSource.KeyOf(first.Id), "E-Rechnung im Eingang", "HiFi-Versand", SupplierInvoiceTypes.InvoicePages + "/Details?id=" + first.Id),
            (point.Key, point.Title, point.Line, point.ActionHref));
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<ITodos>().CloseAsync(point.Id));
        await RefreshAsync(company.Id);
        Assert.Empty(await PointsAsync(admin));
        var second = await app.ImportAsync(admin, new SupplierPaper { Number = "RE-2", Seller = "Stadtwerke", SellerVat = null, SellerTax = "12/345/67890", Iban = null, Due = new DateOnly(2026, 6, 14) });
        await RefreshAsync(company.Id);
        point = Assert.Single(await PointsAsync(admin)); // a new one brings the point back after it was ticked off
        Assert.Equal((InvoiceInboxTodoSource.KeyOf(second.Id), "2 E-Rechnungen im Eingang", SupplierInvoiceTypes.InvoicePages + "?status=draft"), (point.Key, point.Title, point.ActionHref));
        Assert.Contains("HiFi-Versand", point.Line, StringComparison.Ordinal);
        Assert.Equal("2", await BadgeAsync(admin, SupplierInvoiceTypes.InvoicePages));
        Assert.Empty(await PointsAsync(TestActors.Person(company.Id, PurchasingRights.Read)));

        // approved: due in five days, overdue, and one whose cash discount ends
        await app.InvoicesAsync(admin, i => i.ApproveAsync(first.Id));
        await app.InvoicesAsync(admin, i => i.RejectAsync(second.Id, "Nicht bestellt"));
        var overdue = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-3", Due = new DateOnly(2026, 6, 14) });
        var discount = await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-4", Terms = "#SKONTO#TAGE=10#PROZENT=2.00#\n" });
        await app.ApprovedAsync(admin, new SupplierPaper { Number = "RE-5" }); // due on July 10th
        await RefreshAsync(company.Id);
        var points = (await PointsAsync(admin)).ToDictionary(p => p.Key!, p => (p.Title, p.Severity, p.DueDate));
        Assert.Equal(3, points.Count);
        Assert.Equal(("Rechnung RE-4711 ist f\u00e4llig", TodoSeverity.Info, new DateOnly(2026, 6, 20)), points[PayableTodoSource.KeyOf(first.Id)]);
        Assert.Equal(("Rechnung RE-3 ist \u00fcberf\u00e4llig", TodoSeverity.Urgent, new DateOnly(2026, 6, 14)), points[PayableTodoSource.KeyOf(overdue.Id)]);
        Assert.Equal(("Skonto f\u00fcr Rechnung RE-4 endet", TodoSeverity.Warn, new DateOnly(2026, 6, 20)), points[PayableTodoSource.KeyOf(discount.Id)]);
        Assert.Equal((null, "1"), (await BadgeAsync(admin, SupplierInvoiceTypes.InvoicePages), await BadgeAsync(admin, "/purchasing/Payables")));

        // it names what is to be paid: only for whoever pays
        Assert.Empty(await PointsAsync(TestActors.Person(company.Id, PurchasingRights.InvoicesRead)));
        Assert.Equal(3, (await PointsAsync(TestActors.Person(company.Id, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesPay))).Count);

        await app.AsAsync(admin, sp => sp.GetRequiredService<PayablesService>().PayAsync(overdue.Id, new SupplierPaymentInput { Amount = 238m }));
        await RefreshAsync(company.Id);
        Assert.DoesNotContain(await PointsAsync(admin), p => p.Key == PayableTodoSource.KeyOf(overdue.Id));
        Assert.Null(await BadgeAsync(admin, "/purchasing/Payables"));
    }

    [DatabaseFact]
    public async Task Both_lists_go_into_a_file_for_whoever_may_export()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.VendorAsync(admin);
        await app.ApprovedAsync(admin, new SupplierPaper());
        await app.ImportAsync(admin, new SupplierPaper { Number = "RE-8" });
        using var client = app.ClientAs(admin);
        var csv = await client.GetStringAsync(new Uri("/transfer/export?type=purchasing.invoices", UriKind.Relative));
        Assert.Contains("RE-4711;ER-2026-0001;Rechnung;HiFi-Versand;2026-06-10;2026-07-10;Freigegeben;EUR;200.00;238.00;238.00", csv, StringComparison.Ordinal);
        Assert.Contains("RE-8", csv, StringComparison.Ordinal);
        csv = await client.GetStringAsync(new Uri("/transfer/export?type=purchasing.payables", UriKind.Relative));
        Assert.Contains("RE-4711;ER-2026-0001;HiFi-Versand;DE89370400440532013000;2026-06-10;2026-07-10;EUR;238.00;0.00;0.00;238.00", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("RE-8", csv, StringComparison.Ordinal);
        Assert.Contains("/transfer/export?type=purchasing.invoices", await client.AssertPageAsync(SupplierInvoiceTypes.InvoicePages), StringComparison.Ordinal);

        // the right to export is not enough, nor is the right to read
        foreach (var rights in new[] { new[] { PurchasingRights.Read, "purchasing.export" }, [PurchasingRights.InvoicesRead] })
        {
            using var person = app.ClientAs(TestActors.Person(company.Id, rights));
            using var answer = await person.GetAsync(new Uri("/transfer/export?type=purchasing.payables", UriKind.Relative));
            Assert.False(answer.IsSuccessStatusCode, string.Join(", ", rights));
        }
    }

    [DatabaseFact]
    public async Task An_invoice_is_found_and_has_its_tabs()
    {
        var (company, admin) = await app.CompanyAsync();
        var (supplier, _, order, _) = await app.BoughtAsync(admin);
        var invoice = await app.ApprovedAsync(admin, SupplierInvoiceKit.PaperOf(order, "RE-FIND-77"));
        async Task<List<RecordSummaryDto>> FindAsync(BizActor actor, string text) => [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text))).Groups.SelectMany(g => g.Items)];
        foreach (var text in new[] { "RE-FIND-77", invoice.Number! })
        {
            Assert.Contains(await FindAsync(admin, text), r => r.Record == new RecordRef(PurchasingDocuments.Invoice, invoice.Id));
            Assert.DoesNotContain(await FindAsync(TestActors.Person(company.Id, PurchasingRights.Read), text), r => r.Record.Type == PurchasingDocuments.Invoice);
        }

        async Task<List<(string Key, int? Count)>> TabsAsync(BizActor actor, RecordRef record) =>
            [.. (await app.AsAsync(actor, sp => sp.GetRequiredService<IRecordContributions>().TabsAsync(record))).Where(t => t.Key.EndsWith("nvoices", StringComparison.Ordinal) && t.Key.StartsWith("purchasing.", StringComparison.Ordinal)).Select(t => (t.Key, t.Count))];
        Assert.Equal([(OrderInvoicesTab.Key, 1)], await TabsAsync(admin, new RecordRef(PurchasingDocuments.Order, order.Id)));
        Assert.Equal([(SupplierInvoicesTab.Key, null)], await TabsAsync(admin, new RecordRef("contacts.contact", supplier.Id)));
        Assert.Empty(await TabsAsync(TestActors.Person(company.Id, PurchasingRights.Read, "contacts.read"), new RecordRef(PurchasingDocuments.Order, order.Id)));
    }
}
