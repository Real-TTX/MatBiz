using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Service;
using MatBiz.Service;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Service;

/// <summary>A done order is billed exactly once (E-09): the draft, two people at once, a draft that goes, an invoice that is cancelled, news that come late.</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceBillingTests(ServiceFactory app)
{
    [DatabaseFact]
    public async Task A_done_order_becomes_one_invoice_draft()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var goods = await app.GoodsAsync(admin, 0m);
        var order = await app.OrderAsync(admin);
        await app.HoursAsync(admin, order, 2.5m, text: "Pumpe zerlegt");
        await app.MaterialAsync(admin, order, 2m, null, item: goods.Id);
        await app.MaterialAsync(admin, order, 1m, 7.125m, "Schlauchschelle");
        Assert.Equal("not_done", await CodeAsync(() => app.BillAsync(admin, order)));
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Dicht");

        var made = await app.BillAsync(admin, order);
        var invoice = await app.GetAsync(admin, made.InvoiceId);
        Assert.Equal((false, ServiceOrderStatus.Billed, DocumentPhase.Draft), (made.Existing, made.Order.Status, invoice.Phase));
        Assert.Equal((order.Number, "Pumpe undicht", order.ContactId, (DateOnly?)Today), (invoice.Reference, invoice.Subject, invoice.ContactId, invoice.SupplyDate));
        Assert.Equal(
            [("Arbeitszeit", 2.5m, 80m, "Std."), (goods.Name, 2m, 24.90m, invoice.Lines[1].Unit), ("Schlauchschelle", 1m, 7.125m, invoice.Lines[2].Unit)],
            invoice.Lines.Select(l => (l.Name, l.Quantity, l.UnitPrice, l.Unit)));
        Assert.Contains("Pumpe zerlegt", invoice.Lines[0].Description, StringComparison.Ordinal);
        Assert.Equal(goods.Id, invoice.Lines[1].ItemId);
        Assert.Equal(made.Order.Amount, invoice.Totals.Net);

        var again = await app.BillAsync(admin, order);
        Assert.Equal((true, made.InvoiceId), (again.Existing, again.InvoiceId));
        Assert.Equal(1, await app.InvoiceCountAsync(admin));
        Assert.Equal("order_closed", await CodeAsync(() => app.HoursAsync(admin, order, 1m)));

        // nothing on it, or nobody to send it to: said at the field
        var empty = await app.OrderAsync(admin);
        await app.StatusAsync(admin, empty, ServiceOrderStatus.Done, "Nichts gefunden");
        Assert.Equal(("no_items", nameof(ServiceOrderDto.Items)), await RefusalAsync(empty));
        var nobody = await app.OrderAsync(admin, o => o with { ContactId = null });
        await app.HoursAsync(admin, nobody, 1m);
        await app.StatusAsync(admin, nobody, ServiceOrderStatus.Done, "Fertig");
        Assert.Equal(("no_contact", nameof(ServiceOrderDto.ContactId)), await RefusalAsync(nobody));
        Assert.Equal(1, await app.InvoiceCountAsync(admin));

        async Task<(string, string?)> RefusalAsync(ServiceOrderDto refused)
        {
            var ex = await Assert.ThrowsAsync<BizException>(() => app.BillAsync(admin, refused));
            return (ex.Code, ex.Field);
        }
    }

    [DatabaseFact]
    public async Task Two_people_at_once_make_one_draft()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.BillAsync(admin, order)));
        Assert.Single(results.Select(r => r.InvoiceId).Distinct());
        Assert.Single(results, r => !r.Existing);
        Assert.Equal(1, await app.InvoiceCountAsync(admin));
    }

    [DatabaseFact]
    public async Task A_deleted_draft_and_a_cancelled_invoice_open_the_order_again()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var first = await app.BillAsync(admin, order);
        await app.DeleteDraftAsync(admin, first.InvoiceId);

        // before the news of it arrived: the next bill sees how the draft stands
        var second = await app.BillAsync(admin, order);
        Assert.Equal((false, true), (second.Existing, second.InvoiceId != first.InvoiceId));
        await app.DispatchAsync();
        Assert.Equal((ServiceOrderStatus.Billed, second.InvoiceId), (await StateAsync(), (await app.NowAsync(admin, order)).InvoiceId));

        var issued = await app.IssueAsync(admin, await app.GetAsync(admin, second.InvoiceId));
        await app.DispatchAsync();
        Assert.Equal(issued.Number, (await app.NowAsync(admin, order)).InvoiceNumber);
        await app.CancelAsync(admin, second.InvoiceId);
        await app.DispatchAsync();
        var open = await app.NowAsync(admin, order);
        Assert.Equal((ServiceOrderStatus.Done, null, null), (open.Status, open.InvoiceId, open.InvoiceNumber));
        Assert.False((await app.BillAsync(admin, order)).Existing);

        async Task<ServiceOrderStatus> StateAsync() => (await app.NowAsync(admin, order)).Status;
    }

    [DatabaseFact]
    public async Task A_credit_over_a_part_opens_nothing()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var billed = await app.BillAsync(admin, order);
        var issued = await app.IssueAsync(admin, await app.GetAsync(admin, billed.InvoiceId));
        await app.IssueAsync(admin, await app.CreditAsync(admin, issued, 1m));
        await app.DispatchAsync();
        Assert.Equal((ServiceOrderStatus.Billed, billed.InvoiceId), ((await app.NowAsync(admin, order)).Status, (await app.NowAsync(admin, order)).InvoiceId));
        Assert.True((await app.BillAsync(admin, order)).Existing);
    }

    [DatabaseFact]
    public async Task What_happened_while_the_module_was_off_is_made_up_for()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var billed = await app.BillAsync(admin, order);
        await app.WhileOffAsync(company, ModuleIds.Service, async () =>
        {
            await app.DeleteDraftAsync(admin, billed.InvoiceId);
            await app.DispatchAsync();
        });
        Assert.Equal(ServiceOrderStatus.Done, (await app.NowAsync(admin, order)).Status);
    }

    [DatabaseFact]
    public async Task Billing_takes_the_rights_of_the_invoices_too()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var half = TestActors.Person(company, ServiceModule.Read, ServiceModule.Write, ServiceModule.Bill);
        Assert.Equal("forbidden", await CodeAsync(() => app.BillAsync(half, order)));
        Assert.Equal("forbidden", await CodeAsync(() => app.BillAsync(TestActors.Person(company, ServiceModule.Read, ServiceModule.ReadInvoices, ServiceModule.WriteInvoices), order)));
        Assert.Equal(0, await app.InvoiceCountAsync(admin));
    }

    [DatabaseFact]
    public async Task A_customer_abroad_gets_the_tax_case_of_a_service()
    {
        var (_, admin) = await app.ServiceCompanyAsync();
        var customer = await app.CustomerAsync(admin, c => c with { VatId = "ATU12345675", Addresses = [new AddressInput { Street = "Ring 1", Zip = "1010", City = "Wien", Country = "AT" }] });
        var order = await app.OrderAsync(admin, o => o with { ContactId = customer });
        await app.HoursAsync(admin, order, 1m);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Fertig");
        var invoice = await app.GetAsync(admin, (await app.BillAsync(admin, order)).InvoiceId);
        Assert.Equal("eu_service", invoice.TaxCase);
        Assert.Equal(0m, invoice.Totals.Tax);
    }
}
