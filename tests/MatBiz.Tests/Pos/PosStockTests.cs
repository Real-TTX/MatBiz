using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Pos.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;
using static MatBiz.Tests.Pos.PosFactory;

namespace MatBiz.Tests.Pos;

/// <summary>The goods of a sale: out exactly once, back exactly once, from the location of the till; and no booking while the stock is off.</summary>
[Collection(PosCollection.Name)]
public sealed class PosStockTests(PosFactory app)
{
    [DatabaseFact]
    public async Task Goods_leave_once_and_come_back_once()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        await app.PutInAsync(admin, item, 5m);
        var sale = await app.SellAsync(admin, till, item, 23.80m, 2m);
        Assert.Equal((3m, false), (await app.OnHandAsync(admin, item), sale.StockPending));

        // whoever asks again books nothing more
        await CatchUpAsync(admin);
        Assert.Equal(3m, await app.OnHandAsync(admin, item));
        for (var i = 0; i < 2; i++)
        {
            await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")));
        }

        await CatchUpAsync(admin);
        Assert.Equal(5m, await app.OnHandAsync(admin, item));
        Assert.Equal(3, await app.CountAsync(admin, "stock.\"StockMovement\""));
    }

    [DatabaseFact]
    public async Task Without_the_stock_a_sale_books_nothing_and_what_waited_is_booked_later()
    {
        var (admin, till, _) = await app.OpenAsync();
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        Assert.False((await app.SellAsync(admin, till, item, 11.90m)).StockPending);
        await app.SwitchAsync(admin, ModuleIds.Stock, true);
        await CatchUpAsync(admin);
        Assert.Equal(0m, await app.OnHandAsync(admin, item));

        // a stop between the sale and the booking: the row says that its goods wait
        await app.PutInAsync(admin, item, 5m);
        var sale = await app.SellAsync(admin, till, item, 11.90m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<Kernel.Data.KernelDbContext>().Database.ExecuteSqlRawAsync(
            $"UPDATE pos.\"Sale\" SET \"Goods\" = 'Pending' WHERE \"AppId\" = '{sale.Id}'"));
        await CatchUpAsync(admin);
        Assert.Equal((4m, false), (await app.OnHandAsync(admin, item), (await app.SalesAsync(admin, s => s.FindAsync(sale.Id)))!.StockPending));
    }

    [DatabaseFact]
    public async Task The_location_of_the_till_gives_and_takes_back()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var shop = await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = "LADEN", Name = "Laden" }));
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        await app.PutInAsync(admin, item, 5m);
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = 5m, LocationId = shop.Id }));
        await app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Id = till.Id, Name = till.Name, Code = till.Code, LocationId = shop.Id }));
        var sale = await app.SellAsync(admin, till, item, 11.90m);
        Assert.Equal(4m, await AtAsync(admin, item.Id, shop.Id));

        // the till moves: what is taken back goes where it came from
        await app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Id = till.Id, Name = till.Name, Code = till.Code }));
        await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")));
        Assert.Equal((5m, 10m), (await AtAsync(admin, item.Id, shop.Id), await app.OnHandAsync(admin, item)));
    }

    [DatabaseFact]
    public async Task A_serial_number_is_asked_for_and_sold_once()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.SerialItemAsync(admin, 499m, "SN-A", "SN-B");
        var bare = Basket(till, [Line(item)], Cash(500m));
        var quote = await app.SalesAsync(admin, s => s.QuoteAsync(bare));
        Assert.False(quote.CanPay);
        Assert.Contains(quote.Lines[0].Fields, f => f.Field.Required);

        // never without, never one that is not there
        Assert.NotNull(await CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(bare, NewKey()))));
        PosSaleInput With(string number) => Basket(till, [Line(item) with { Extensions = Serials(number) }], Cash(500m));
        Assert.NotNull(await CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(With("SN-X"), NewKey()))));

        // two customers want the same piece: one gets it
        var codes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CodeAsync(() => app.SalesAsync(admin, s => s.CompleteAsync(With("SN-A"), NewKey())))));
        Assert.Single(codes, c => c is null);
        Assert.Equal((1L, 1m), (await app.CountAsync(admin, "pos.\"Sale\""), await app.OnHandAsync(admin, item)));
        Assert.Equal("KB-2026-000002", (await app.SalesAsync(admin, s => s.CompleteAsync(With("SN-B"), NewKey()))).Number);

        // taken back it is there again
        var first = (await app.SalesAsync(admin, s => s.ListAsync(Contracts.Lists.ListRequest.Default))).Items.Single(s => s.Number.EndsWith("01", StringComparison.Ordinal));
        await app.SalesAsync(admin, s => s.CancelAsync(first.Id, new PosCancelInput("Defekt")));
        await app.SalesAsync(admin, s => s.CompleteAsync(With("SN-A"), NewKey()));
        var serial = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync("SN-A", item.Id)));
        Assert.NotEqual(Contracts.Tracking.SerialStatus.InStock, serial.Status);
    }

    private Task CatchUpAsync(Kernel.Hosting.BizActor admin) => app.AsAsync(admin, sp => sp.GetRequiredService<PosStock>().CatchUpAsync());

    private async Task<decimal> AtAsync(Kernel.Hosting.BizActor admin, Guid item, Guid location) =>
        (await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().LevelAsync(item)))!.Locations.Single(l => l.LocationId == location).OnHand;
}
