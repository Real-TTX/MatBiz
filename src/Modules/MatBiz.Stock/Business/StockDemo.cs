using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Texts;

namespace MatBiz.Stock.Business;

/// <summary>
/// The demo data of the module for „Klangwerk HiFi GmbH": the three locations of the mockup, stocks of the demo items with their reorder levels (three
/// items low, one of them short for a confirmed order), a transfer and a posted stocktake, and what the confirmed demo orders hold. It writes only into a
/// company without a receipt.
/// </summary>
internal sealed class StockDemo(StockService stock, LocationService locations, StocktakeService stocktakes, OrderStock orders, IItemReader items) : IDemoData
{
    /// <summary>After the orders (200): what they hold stands there at once.</summary>
    public int Order => 250;

    public string Key => "stock";

    public async Task SeedAsync(DemoContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        // receipts, not any movement: a running app books what the demo orders took out while this seeder is still on its way
        var receipts = ListRequest.Default with { Filters = new Dictionary<string, string> { [StockLists.KindFilter] = nameof(StockMovementKind.Receipt) } };
        if ((await stock.MovementsAsync(receipts, ct: ct)).Matching > 0)
        {
            return;
        }

        var names = DemoContext.Klangwerk.Locations;
        var main = await LocationAsync(LocationService.FirstCode, names[0], $"{DemoContext.Klangwerk.Street}, {DemoContext.Klangwerk.PostalCode} {DemoContext.Klangwerk.City}", ct);
        var outside = await LocationAsync("AL", names[1], null, ct);
        var workshop = await LocationAsync("WS", names[2], null, ct);

        async Task<Guid?> ItemAsync(string number) => (await items.SearchAsync(number, 1, ItemKind.Goods, ct)).FirstOrDefault(i => i.Number == number)?.AppId;
        async Task ReceiptAsync(string number, Guid location, decimal quantity, decimal cost, int daysAgo)
        {
            if (await ItemAsync(number) is { } item)
            {
                await stock.BookAsync(
                    new BookingInput
                    {
                        ItemId = item,
                        LocationId = location,
                        Quantity = quantity,
                        UnitCost = cost,
                        MovementDate = context.Today.AddDays(-daysAgo),
                        Note = Text.In("de", "stock.Demo.Opening"),
                    },
                    ct);
            }
        }

        await ReceiptAsync("A-00142", main, 30m, 52.00m, 60);
        await ReceiptAsync("A-00142", outside, 18m, 50.50m, 52);
        await ReceiptAsync("A-00063", main, 2m, 455.00m, 58);
        await ReceiptAsync("A-00214", main, 3m, 31.00m, 55);
        await ReceiptAsync("A-00045", main, 8m, 860.00m, 50);
        await ReceiptAsync("A-00118", main, 5m, 280.00m, 45);

        // the variants of the holder lie in the workshop
        if (context.FindAppId("items.holder") is { } holder)
        {
            foreach (var variant in await items.VariantsAsync(holder, ct))
            {
                await ReceiptAsync(variant.Number, workshop, 10m, 11.50m, 40);
            }
        }

        async Task LevelAsync(string number, decimal level, decimal target)
        {
            if (await ItemAsync(number) is { } item)
            {
                await stock.SetReorderLevelAsync(item, new ReorderInput { ReorderLevel = level, TargetLevel = target }, ct);
            }
        }

        await LevelAsync("A-00142", 20m, 60m);
        await LevelAsync("A-00063", 3m, 6m);
        await LevelAsync("A-00214", 10m, 20m);
        await LevelAsync("A-00045", 2m, 6m);
        await LevelAsync("A-00118", 6m, 10m);

        if (await ItemAsync("A-00045") is { } turntable)
        {
            await stock.TransferAsync(new TransferInput { ItemId = turntable, FromLocationId = main, ToLocationId = workshop, Quantity = 2m, MovementDate = context.Today.AddDays(-3) }, ct);
        }

        // a stocktake of the workshop: one item one less than the books say
        var count = await stocktakes.StartAsync(new StocktakeStartInput { LocationId = workshop }, ct);
        if (count.Items.Count > 0)
        {
            count = await stocktakes.SetCountsAsync(
                count.Id,
                new StocktakeCountsInput { Counts = [.. count.Items.Select((line, index) => new StocktakeCountInput(line.ItemId, index == count.Items.Count - 1 ? line.Expected - 1m : line.Expected))] },
                ct);
            await stocktakes.PostAsync(count.Id, count.Revision, ct);
        }

        // the events of the demo orders come later; what the confirmed ones hold is there now
        await orders.RebuildAsync(ct);
    }

    /// <summary>
    /// The location <paramref name="code"/> as the demo wants it. The default one may be there already, also since a moment ago: the first order a
    /// running app hears of makes it.
    /// </summary>
    private async Task<Guid> LocationAsync(string code, string name, string? address, CancellationToken ct)
    {
        for (var again = true; ; again = false)
        {
            var known = (await locations.ListAsync(all: true, ct)).FirstOrDefault(l => l.Code == code);
            try
            {
                return (await locations.SaveAsync(new LocationInput { Id = known?.Id, Code = code, Name = name, Address = address }, ct: ct)).Id;
            }
            catch (BizException ex) when (ex.Code == "code_taken" && again)
            {
                // made between the look and the save: the next look finds it
            }
        }
    }
}
