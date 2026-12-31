using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Texts;

namespace MatBiz.Sales.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the quote of the mockup for „Café Elbblick" as a draft (6.480,00 gross), two quotes that
/// are sent (one ends in a few days), two that became orders (one open, one confirmed), one completed order and one that is partly delivered (W-02).
/// It writes only into a company without quotes and orders.
/// </summary>
public sealed class SalesDemo(SalesService sales, DeliveryService deliveries, SalesDefaults defaults, IDocuments documents, IDocumentEditor editor, IItemReader items, NumberRangeService ranges, IBizHost host) : IDemoData
{
    /// <summary>The number of the mockup's quote in the year of today (<c>AN-2026-0193</c>), the last of the demo.</summary>
    public const long MockupQuote = 193;

    /// <summary>The number of the last order of the demo.</summary>
    public const long LastOrder = 114;

    /// <summary>The number of the mockup's delivery note (<c>LS-2026-0204</c>).</summary>
    public const long MockupDelivery = 204;

    /// <summary>The customer of the mockup.</summary>
    public const string CafeElbblick = "Caf\u00e9 Elbblick";

    public int Order => 200;

    public string Key => "sales";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if ((await documents.ListAsync(new DocumentQuery(SalesDocuments.Quote), ct)).Total > 0 || (await documents.ListAsync(new DocumentQuery(SalesDocuments.Order), ct)).Total > 0)
        {
            return;
        }

        // written in the order of their dates, so numbers and dates agree; they count per year, and early in January some are of last year
        DateOnly Ago(int days) => context.Ago(days);
        await ranges.SetNextAsync(SalesDocuments.Quote, context.FirstNumber(MockupQuote, Ago(34), Ago(25), Ago(16), Ago(6), context.Today), ct);
        await ranges.SetNextAsync(SalesDocuments.Order, context.FirstNumber(LastOrder, Ago(48), Ago(9), context.Today, context.Today), ct);
        await ranges.SetNextAsync(SalesDocuments.Delivery, MockupDelivery, ct);

        var hotel = await QuoteAsync(context, DemoContext.Klangwerk.FirstCustomer, "Hotel", Ago(34), Ago(34).AddDays(30), [("A-00142", 24m, 5m), ("A-00063", 3m, 0m), ("L-00004", 32m, 0m)], ct);
        var shop = await QuoteAsync(context, "Plattenladen Ottensen", "Shop", Ago(25), context.Today.AddDays(5), [("A-00045", 2m, 0m), ("A-00214", 6m, 0m)], ct);
        var office = await QuoteAsync(context, "Kanzlei Brandt & Partner", "Office", Ago(16), Ago(16).AddDays(30), [("A-00142", 4m, 0m), ("A-00063", 1m, 0m), ("L-00004", 6m, 0m)], ct);
        var home = await QuoteAsync(context, "Jonas Weber", "LivingRoom", Ago(6), Ago(6).AddDays(30), [("A-00118", 1m, 0m), ("A-00045", 1m, 0m)], ct);
        await CafeAsync(context, ct);

        await SendAsync(shop, ct);
        await SendAsync(home, ct);

        var done = await OrderAsync(context, "Plattenladen Ottensen", "BackRoom", Ago(48), Ago(27), [("A-00142", 2m, 0m), ("A-00214", 1m, 0m)], ct);
        done = await documents.TransitionAsync(done.Id, OrderActions.Confirm, done.Revision, ct: ct);
        await documents.TransitionAsync(done.Id, OrderActions.Complete, done.Revision, ct: ct);

        var parts = await OrderAsync(context, "Nordlicht Audio GmbH", "Showroom", Ago(9), context.Today.AddDays(5), [("A-00045", 2m, 0m), ("A-00118", 4m, 0m)], ct);
        parts = await documents.TransitionAsync(parts.Id, OrderActions.Confirm, parts.Revision, ct: ct);
        await DeliverHalfAsync(parts, context.AgoThisYear(2), ct);

        await SendAsync(hotel, ct);
        var big = await sales.ToOrderAsync(hotel.Id, ct: ct);
        big = await WithDeliveryAsync(big, context.Today.AddDays(12), ct);
        await documents.TransitionAsync(big.Id, OrderActions.Confirm, big.Revision, ct: ct);

