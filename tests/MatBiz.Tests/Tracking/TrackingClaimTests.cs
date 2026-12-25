using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Stock;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Sales.DeliveryKit;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>
/// What an issued delivery note names while its goods still lie in the stock (E-02): they leave with the completed order (<c>stock.issueOn</c>), or nothing books them out at all
/// (<c>stock.bookSales</c> off). No other document may take it, and nothing is taken for ever.
/// </summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingClaimTests(TrackingFactory app)
{
    [DatabaseFact]
    public async Task What_an_issued_note_names_is_taken_until_the_note_is_cancelled()
    {
        var (_, admin) = await OnOrderAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 2m, Serials("A", "B"));
        await app.ReceiveAsync(admin, batch, 8m, Batches(("X", 5m, null), ("Y", 3m, null)));
        var first = await app.IssueAsync(admin, await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (serial, 1m), (batch, 4m))).Id, Serials("A"), Batch("X")));
        await app.AgreesAsync(admin, serial);
        Assert.Equal(SerialStatus.InStock, (await app.SerialAsync(admin, serial, "A")).Status);

        // the proposal and the form pass it by
        Assert.Equal(["B"], (await app.AssignmentsAsync(admin, a => a.SuggestAsync(serial.Id, null, 2m))).Serials);
        Assert.Equal([("X", 1m), ("Y", 2m)], (await app.AssignmentsAsync(admin, a => a.SuggestAsync(batch.Id, null, 3m))).Batches.Select(p => (p.Number, p.Quantity)));

        // so does issuing: each line for itself, and all lines of a batch together
        var draft = await app.PackedAsync(admin, null, (serial, 1m), (batch, 1m), (batch, 1m));
        var twice = await RefusedAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("A"), Batch("X"), Batch("X")));
        Assert.Equal("tracking_not_in_stock tracking_not_in_stock", string.Join(' ', twice.Select(p => p.Code)));
        Assert.Contains(twice, p => p.Text == $"A steht schon auf dem Lieferschein {first.Number}.");
        Assert.Contains(twice, p => p.Text == "Von Charge X sind nur 1 da.");
        var alone = await RefusedAsync(admin, await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (batch, 2m))).Id, Batch("X")));
        Assert.Equal("tracking_not_in_stock", Assert.Single(alone).Code);

        // the note is cancelled: everything is free again
        await app.TakeBackAsync(admin, first.Id);
        await app.DispatchAsync();
        Assert.Equal(0, await ClaimsAsync(admin));
        Assert.Equal(["A", "B"], (await app.AssignmentsAsync(admin, a => a.SuggestAsync(serial.Id, null, 2m))).Serials);
        await app.IssueAsync(admin, await app.NowAsync(admin, draft.Id));
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
    }

    [DatabaseFact]
    public async Task What_leaves_with_the_order_is_no_longer_claimed()
    {
        var (company, admin) = await OnOrderAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 3m, Serials("A", "B", "C"));
        await app.ReceiveAsync(admin, batch, 9m, Batch("X"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (serial, 2m), (batch, 5m));
        await IssuedAsync(admin, order, [1m, 2m], Serials("A"), Batch("X"));
        var second = await IssuedAsync(admin, order, [1m, 3m], Serials("B"), Batch("X"));

        // a note of another customer waits on
        await IssuedAsync(admin, await app.OrderAsync(admin, await app.CustomerAsync(admin, "Beta"), (serial, 1m), (batch, 4m)), [1m, 4m], Serials("C"), Batch("X"));
        Assert.Equal(6, await ClaimsAsync(admin));
        await CompleteAsync(admin, order);
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Empty(await app.OpenAsync(admin, serial));
        Assert.Equal(["C", "X"], await app.DbAsync(admin, db => db.TrackingClaim.OrderBy(c => c.Number).Select(c => c.Number).ToListAsync()));
        Assert.Equal(0m, (await app.AssignmentsAsync(admin, a => a.SuggestAsync(batch.Id, null, 4m))).Batches.Sum(p => p.Quantity));

        // the event of the note comes late, or once more: nothing is claimed twice
        await FollowAsync(company, second.Id);
        Assert.Equal(2, await ClaimsAsync(admin));
    }

    [DatabaseFact]
    public async Task With_the_delivery_note_itself_a_claim_ends_with_its_movement()
    {
        var (company, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 2m, Serials("A", "B"));
        var delivery = await app.IssueAsync(admin, await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 1m))).Id, Serials("A")));

        // whichever comes first, the note or its movement
        await FollowAsync(company, delivery.Id);
        Assert.Equal(1, await ClaimsAsync(admin));
        await app.AgreesAsync(admin, item);
        Assert.Equal(0, await ClaimsAsync(admin));
        await FollowAsync(company, delivery.Id);
        Assert.Equal(0, await ClaimsAsync(admin));

        // the movement cannot have the number (it lies elsewhere): the note claims it until somebody says what left
        await app.ReceiveAsync(admin, item, 1m, Serials("C"));
        await app.TransferAsync(admin, item, 1m, main, north);
        await app.DispatchAsync();
        var half = Assert.Single(await app.OpenAsync(admin, item));
        await app.AssignmentsAsync(admin, a => a.AssignAsync(half.MovementId, new AssignmentInput { Serials = ["C"] }));
        await app.ShipAsync(admin, item, 1m, Serials("C"));
        await app.AgreesAsync(admin, item);
        Assert.Equal(1, await ClaimsAsync(admin));
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal(["B"], (await app.AssignmentsAsync(admin, a => a.SuggestForAsync(open))).Serials);
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Serials = ["B"] }));
        Assert.Equal(0, await ClaimsAsync(admin));
        await app.AgreesAsync(admin, item);
    }

    [DatabaseFact]
    public async Task While_orders_book_nothing_a_booking_by_hand_ends_the_claim()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.BookSales, "false", ModuleIds.Stock);
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 2m, Serials("A", "B"));
        await app.ReceiveAsync(admin, batch, 5m, Batch("X"));
        await app.ShipAsync(admin, serial, 1m, Serials("A"));
        await app.ShipAsync(admin, batch, 5m, Batch("X"));
        Assert.Equal(2, await ClaimsAsync(admin));
        var second = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (serial, 1m))).Id, Serials("A"));
        Assert.Equal("tracking_not_in_stock", Assert.Single(await RefusedAsync(admin, second)).Code);

        // that is how the goods leave here: nobody is asked for another number
        await app.BookAsync(admin, serial, -1m, Serials("A"));
        await app.BookAsync(admin, batch, -2m, Batch("X"));
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Equal(3m, await app.DbAsync(admin, db => db.TrackingClaim.Select(c => c.Quantity).SingleAsync()));
        await app.BookAsync(admin, batch, -3m, Batch("X"));
        await app.AgreesAsync(admin, batch);
        Assert.Equal(0, await ClaimsAsync(admin));
    }

    [DatabaseFact]
    public async Task What_a_stocktake_takes_ends_no_claim_of_goods_that_leave_with_the_order()
    {
        var (company, admin) = await OnOrderAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("X"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 5m));
        await IssuedAsync(admin, order, [5m], Batch("X"));
        await app.BookAsync(admin, item, -2m, Batch("X"));
        await app.AgreesAsync(admin, item);
        Assert.Equal(3m, Assert.Single((await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 9m))).Batches).Quantity);

        // orders book nothing from now on: by hand it is, and that ends the claim
        await app.SetAsync(company.Id, StockModule.BookSales, "false", ModuleIds.Stock);
        await app.BookAsync(admin, item, -5m, Batch("X"));
        await app.AgreesAsync(admin, item);
        Assert.Equal(0, await ClaimsAsync(admin));
    }

    [DatabaseFact]
    public async Task A_claim_ends_with_the_kind_of_numbers_and_is_looked_through_when_the_module_comes_back()
    {
        var (_, admin) = await OnOrderAsync();
        var (item, other) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, item, 1m, Serials("A"));
        await app.ReceiveAsync(admin, other, 5m, Batch("X"));
        var delivery = await app.ShipAsync(admin, item, 1m, Serials("A"));
        await app.ShipAsync(admin, other, 2m, Batch("X"));
        Assert.Equal(2, await ClaimsAsync(admin));

        // a batch that gets another name is the same batch
        var batch = await app.BatchAsync(admin, other, "X");
        await app.BatchesAsync(admin, b => b.SaveAsync(new BatchInput { Number = "X-NEU" }, batch.Id));
        Assert.Equal(3m, Assert.Single((await app.AssignmentsAsync(admin, a => a.SuggestAsync(other.Id, null, 5m))).Batches).Quantity);

        // cancelled while the module was off: its event is gone, the claim goes with the module coming back
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        Assert.Equal(2, await ClaimsAsync(admin));
        await app.EnableAsync(admin);
        Assert.Equal(1, await ClaimsAsync(admin));

        // and the last one goes with the numbers
        await app.BookAsync(admin, other, -5m, Batch("X-NEU"));
        await app.DispatchAsync();
        Assert.Equal(1, await ClaimsAsync(admin));
        await app.SetupAsync(admin, other.Id, new TrackingSetupInput(TrackingMode.None));
        Assert.Equal(0, await ClaimsAsync(admin));
    }

    [DatabaseFact]
    public async Task After_the_order_is_completed_a_cancelled_note_can_be_written_anew()
    {
        var (_, admin) = await OnOrderAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 2m, Serials("A", "B"));
        await app.ReceiveAsync(admin, batch, 6m, Batch("X"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (serial, 2m), (batch, 6m));
        await IssuedAsync(admin, order, [1m, 2m], Serials("B"), Batch("X"));
        var wrong = await IssuedAsync(admin, order, [1m, 4m], Serials("A"), Batch("X"));
        await CompleteAsync(admin, order);
        await app.AgreesAsync(admin, serial);
        await app.TakeBackAsync(admin, wrong.Id);
        await app.AgreesAsync(admin, serial);
        Assert.Equal(SerialStatus.Out, (await app.SerialAsync(admin, serial, "A")).Status);

        // the new note takes what stands ready for it, and no more: B is on the first one, and so are two of X
        var draft = await app.NowAsync(admin, (await app.PackAsync(admin, await app.NowAsync(admin, order.Id))).Id);
        Assert.Equal((1m, 4m), (draft.Lines[0].Quantity, draft.Lines[1].Quantity));
        Assert.Contains("tracking_not_in_stock", (await RefusedAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("B"), Batch("X")))).Select(p => p.Code));
        var fields = await FieldsAsync(admin, SalesDocuments.Delivery, draft.Id, serial.Id, 1m);
        Assert.EndsWith(": A", fields["serials"].Hint, StringComparison.Ordinal);
        Assert.Equal("X", (await FieldsAsync(admin, SalesDocuments.Delivery, draft.Id, batch.Id, 4m))["batch1"].Value);
        await app.IssueAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("A"), Batch("X")));
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Empty(await app.OpenAsync(admin, serial));
        Assert.Equal((SerialStatus.Out, 0m), ((await app.SerialAsync(admin, serial, "A")).Status, (await app.BatchAsync(admin, batch, "X")).OnHand));
        Assert.Equal(0, await ClaimsAsync(admin));

        // for the note of another order it is gone
        var other = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (serial, 1m))).Id, Serials("A"));
        Assert.Equal("tracking_not_in_stock", Assert.Single(await RefusedAsync(admin, other)).Code);
    }

    [DatabaseFact]
    public async Task Goods_that_were_delivered_but_not_booked_yet_are_in_the_recall_list()
    {
        var (_, admin) = await OnOrderAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 5m, Batch("RC-1"));
        var delivery = await app.ShipAsync(admin, item, 2m, Batch("RC-1"), await app.CustomerAsync(admin, "Delta"));
        var batch = await app.BatchAsync(admin, item, "RC-1");
        var file = (await app.TraceAsync(admin, t => t.RecipientsCsvAsync(batch.Id)))!.Value;
        var row = Assert.Single(Encoding.UTF8.GetString(file.Content).Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1));
        Assert.Contains("Delta", row, StringComparison.Ordinal);
        Assert.Contains(delivery.Number!, row, StringComparison.Ordinal);
        Assert.Contains("noch offen", row, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>A company whose goods leave with the completed order.</summary>
    private async Task<(TestCompany Company, BizActor Admin)> OnOrderAsync()
    {
        var made = await app.CompanyAsync();
        await app.SetAsync(made.Company.Id, StockModule.IssueOn, StockModule.IssueOnOrder, ModuleIds.Stock);
        return made;
    }

    private async Task<DocumentDto> IssuedAsync(BizActor actor, DocumentDto order, decimal[] quantities, params JsonElement?[] numbers)
    {
        var draft = await app.PackAsync(actor, order, quantities);
        var issued = await app.IssueAsync(actor, await app.NumberedAsync(actor, draft.Id, numbers));
        await app.DispatchAsync();
        return issued;
    }

    private async Task CompleteAsync(BizActor actor, DocumentDto order)
    {
        var now = await app.NowAsync(actor, order.Id);
        await app.DocsAsync(actor, d => d.TransitionAsync(order.Id, OrderActions.Complete, now.Revision));
        await app.DispatchAsync();
    }

    private async Task<IReadOnlyList<DocumentProblemDto>> RefusedAsync(BizActor actor, DocumentDto draft) =>
        (await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(actor, draft))).Problems;

    private Task<int> ClaimsAsync(BizActor actor) => app.DbAsync(actor, db => db.TrackingClaim.CountAsync());

    private Task FollowAsync(TestCompany company, Guid delivery) => app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<LineClaims>().FollowAsync(delivery, CancellationToken.None));

    private async Task<Dictionary<string, LineFieldDto>> FieldsAsync(BizActor actor, string type, Guid document, Guid item, decimal quantity) =>
        (await app.FieldsAsync(actor, new LineContext(type, document, Guid.NewGuid(), item, quantity))).ToDictionary(f => f.Key, StringComparer.Ordinal);
}
