using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Pos.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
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
        await app.SwitchAsync(admin, ModuleIds.Stock, false);
        Assert.False((await app.SellAsync(admin, till, item, 11.90m)).StockPending);
        await app.SwitchAsync(admin, ModuleIds.Stock, true);
        await CatchUpAsync(admin);
        Assert.Equal(0m, await app.OnHandAsync(admin, item));

        // a stop between the sale and the booking: the row says that its goods wait
        await app.PutInAsync(admin, item, 5m);
        var sale = await app.SellAsync(admin, till, item, 11.90m);
        await app.ExecuteAsync(admin, "pos.\"Sale\"", "\"Goods\" = 'Pending'", $"\"AppId\" = '{sale.Id}'");
        await CatchUpAsync(admin);
        Assert.Equal((4m, false), (await app.OnHandAsync(admin, item), (await app.SalesAsync(admin, s => s.FindAsync(sale.Id)))!.StockPending));
    }

    [DatabaseFact]
    public async Task The_location_of_the_till_gives_and_takes_back()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        await app.PutInAsync(admin, item, 5m);
        var shop = await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = "LADEN", Name = "Laden" }));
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
        await app.DispatchAsync();
        var serial = Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync("SN-A", item.Id)));
        Assert.NotEqual(Contracts.Tracking.SerialStatus.InStock, serial.Status);
    }

    [DatabaseFact]
    public async Task Goods_of_a_closed_location_come_back_to_the_till_and_can_be_sold_again()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.SerialItemAsync(admin, 499m, "SN-Z");
        var plain = await app.ItemAsync(admin, "Kabel", 11.90m, counted: true);
        var fair = await LocationAsync(admin, "MESSE");
        var shop = await LocationAsync(admin, "LADEN");
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = 1m, LocationId = fair.Id, Extensions = Serials("SN-F") }));
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = plain.Id, Quantity = 1m, LocationId = fair.Id }));
        await MoveAsync(admin, till, fair.Id);
        PosSaleInput piece = Basket(till, [Line(item) with { Extensions = Serials("SN-F") }], Cash(499m));
        var sale = await app.SalesAsync(admin, s => s.CompleteAsync(piece, NewKey()));

        // the other one is sold as well, but its goods still wait when the location closes
        app.Stopped[admin.CompanyId!.Value] = true;
        var late = await app.SellAsync(admin, till, plain, 11.90m);
        Assert.True(late.StockPending);
        await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = plain.Id, Quantity = -1m, LocationId = fair.Id }));
        await MoveAsync(admin, till, shop.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Id = fair.Id, Code = fair.Code, Name = fair.Name, IsActive = false }));
        app.Stopped.Clear();
        await CatchUpAsync(admin);
        Assert.False((await app.SalesAsync(admin, s => s.FindAsync(late.Id)))!.StockPending);
        Assert.Equal(-1m, await AtAsync(admin, plain.Id, shop.Id));

        // taken back: into the shop, where the till stands now, and from there it is sold again
        Assert.False((await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")))).StockPending);
        Assert.Equal(1m, await AtAsync(admin, item.Id, shop.Id));
        Assert.False((await app.SalesAsync(admin, s => s.CompleteAsync(piece, NewKey()))).StockPending);
        Assert.Equal((0m, 1m), (await AtAsync(admin, item.Id, shop.Id), await app.OnHandAsync(admin, item)));
    }

    [DatabaseFact]
    public async Task A_piece_whose_goods_still_wait_can_be_taken_back()
    {
        var (admin, till, _) = await app.OpenAsync(stock: true);
        var item = await app.SerialItemAsync(admin, 499m, "SN-A");
        var basket = Basket(till, [Line(item) with { Extensions = Serials("SN-A") }], Cash(499m));
        app.Stopped[admin.CompanyId!.Value] = true;
        var key = NewKey();
        var sale = await app.SalesAsync(admin, s => s.CompleteAsync(basket, key));
        Assert.True(sale.StockPending);
        Assert.Equal("busy", await CodeAsync(() => app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")))));

        app.Stopped.Clear();
        Assert.False((await app.SalesAsync(admin, s => s.CancelAsync(sale.Id, new PosCancelInput("Defekt")))).StockPending);
        Assert.Equal(1m, await app.OnHandAsync(admin, item));

        // the same words again, as after an answer that got lost: they catch up as well
        app.Stopped[admin.CompanyId!.Value] = true;
        key = NewKey();
        Assert.True((await app.SalesAsync(admin, s => s.CompleteAsync(basket, key))).StockPending);
        app.Stopped.Clear();
        Assert.False((await app.SalesAsync(admin, s => s.CompleteAsync(basket, key))).StockPending);
        Assert.Equal(0m, await app.OnHandAsync(admin, item));
    }

    private Task<LocationDto> LocationAsync(Kernel.Hosting.BizActor admin, string code) =>
        app.AsAsync(admin, sp => sp.GetRequiredService<LocationService>().SaveAsync(new LocationInput { Code = code, Name = code }));

    private Task MoveAsync(Kernel.Hosting.BizActor admin, PosRegisterDto till, Guid location) =>
        app.RegistersAsync(admin, r => r.SaveAsync(new PosRegisterInput { Id = till.Id, Name = till.Name, Code = till.Code, LocationId = location }));

    private Task CatchUpAsync(Kernel.Hosting.BizActor admin) => app.AsAsync(admin, sp => sp.GetRequiredService<PosStock>().CatchUpAsync());

    private async Task<decimal> AtAsync(Kernel.Hosting.BizActor admin, Guid item, Guid location) =>
        (await app.AsAsync(admin, sp => sp.GetRequiredService<StockService>().LevelAsync(item)))!.Locations.Single(l => l.LocationId == location).OnHand;
}
