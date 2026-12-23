using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Stock;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Stock;

/// <summary>
/// Orders delivered in parts and too much, taken back, completed, opened again and cancelled, in an order nobody thought of but the same in every run
/// (W-02). The events of it arrive late, twice and the wrong way round. Whatever happened: what is there is what was there less what went out, and what is
/// held is what open orders still get.
/// </summary>
[Collection(StockCollection.Name)]
public sealed class StockShuffleTests(StockFactory app)
{
    private const decimal Start = 1000m;

    private static readonly string[] Told = [SalesEvents.OrderConfirmed, SalesEvents.OrderCompleted, SalesEvents.OrderCancelled, SalesEvents.DeliveryIssued, SalesEvents.DeliveryCancelled];

    [DatabaseFact]
    public async Task Whatever_is_delivered_and_taken_back_the_stock_and_the_orders_say_the_same()
    {
        // delivery notes take the goods out, completed orders do, and the setting changes in between
        await ShuffleAsync(1, StockModule.IssueOnDelivery, switches: false);
        await ShuffleAsync(2, StockModule.IssueOnOrder, switches: false);
        await ShuffleAsync(3, StockModule.IssueOnDelivery, switches: true);
        await ShuffleAsync(4, StockModule.IssueOnOrder, switches: true);
    }

    private async Task ShuffleAsync(int seed, string issueOn, bool switches)
    {
        var random = new Random(seed);
        var (company, admin) = await app.CompanyAsync("Durcheinander");
        await app.AllowOverAsync(company.Id);
        await app.SetAsync(company.Id, (StockModule.IssueOn, issueOn));
        ItemDto[] items = [await app.ItemAsync(admin), await app.ItemAsync(admin, "Kabel")];
        foreach (var item in items)
        {
            await app.BookAsync(admin, item.Id, Start);
        }

        List<Order> orders = [];
        for (var step = 0; step < 28; step++)
        {
            var open = orders.Where(o => o.End is null).ToList();
            if (open.Count < 2 && orders.Count < 5)
            {
                // the first item stands on two lines
                orders.Add(new Order(await app.ActAsync(admin, await app.OrderAsync(admin, (items[0], 5m), (items[0], 4m), (items[1], 3m)), OrderActions.Confirm), [5m, 4m, 3m]));
                continue;
            }

            var order = orders[random.Next(orders.Count)];
            switch (random.Next(switches ? 11 : 10))
            {
                case <= 3 when order.End is null:
                    decimal[] parts = [random.Next(0, 5), random.Next(0, 4), random.Next(0, 3)];
                    if (parts.Any(p => p != 0m))
                    {
                        order.Deliveries.Add(((await app.ShipAsync(admin, order.Document, parts)).Id, parts));
                    }

                    break;
                case 4 or 5 when order.Deliveries.Count > 0:
                    await TakeBackAsync(order, random.Next(order.Deliveries.Count));
                    break;
                case 6 when order.End is null && (!order.IsMixed || issueOn == StockModule.IssueOnOrder):
                    await EndAsync(order, OrderActions.Complete);
                    break;
                case 7 when order.End is null && order.Deliveries.Count == 0:
                    await EndAsync(order, OrderActions.Cancel);
                    break;
                case 8 or 9:
                    // any event of all that happened, out of turn or once more
                    var events = await EventsAsync(company);
                    var told = events[random.Next(events.Count)];
                    await (told.Type is SalesEvents.DeliveryIssued or SalesEvents.DeliveryCancelled ? app.DeliverGoodsAsync(company, told) : app.DeliverAsync(company, told));
                    break;
                case 10:
                    // the setting counts at the moment an event arrives: what was completed has to be told before
                    await app.DispatchAsync();
                    issueOn = issueOn == StockModule.IssueOnOrder ? StockModule.IssueOnDelivery : StockModule.IssueOnOrder;
                    await app.SetAsync(company.Id, (StockModule.IssueOn, issueOn));
                    open.ForEach(o => o.IsMixed = true);
                    break;
            }

            if (random.Next(3) == 0)
            {
                await SettleAsync($"seed {seed}, step {step}");
            }
        }

        // every order comes to its end: taken back whole and cancelled, or completed with everything that is still missing
        issueOn = StockModule.IssueOnOrder;
        await app.DispatchAsync();
        await app.SetAsync(company.Id, (StockModule.IssueOn, issueOn));
        foreach (var order in orders.Where(o => o.End is null))
        {
            var cancelled = random.Next(2) == 0;
            while (cancelled && order.Deliveries.Count > 0)
            {
                await TakeBackAsync(order, 0);
            }

            await EndAsync(order, cancelled ? OrderActions.Cancel : OrderActions.Complete);
        }

        await SettleAsync($"seed {seed}, end");
        Assert.Equal(0, await app.DbAsync(company.Id, db => db.StockReservation.CountAsync()));
        Assert.Contains(orders, o => o.End == OrderActions.Complete);
        Assert.Contains(orders, o => o.End == OrderActions.Cancel);

        async Task TakeBackAsync(Order order, int which)
        {
            await app.TakeBackAsync(admin, order.Deliveries[which].Id);
            order.Deliveries.RemoveAt(which);
            if (order.End is not null)
            {
                // open again: what the completed order took itself stays out until the order comes to its end once more
                order.IsMixed = order.TookItself || issueOn == StockModule.IssueOnOrder;
                (order.End, order.TookItself) = (null, false);
            }
        }

        async Task EndAsync(Order order, string action)
        {
            await app.ActAsync(admin, await app.NowAsync(admin, order.Document.Id), action, action == OrderActions.Cancel ? "Weg" : null);
            (order.End, order.TookItself, order.IsMixed) = (action, action == OrderActions.Complete && issueOn == StockModule.IssueOnOrder, false);
        }

        async Task SettleAsync(string when)
        {
            await app.DispatchAsync();
            var ended = orders.Where(o => o.End is not null).Select(o => o.Document.Id).ToList();
            Assert.True(await app.DbAsync(company.Id, db => db.StockReservation.CountAsync(r => ended.Contains(r.OrderId))) == 0, when + ": an order that is through holds something");
            if (orders.Any(o => o.IsMixed))
            {
                return;
            }

            for (var i = 0; i < items.Length; i++)
            {
                int[] lines = i == 0 ? [0, 1] : [2];
                var level = await app.LevelAsync(admin, items[i].Id);
                Assert.True(
                    (Start - orders.Sum(o => lines.Sum(o.Out(issueOn))), orders.Sum(o => lines.Sum(o.Held(issueOn)))) == (level.OnHand, level.Reserved),
                    $"{when}, {items[i].Name}: {level.OnHand} there and {level.Reserved} held, but {string.Join("; ", orders.Select(o => o.Tell(issueOn)))}");
            }
        }
    }

