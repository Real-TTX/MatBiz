using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Stock;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>What of the numbers goes along from a document to the next one (E-02): the delivery note gives them to its invoice, a duplicate starts without.</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingDocumentTests(TrackingFactory app)
{
    [DatabaseFact]
    public async Task The_invoice_of_a_delivery_note_prints_its_numbers_and_a_part_of_it_none()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.InvoicesAsync(admin);
        await app.ReceiveAsync(admin, serial, 2m, Serials("I-1", "I-2"));
        await app.ReceiveAsync(admin, batch, 5m, Batch("IB-1", new DateOnly(2027, 1, 31)));
        var delivery = await app.PackedAsync(admin, null, (serial, 2m), (batch, 5m));
        delivery = await app.IssueAsync(admin, await app.NumberedAsync(admin, delivery.Id, Serials("I-1", "I-2"), Batch("IB-1")));

        // one of two: which one is not known, so the draft says nothing
        var part = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id], [new SuccessorLineInput(delivery.Lines[0].Id, 1m)])));
        Assert.DoesNotContain("SN:", await app.PdfTextAsync(admin, part.Id), StringComparison.Ordinal);
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(part.Id, part.Revision);
            return 0;
        });

        var invoice = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id])));
        invoice = await app.DocsAsync(admin, d => d.TransitionAsync(invoice.Id, InvoiceActions.Issue, invoice.Revision));
        var paper = await app.PdfTextAsync(admin, invoice.Id);
        Assert.Contains("SN: I-1, I-2", paper, StringComparison.Ordinal);
        Assert.Contains("Charge IB-1", paper, StringComparison.Ordinal);

        // the invoice moves nothing
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Empty(await app.OpenAsync(admin, serial));
    }

    [DatabaseFact]
    public async Task A_part_of_several_batches_is_printed_on_no_invoice_even_when_one_had_no_quantity()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.InvoicesAsync(admin);
        await app.ReceiveAsync(admin, item, 10m, Batches(("TA", 6m, null), ("TB", 4m, null)));

        // the first row takes the rest of the line: the rest of the delivery, not of an invoice
        var delivery = await app.ShipAsync(admin, item, 10m, Batches(("TA", null, null), ("TB", 4m, null)));
        var part = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id], [new SuccessorLineInput(delivery.Lines.Single(l => l.ItemId == item.Id).Id, 5m)])));
        Assert.DoesNotContain("Charge", await app.PdfTextAsync(admin, part.Id), StringComparison.Ordinal);
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(part.Id, part.Revision);
            return 0;
        });
        var paper = await app.PdfTextAsync(admin, (await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id])))).Id);
        Assert.Contains("Charge TA (6)", paper, StringComparison.Ordinal);
        Assert.Contains("Charge TB (4)", paper, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Partial_deliveries_name_their_own_numbers_and_a_line_with_another_item_loses_them()
    {
        var (_, admin) = await app.CompanyAsync();
        var (item, other) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Serial));
        await app.ReceiveAsync(admin, item, 3m, Serials("T-1", "T-2", "T-3"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 3m));
        Assert.Empty(order.Lines[0].Extensions);

        var first = await app.PackAsync(admin, order, 1m);
        await app.IssueAsync(admin, await app.NumberedAsync(admin, first.Id, Serials("T-2")));
        var second = await app.PackAsync(admin, order);
        var draft = await app.NowAsync(admin, second.Id);
        Assert.Equal((2m, false), (draft.Lines[0].Quantity, draft.Lines[0].Extensions.ContainsKey(TrackingNames.Numbers)));
        await app.IssueAsync(admin, await app.NumberedAsync(admin, second.Id, Serials("T-1", "T-3")));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));

        // what was typed for one item never counts for another
        var next = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 1m))).Id, Serials("T-9"));
        var typed = next.Lines[0].Extensions[TrackingNames.Numbers];
        Assert.Equal(["T-9"], TrackingLineExtension.Of(typed, item.Id).Serials);
        Assert.True(TrackingLineExtension.Of(typed, other.Id).IsEmpty);
    }

    [DatabaseFact]
    public async Task A_duplicate_starts_without_numbers()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 1m, Serials("D-1"));
        var delivery = await app.ShipAsync(admin, item, 1m, Serials("D-1"));
        var invoice = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id])));
        Assert.True(invoice.Lines.Single(l => l.ItemId == item.Id).Extensions.ContainsKey(TrackingNames.Numbers));
        var copy = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentEditor>().CopyAsync(invoice.Id));
        Assert.DoesNotContain(copy.Lines, l => l.Extensions?.ContainsKey(TrackingNames.Numbers) == true);
    }

    [DatabaseFact]
    public async Task Goods_that_leave_with_the_completed_order_have_the_numbers_of_its_delivery_notes()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.IssueOn, StockModule.IssueOnOrder, ModuleIds.Stock);
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 3m, Serials("O-1", "O-2", "O-3"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 2m));
        var delivery = await app.PackAsync(admin, order);
        await app.IssueAsync(admin, await app.NumberedAsync(admin, delivery.Id, Serials("O-1", "O-3")));
        await app.AgreesAsync(admin, item);
        Assert.Equal(SerialStatus.InStock, (await app.SerialAsync(admin, item, "O-1")).Status);

        var now = await app.NowAsync(admin, order.Id);
        await app.DocsAsync(admin, d => d.TransitionAsync(order.Id, OrderActions.Complete, now.Revision));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal((SerialStatus.Out, SerialStatus.InStock, SerialStatus.Out),
            ((await app.SerialAsync(admin, item, "O-1")).Status, (await app.SerialAsync(admin, item, "O-2")).Status, (await app.SerialAsync(admin, item, "O-3")).Status));
    }

    [DatabaseFact]
    public async Task A_delivery_note_with_goods_that_come_back_moves_both_ways()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 2m, Serials("E-1", "E-2"));
        await app.ShipAsync(admin, item, 1m, Serials("E-1"));

        // the customer gives E-1 back and gets E-2
        var customer = await app.CustomerAsync(admin);
        var draft = await app.PackAsync(admin, await app.OrderAsync(admin, customer, (item, 1m), (item, -1m)), 1m, -1m);
        var delivery = await app.IssueAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("E-2"), Serials("E-1")));
        await app.AgreesAsync(admin, item);
        Assert.Equal((SerialStatus.InStock, SerialStatus.Out), ((await app.SerialAsync(admin, item, "E-1")).Status, (await app.SerialAsync(admin, item, "E-2")).Status));

        // and all of it back again
        await app.TakeBackAsync(admin, delivery.Id);
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal((SerialStatus.Out, SerialStatus.InStock), ((await app.SerialAsync(admin, item, "E-1")).Status, (await app.SerialAsync(admin, item, "E-2")).Status));
    }

    [DatabaseFact]
    public async Task A_cancelled_order_that_moved_both_ways_brings_each_piece_back()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.IssueOn, StockModule.IssueOnOrder, ModuleIds.Stock);
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 2m, Serials("E-1", "E-2"));
        await app.BookAsync(admin, item, -1m, Serials("E-1"));
        await app.DispatchAsync();
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 1m), (item, -1m));
        var draft = await app.PackAsync(admin, order, 1m, -1m);
        await app.IssueAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("E-2"), Serials("E-1")));
        await app.DispatchAsync();
        await app.DocsAsync(admin, async d => await d.TransitionAsync(order.Id, OrderActions.Complete, (await d.GetAsync(order.Id))!.Revision));
        await app.AgreesAsync(admin, item);
        Assert.Equal((SerialStatus.InStock, SerialStatus.Out), ((await app.SerialAsync(admin, item, "E-1")).Status, (await app.SerialAsync(admin, item, "E-2")).Status));

        await app.TakeBackAsync(admin, draft.Id);
        await app.DispatchAsync();
        await app.DocsAsync(admin, async d => await d.TransitionAsync(order.Id, OrderActions.Cancel, (await d.GetAsync(order.Id))!.Revision, "Zur\u00fcck"));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal((SerialStatus.Out, SerialStatus.InStock), ((await app.SerialAsync(admin, item, "E-1")).Status, (await app.SerialAsync(admin, item, "E-2")).Status));
    }
}
