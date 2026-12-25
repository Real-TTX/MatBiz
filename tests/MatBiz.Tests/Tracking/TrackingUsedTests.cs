using System.Text;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tracking;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Used.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>A used piece (E-01) that is tracked by its serial number (E-02): both modules have something to say at its lines.</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingUsedTests(TrackingFactory app)
{
    [DatabaseFact]
    public async Task The_serial_number_of_a_used_piece_stands_once_on_the_invoice()
    {
        var (_, admin) = await app.CompanyAsync();
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Used, withRequirements: true));
        await app.InvoicesAsync(admin);
        var (piece, other) = (await UsedAsync(admin, "SN-77"), await UsedAsync(admin, "SN-88"));
        await app.ReceiveAsync(admin, piece, 1m, Serials("SN-77"));
        await app.ReceiveAsync(admin, other, 1m, Serials("RAHMEN-5"));

        // the delivery note has the numbers of the stock only, and asks for them once
        var draft = await app.PackedAsync(admin, null, (piece, 1m), (other, 1m));
        using var client = app.ClientAs(admin);
        var line = await client.AssertPageAsync($"/sales/Deliveries/Line?id={draft.Id}&line={draft.Lines[0].Id}");
        Assert.Contains("ext.tracking.numbers.serials", line.Replace("Line.Ext[", "ext.", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("used.piece", line, StringComparison.Ordinal);
        var delivery = await app.IssueAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("SN-77"), Serials("RAHMEN-5")));
        await app.AgreesAsync(admin, piece);
        Assert.Contains("SN: SN-77", await app.PdfTextAsync(admin, delivery.Id), StringComparison.Ordinal);

        // the invoice says what is known of the piece; what differs stays visible
        var invoice = await app.DocsAsync(admin, d => d.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, [delivery.Id])));
        var paper = await app.PdfTextAsync(admin, invoice.Id);
        Assert.Contains("Seriennummer: SN-77", paper, StringComparison.Ordinal);
        Assert.DoesNotContain("SN: SN-77", paper, StringComparison.Ordinal);
        Assert.Contains("Seriennummer: SN-88", paper, StringComparison.Ordinal);
        Assert.Contains("SN: RAHMEN-5", paper, StringComparison.Ordinal);

        // without the other module nobody else says it
        await app.SwitchOffAsync(admin, ModuleIds.Used);
        Assert.Contains("SN: SN-77", await app.PdfTextAsync(admin, invoice.Id), StringComparison.Ordinal);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Used, withRequirements: true));

        // the e-invoice says the same as the paper
        invoice = await app.DocsAsync(admin, async d => await d.UpdateAsync(invoice.Id, DocumentInputs.From(invoice) with { EInvoiceFormat = EInvoiceFormat.Zugferd }, invoice.Revision));
        invoice = await app.DocsAsync(admin, d => d.TransitionAsync(invoice.Id, InvoiceActions.Issue, invoice.Revision));
        var xml = Encoding.UTF8.GetString((await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentOutput>().XmlAsync(invoice.Id))).Content);
        Assert.Contains("Seriennummer: SN-77", xml, StringComparison.Ordinal);
        Assert.DoesNotContain("SN: SN-77", xml, StringComparison.Ordinal);
        Assert.Contains("SN: RAHMEN-5", xml, StringComparison.Ordinal);
    }

    /// <summary>A single used piece the stock counts by its serial number.</summary>
    private async Task<ItemDto> UsedAsync(BizActor admin, string serial)
    {
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.AsAsync(admin, sp => sp.GetRequiredService<UsedItemService>().SaveAsync(item.Id, new UsedItemInput { Condition = "gebraucht", SerialNumber = serial, IsUnique = true }));
        return item;
    }
}