        await SendAsync(office, ct);
        await sales.ToOrderAsync(office.Id, ct: ct);
    }

    /// <summary>A delivery note with half of the order, issued; the rest stays open.</summary>
    private async Task DeliverHalfAsync(DocumentDto order, DateOnly day, CancellationToken ct)
    {
        var half = order.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => new SuccessorLineInput(l.Id, Math.Ceiling(l.Quantity / 2m))).ToList();
        if (half.Count == 0)
        {
            return;
        }

        var delivery = await deliveries.CreateFromOrderAsync(order.Id, half, ct: ct);
        delivery = await deliveries.UpdateAsync(
            delivery.Id,
            new DeliveryInput { DocumentDate = day, DeliveryDate = day, Subject = delivery.Subject, ShippingMethod = T("Showroom.Shipping"), Packages = 3m, Weight = 38.5m, Revision = delivery.Revision },
            ct: ct);
        await deliveries.IssueAsync(delivery.Id, delivery.Revision, ct);
    }

    /// <summary>The quote of the mockup (docs/rebuild/mockups/png/04-beleg.png), sum by sum.</summary>
    private async Task CafeAsync(DemoContext context, CancellationToken ct)
    {
        if (await StartAsync(context, SalesDocuments.Quote, CafeElbblick, "Cafe", context.Today, ct) is not { } input)
        {
            return;
        }

        input = input with
        {
            ValidUntil = context.Today.AddDays(30),
            ClosingText = T("Cafe.Closing"),
            DiscountAmount = 54.82m,
            DiscountLabel = T("Cafe.Discount"),
            PaymentTermDays = 14,
            CashDiscountPercent = 2m,
            CashDiscountDays = 7,
        };
        var lines = new List<DocumentLineInput>();
        foreach (var (number, quantity, discount) in new[]
                 {
                     ("A-00142", 8m, 0m), ("A-00063", 1m, 0m), ("A-00214", 2m, 0m), ("A-00118", 2m, 0m), ("L-00004", 24m, 0m), ("A-00045", 1m, 10m),
                 })
        {
            await AddAsync(lines, SalesDocuments.Quote, input, number, quantity, discount, ct);
            if (number == "L-00004")
            {
                lines.Add(new DocumentLineInput { Kind = DocumentLineKind.Text, Name = T("Cafe.Text") });
            }
        }

        var quote = await documents.CreateAsync(SalesDocuments.Quote, input with { Lines = lines }, ct);
        context.Remember("sales.quote.cafe", quote.Id);
    }

    private async Task<DocumentDto> QuoteAsync(DemoContext context, string customer, string text, DateOnly date, DateOnly until, (string Number, decimal Quantity, decimal Discount)[] lines, CancellationToken ct) =>
        await CreateAsync(context, SalesDocuments.Quote, customer, text, date, i => i with { ValidUntil = until }, lines, ct);

    private async Task<DocumentDto> OrderAsync(DemoContext context, string customer, string text, DateOnly date, DateOnly delivery, (string Number, decimal Quantity, decimal Discount)[] lines, CancellationToken ct) =>
        await CreateAsync(context, SalesDocuments.Order, customer, text, date, i => i with { Fields = Delivery(delivery) }, lines, ct);

    private async Task<DocumentDto> CreateAsync(
        DemoContext context,
        string typeId,
        string customer,
        string text,
        DateOnly date,
        Func<DocumentInput, DocumentInput> more,
        (string Number, decimal Quantity, decimal Discount)[] items,
        CancellationToken ct)
    {
        var input = more(await StartAsync(context, typeId, customer, text, date, ct) ?? throw new InvalidOperationException($"The demo knows no contact '{customer}'."));
        var lines = new List<DocumentLineInput>();
        foreach (var (number, quantity, discount) in items)
        {
            await AddAsync(lines, typeId, input, number, quantity, discount, ct);
        }

        return await documents.CreateAsync(typeId, input with { Lines = lines }, ct);
    }

    /// <summary>A new document for <paramref name="customer"/> with the module's defaults; null when the demo made no such contact.</summary>
    private async Task<DocumentInput?> StartAsync(DemoContext context, string typeId, string customer, string text, DateOnly date, CancellationToken ct)
    {
        if (context.FindAppId("contacts." + customer) is not { } contact)
        {
            return null;
        }

        var input = await editor.NewAsync(typeId, defaults.For(typeId), ct) with { DocumentDate = date, Subject = T(text) };
        return await editor.ApplyContactAsync(typeId, input, contact, ct: ct);
    }

    /// <summary>A line of an item of the demo, with its price; an item the demo did not make is left out.</summary>
    private async Task AddAsync(List<DocumentLineInput> lines, string typeId, DocumentInput input, string number, decimal quantity, decimal discount, CancellationToken ct)
    {
        if ((await items.SearchAsync(number, 5, ct: ct)).FirstOrDefault(i => i.Number == number) is { } item)
        {
            lines.Add(await editor.ResolveLineAsync(typeId, input, item.AppId, quantity, ct: ct) with { DiscountPercent = discount });
        }
    }

    private async Task<DocumentDto> SendAsync(DocumentDto quote, CancellationToken ct) => await documents.TransitionAsync(quote.Id, QuoteActions.Send, quote.Revision, ct: ct);

    private async Task<DocumentDto> WithDeliveryAsync(DocumentDto order, DateOnly day, CancellationToken ct) =>
        await documents.UpdateAsync(order.Id, DocumentInputs.From(order) with { Fields = Delivery(day) }, order.Revision, ct);

    private static Dictionary<string, JsonElement> Delivery(DateOnly day) =>
        new(StringComparer.Ordinal) { [SalesDocuments.DeliveryDate] = JsonSerializer.SerializeToElement(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) };

    private string T(string key) => Text.In(host.Actor.Language, "sales.Demo." + key);
}
