using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Used;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;

namespace MatBiz.Used.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": four used pieces of the demo items, bought with two vouchers, one of them sold under the margin scheme. The
/// last one still has no voucher, so there is something to do.
/// </summary>
internal sealed class UsedDemo(
    UsedItemService pieces, VoucherDrafts drafts, ModuleSwitchService modules, IDocuments documents, IDocumentEditor editor, IItemReader items, IBizHost host) : IDemoData
{
    /// <summary>The numbers of the pieces, as the demo of the module items has them; the last one is sold.</summary>
    public static IReadOnlyList<string> Numbers { get; } = ["A-00401", "A-00402", "A-00403", "A-00404"];

    /// <summary>Where the context has the invoice of the sold piece.</summary>
    public const string InvoiceKey = "used.invoice";

    /// <summary>After invoices (220), payments (230) and purchasing (260).</summary>
    public int Order => 280;

    public string Key => "used";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var found = new List<ItemRef>();
        foreach (var number in Numbers)
        {
            if ((await items.SearchAsync(number, 5, ct: ct)).FirstOrDefault(i => i.Number == number) is not { } item)
            {
                return;
            }

            found.Add(item);
        }

        await modules.EnableAsync(ModuleIds.Used, withRequirements: true, ct);
        if ((await pieces.ListAsync(ListRequest.Default, ct)).Total > 0)
        {
            return;
        }

        async Task DescribeAsync(ItemRef item, string condition, string note, string serial) => await pieces.SaveAsync(
            item.AppId, new UsedItemInput { Condition = condition, ConditionNote = T(note), SerialNumber = serial, IsUnique = true, MarginScheme = true }, ct);
        await DescribeAsync(found[0], "gebraucht", "Thorens", "TD160-48217");
        await DescribeAsync(found[1], "gebraucht", "Marantz", "2270-31905");
        await DescribeAsync(found[2], "defekt", "Dual", "1219-77041");
        await DescribeAsync(found[3], "gebraucht", "Technics", "SL-B2290114");

        // numbers count per year: everything of the demo lies in the year of today
        DateOnly Ago(int days) => context.Today.AddDays(-days) is var day && day.Year == context.Today.Year ? day : new DateOnly(context.Today.Year, 1, 1);
        if (context.FindAppId("contacts.Plattenladen Ottensen") is not { } seller || context.FindAppId("contacts.Caf\u00e9 Elbblick") is not { } buyer)
        {
            return;
        }

        await BuyAsync(seller, Ago(20), [(found[0].AppId, 249m), (found[3].AppId, 390m)], ct);
        await BuyAsync(seller, Ago(8), [(found[1].AppId, 820m)], ct);

        var input = await editor.PrepareAsync(InvoicingDocuments.Invoice, new PrepareInput(buyer), DocumentDefaults.None, ct) with { DocumentDate = context.Today, Subject = T("Invoice") };
        var line = await editor.ResolveLineAsync(InvoicingDocuments.Invoice, input, found[3].AppId, 1m, ct: ct);
        var invoice = await documents.CreateAsync(InvoicingDocuments.Invoice, input with { Lines = [line] }, ct);
        invoice = await documents.TransitionAsync(invoice.Id, InvoiceActions.Issue, invoice.Revision, ct: ct);
        context.Remember(InvoiceKey, invoice.Id);
    }

    private async Task BuyAsync(Guid seller, DateOnly date, (Guid Item, decimal? Price)[] bought, CancellationToken ct)
    {
        var voucher = await drafts.CreateAsync(seller, date, bought, ct);
        await documents.TransitionAsync(voucher.Id, VoucherActions.Issue, voucher.Revision, ct: ct);
    }

    private string T(string key) => Text.In(host.Actor.Language, "used.Demo." + key);
}
