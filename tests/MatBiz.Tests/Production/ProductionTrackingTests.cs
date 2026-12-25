using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Tracking;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Production;

/// <summary>Serial numbers and batches of components and of what is made (E-08 with E-02): asked for, booked with the pieces, and back again.</summary>
[Collection(ProductionCollection.Name)]
public sealed class ProductionTrackingTests(ProductionFactory app)
{
    [DatabaseFact]
    public async Task Serials_and_batches_go_into_the_article_and_come_back()
    {
        var (_, admin) = await app.CompanyAsync(tracking: true);
        var amp = await app.ItemAsync(admin, "Verstaerker", mode: TrackingMode.Serial);
        var board = await app.ItemAsync(admin, "Platine", 3m, 20m, TrackingMode.Serial, Serials("P-1", "P-2", "P-3"));
        var glue = await app.ItemAsync(admin, "Leim", 5m, 2m, TrackingMode.Batch, Batches(("L-1", 3m, null), ("L-2", 2m, null)));
        await app.DispatchAsync();
        await app.BomAsync(admin, amp, (board, 1m), (glue, 1.5m));
        var order = await app.StartedAsync(admin, amp, 2m);

        // the form asks for the numbers of all three
        var form = await app.OrdersAsync(admin, o => o.CompletionAsync(order.Id, null, isFinal: false));
        Assert.Equal((2m, true), (form.Quantity, form.IsFinal));
        Assert.Contains(form.Fields, f => f.ExtensionId == TrackingNames.Numbers);
        Assert.Equal([2m, 3m], form.Parts.Select(p => p.Take));
        Assert.All(form.Parts, p => Assert.Contains(p.Fields, f => f.ExtensionId == TrackingNames.Numbers));

        // without them nothing is reported, and the refusal says of what
        var refused = await RefusedAsync(() => app.CompleteAsync(admin, order));
        Assert.Equal(("tracking_incomplete", true), (refused.Code, refused.Field!.StartsWith("ext." + TrackingNames.Numbers, StringComparison.Ordinal)));
        refused = await RefusedAsync(() => app.CompleteAsync(admin, order, new CompleteInput { Extensions = ProductionFactory.Numbered(Serials("V-1", "V-2")), Components = [ProductionFactory.Part(board, Serials("P-1", "P-9"))] }));
        Assert.Equal("tracking_not_in_stock", refused.Code);
        Assert.StartsWith($"components[{board.Id:D}].ext.", refused.Field, StringComparison.Ordinal);
        Assert.Empty((await app.NowAsync(admin, order)).Outputs);

        var done = await app.CompleteAsync(admin, order, new CompleteInput
        {
            Extensions = ProductionFactory.Numbered(Serials("V-1", "V-2")),
            Components = [ProductionFactory.Part(board, Serials("P-1", "P-3")), ProductionFactory.Part(glue, Batches(("L-1", 2m, null), ("L-2", 1m, null)))],
        });
        await app.DispatchAsync();
        var output = Assert.Single(done.Outputs);
        Assert.Contains("V-1", output.Numbers, StringComparison.Ordinal);
        Assert.Contains("P-3", output.Consumed[0].Numbers, StringComparison.Ordinal);
        Assert.Equal(23m, done.UnitCost);
        Assert.Equal([SerialStatus.InStock, SerialStatus.InStock], [await StatusAsync(amp, "V-1"), await StatusAsync(amp, "V-2")]);
        Assert.Equal(SerialStatus.InStock, await StatusAsync(board, "P-2"));
        Assert.NotEqual(SerialStatus.InStock, await StatusAsync(board, "P-1"));
        await NothingOpenAsync(amp, board, glue);

        // back: exactly these numbers
        await app.OrdersAsync(admin, o => o.ReverseAsync(order.Id, output.Id, "falsch gezaehlt"));
        await app.DispatchAsync();
        Assert.Equal([SerialStatus.InStock, SerialStatus.InStock], [await StatusAsync(board, "P-1"), await StatusAsync(board, "P-3")]);
        Assert.NotEqual(SerialStatus.InStock, await StatusAsync(amp, "V-1"));
        Assert.Equal((0m, 3m, 5m), ((await app.LevelAsync(admin, amp)).OnHand, (await app.LevelAsync(admin, board)).OnHand, (await app.LevelAsync(admin, glue)).OnHand));
        await NothingOpenAsync(amp, board, glue);

        // and the same pieces are made anew, with the same numbers
        await app.CompleteAsync(admin, order, new CompleteInput
        {
            Extensions = ProductionFactory.Numbered(Serials("V-1", "V-2")),
            Components = [ProductionFactory.Part(board, Serials("P-1", "P-2")), ProductionFactory.Part(glue, Batches(("L-1", 3m, null)))],
        });
        await app.DispatchAsync();
        Assert.Equal(SerialStatus.InStock, await StatusAsync(amp, "V-1"));
        await NothingOpenAsync(amp, board, glue);

        async Task<SerialStatus> StatusAsync(ItemDto item, string number) =>
            Assert.Single(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync(number, item.Id))).Status;

        async Task NothingOpenAsync(params ItemDto[] items)
        {
            foreach (var item in items)
            {
                Assert.Empty((await app.AsAsync(admin, sp => sp.GetRequiredService<AssignmentService>().OpenAsync(item.Id))).Items);
            }
        }
    }

    [DatabaseFact]
    public async Task A_part_of_an_order_takes_whole_pieces_of_a_component_with_serial_numbers()
    {
        var (_, admin) = await app.CompanyAsync(tracking: true);
        var made = await app.ItemAsync(admin, "Regal");
        var part = await app.ItemAsync(admin, "Leuchte", 3m, 5m, TrackingMode.Serial, Serials("S-1", "S-2", "S-3"));
        await app.DispatchAsync();
        await app.BomAsync(admin, made, (part, 1.5m));
        var order = await app.StartedAsync(admin, made, 2m);
        var form = await app.OrdersAsync(admin, o => o.CompletionAsync(order.Id, 1m, isFinal: false));
        Assert.Equal(2m, Assert.Single(form.Parts).Take);
        order = await app.CompleteAsync(admin, order, new CompleteInput { Quantity = 1m, IsFinal = false, Components = [ProductionFactory.Part(part, Serials("S-1", "S-2"))] });
        Assert.Equal(1m, (await app.OrdersAsync(admin, o => o.CompletionAsync(order.Id, null, isFinal: true))).Parts[0].Take);
        await app.CompleteAsync(admin, order, new CompleteInput { Components = [ProductionFactory.Part(part, Serials("S-3"))] });
        Assert.Equal(0m, (await app.LevelAsync(admin, part)).OnHand);
    }

    private static async Task<BizException> RefusedAsync(Func<Task> call) => await Assert.ThrowsAsync<BizException>(call);
}
