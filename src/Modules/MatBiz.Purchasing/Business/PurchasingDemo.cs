using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Numbers;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH" as in the mockups: what the demo items cost at three suppliers, an order whose goods came
/// (<c>B-…-0071</c>), one that came in part and one that is expected in a few days (<c>B-…-0073</c>). Two items stay below their reorder level, so there is
/// something to propose. It writes only into a company without conditions and orders.
/// </summary>
internal sealed class PurchasingDemo(
    ConditionService conditions, ReceiptService receipts, PurchasingDefaults defaults, IDocuments documents, IDocumentEditor editor, IItemReader items, NumberRangeService ranges) : IDemoData
{
    /// <summary>The number of the last order of the demo in the year of today, the one that is expected (<c>B-2026-0073</c>).</summary>
    public const long MockupOrder = 73;

    /// <summary>The number of the first goods receipt of the demo. Every receipt is dated today, whenever its goods came.</summary>
    public const long FirstReceipt = 58;

    /// <summary>Where the context has the order whose goods came.</summary>
    public const string ReceivedKey = "purchasing.order.received";

    /// <summary>Where it has the one that came in part.</summary>
    public const string PartlyKey = "purchasing.order.partly";

    /// <summary>Where it has the one that is expected.</summary>
    public const string ExpectedKey = "purchasing.order.expected";

    /// <summary>The supplier most of the goods come from.</summary>
    public const string Wholesaler = "HiFi-Versand S\u00fcd GmbH";

    /// <summary>The supplier that is a customer too.</summary>
    public const string Dealer = "Nordlicht Audio GmbH";

    /// <summary>The supplier that is dearer, but near.</summary>
    public const string Neighbour = "Elektro Petersen OHG";

    /// <summary>After the stock (250): its opening stock is there first.</summary>
    public int Order => 260;

    public string Key => "purchasing";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((await documents.ListAsync(new DocumentQuery(PurchasingDocuments.Order), ct)).Total > 0
            || context.FindAppId("contacts." + Wholesaler) is not { } wholesaler || context.FindAppId("contacts." + Dealer) is not { } dealer
            || (await conditions.OfSupplierAsync(wholesaler, ct)).Count > 0)
        {
            return;
        }

        async Task PriceAsync(Guid supplier, string number, string sku, decimal price, decimal least, int days, bool preferred = false)
        {
            if (await ItemAsync(number, ct) is { } item)
            {
                await conditions.SaveAsync(
                    new SupplierConditionInput { SupplierId = supplier, ItemId = item, SupplierSku = sku, Price = price, MinQuantity = least, LeadTimeDays = days, IsPreferred = preferred }, create: true, ct);
            }
        }

        await conditions.SaveProfileAsync(wholesaler, new SupplierProfileInput { CustomerAccount = "KW-20457", PaymentTermDays = 30 }, ct);
        await PriceAsync(wholesaler, "A-00142", "HVS-4711", 50.50m, 5m, 5, preferred: true);
        await PriceAsync(wholesaler, "A-00214", "HVS-2250", 31.00m, 2m, 4, preferred: true);
        await PriceAsync(wholesaler, "A-00063", "HVS-6300", 455.00m, 1m, 7, preferred: true);
        await PriceAsync(dealer, "A-00118", "NA-SUB-10", 280.00m, 1m, 10, preferred: true);
        await PriceAsync(dealer, "A-00045", "NA-PS-300", 860.00m, 1m, 14, preferred: true);
        if (context.FindAppId("contacts." + Neighbour) is { } neighbour)
        {
            await PriceAsync(neighbour, "A-00142", "89-0142", 54.90m, 1m, 1);
        }

        // numbers count per year: early in January the earlier orders are of last year, the last one never is
        DateOnly Ago(int days) => context.Ago(days);
        var lastOrder = context.AgoThisYear(3);
        await ranges.SetNextAsync(PurchasingDocuments.Order, context.FirstNumber(MockupOrder, Ago(12), Ago(9), lastOrder), ct);
        await ranges.SetNextAsync(PurchasingDocuments.Receipt, FirstReceipt, ct);

        var done = await PlaceAsync(wholesaler, Ago(12), Ago(7), [("A-00142", 10m)], ct);
        await receipts.ReceiveAsync(done.Id, new ReceiptInput { ReceiptDate = Ago(6), DeliveryNote = "LS-88120" }, ct);

        var parts = await PlaceAsync(dealer, Ago(9), context.Today.AddDays(6), [("A-00045", 4m), ("A-00118", 1m)], ct);
        await receipts.ReceiveAsync(
            parts.Id,
            new ReceiptInput { ReceiptDate = Ago(1), DeliveryNote = "NA-5512", Lines = [.. parts.Lines.Take(1).Select(l => new ReceiptLineInput(l.Id, 2m))] },
            ct);

        var expected = await PlaceAsync(wholesaler, lastOrder, context.Today.AddDays(2), [("A-00214", 20m), ("A-00063", 1m)], ct);
        context.Remember(ReceivedKey, done.Id);
        context.Remember(PartlyKey, parts.Id);
        context.Remember(ExpectedKey, expected.Id);
    }

    private async Task<Guid?> ItemAsync(string number, CancellationToken ct) => (await items.SearchAsync(number, 5, ct: ct)).FirstOrDefault(i => i.Number == number)?.AppId;

    /// <summary>An order to <paramref name="supplier"/> at its prices, placed.</summary>
    private async Task<DocumentDto> PlaceAsync(Guid supplier, DateOnly date, DateOnly expected, (string Number, decimal Quantity)[] wanted, CancellationToken ct)
    {
        var input = await editor.NewAsync(PurchasingDocuments.Order, defaults.Order, ct) with { DocumentDate = date };
        input = await editor.ApplyContactAsync(PurchasingDocuments.Order, input, supplier, ct: ct);
        var lines = new List<DocumentLineInput>();
        foreach (var (number, quantity) in wanted)
        {
            if (await ItemAsync(number, ct) is { } item)
            {
                lines.Add(await editor.ResolveLineAsync(PurchasingDocuments.Order, input, item, quantity, ct: ct));
            }
        }

        var fields = new Dictionary<string, JsonElement>(input.Fields ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal)
        {
            [PurchasingDocuments.ExpectedDate] = JsonSerializer.SerializeToElement(expected.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        };
        var order = await documents.CreateAsync(PurchasingDocuments.Order, input with { Lines = lines, Fields = fields }, ct);
        return await documents.TransitionAsync(order.Id, PurchaseOrderActions.Place, order.Revision, ct: ct);
    }
}