    private Task<List<EventEnvelope>> EventsAsync(TestCompany company) => app.AsAsync(TestActors.Admin(company.Id), async sp =>
        (await sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && Told.Contains(m.Type)).OrderBy(m => m.Id).ToListAsync())
        .Select(m => EventDispatcher.ToEnvelope(m, ModuleIds.Sales, company.AppId, null)).ToList());

    /// <summary>An order with what happened to it.</summary>
    private sealed class Order(DocumentDto document, decimal[] ordered)
    {
        public DocumentDto Document { get; } = document;

        /// <summary>The delivery notes that stand, with what each took of every line.</summary>
        public List<(Guid Id, decimal[] Parts)> Deliveries { get; } = [];

        /// <summary>The action that ended it; null while it is open.</summary>
        public string? End { get; set; }

        /// <summary>It was completed while completed orders take the goods out.</summary>
        public bool TookItself { get; set; }

        /// <summary>Open, and partly under the one setting, partly under the other: what is out is only certain again at its end.</summary>
        public bool IsMixed { get; set; }

        /// <summary>What is out of a line: what was delivered; with completed orders what they came to, and nothing before.</summary>
        public Func<int, decimal> Out(string issueOn) => line =>
            End == OrderActions.Cancel ? 0m
            : TookItself ? Math.Max(ordered[line], Delivered(line))
            : End is null && issueOn == StockModule.IssueOnOrder ? 0m
            : Delivered(line);

        /// <summary>What an open order still holds of a line: what is not delivered; with completed orders all of it.</summary>
        public Func<int, decimal> Held(string issueOn) => line =>
            End is not null ? 0m : issueOn == StockModule.IssueOnOrder ? ordered[line] : Math.Max(0m, ordered[line] - Delivered(line));

        public string Tell(string issueOn) =>
            $"{End ?? "open"} {string.Join('/', ordered.Select((o, i) => $"{Delivered(i)} of {o}"))}, out {string.Join('/', ordered.Select((_, i) => Out(issueOn)(i)))}";

        private decimal Delivered(int line) => Deliveries.Sum(d => d.Parts[line]);
    }
}
