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
    private static readonly DateOnly Today = new(2026, 6, 15);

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

    // ------------------------------------------------------------------------------------------------------------- what else can happen on the way

    [DatabaseFact]
    public async Task Whoever_names_the_numbers_of_a_loss_ends_no_claim_of_an_order_he_may_not_see()
    {
        var (company, admin) = await OnOrderAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("K"));
        await app.ShipAsync(admin, item, 5m, Batch("K"));
        await app.BookAsync(admin, item, -2m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, item));
        var warehouse = TestActors.Person(company.Id, TrackingRights.Read, TrackingRights.Write);
        await app.AssignmentsAsync(warehouse, a => a.AssignAsync(open.MovementId, new AssignmentInput { Batches = [new AssignmentPart("K", 2m)] }));
        Assert.Equal([("K", 5m)], await NamedAsync(admin));
        await app.AgreesAsync(admin, item);
    }

    [DatabaseFact]
    public async Task An_order_takes_what_its_notes_did_not_take_themselves()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 20m, Batches(("K", 10m, null), ("L", 10m, null)));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 10m));
        await IssuedAsync(admin, order, [5m], Batch("K"));
        await app.SetAsync(company.Id, StockModule.IssueOn, StockModule.IssueOnOrder, ModuleIds.Stock);
        var second = await IssuedAsync(admin, order, [5m], Batch("L"));
        await CompleteAsync(admin, order);
        await app.AgreesAsync(admin, item);
        Assert.Equal((5m, 5m), ((await app.BatchAsync(admin, item, "K")).OnHand, (await app.BatchAsync(admin, item, "L")).OnHand));
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Empty(await NamedAsync(admin));

        // the second one is written anew: L stands ready for it, K is on the first
        await app.TakeBackAsync(admin, second.Id);
        var draft = await app.PackAsync(admin, await app.NowAsync(admin, order.Id));
        await app.IssueAsync(admin, await app.NumberedAsync(admin, draft.Id, Batch("L")));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await NamedAsync(admin));
    }

    [DatabaseFact]
    public async Task Looking_through_the_notes_brings_back_no_claim()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.BookSales, "false", ModuleIds.Stock);
        var (one, other) = (await app.ItemAsync(admin, TrackingMode.Batch), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, one, 5m, Batch("X"));
        await app.ReceiveAsync(admin, other, 2m, Batch("Y"));
        await app.IssueAsync(admin, await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (one, 5m), (other, 2m))).Id, Batch("X"), Batch("Y")));
        await app.DispatchAsync();
        Assert.Equal(2, await ClaimsAsync(admin));
        await app.BookAsync(admin, one, -5m, Batch("X"));
        await app.DispatchAsync();
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);
        await app.EnableAsync(admin);
        Assert.Equal([("Y", 2m)], await NamedAsync(admin));
    }

    [DatabaseFact]
    public async Task What_was_booked_in_again_stands_ready_for_the_order_no_more()
    {
        var (_, admin) = await OnOrderAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 1m, Serials("A"));
        await app.ReceiveAsync(admin, batch, 5m, Batch("K"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (serial, 1m), (batch, 5m));
        var first = await IssuedAsync(admin, order, [1m, 5m], Serials("A"), Batch("K"));
        await CompleteAsync(admin, order);
        await app.TakeBackAsync(admin, first.Id);
        await app.BookAsync(admin, serial, 1m, Serials("A"));
        await app.BookAsync(admin, batch, 5m, Batch("K"));
        await app.DispatchAsync();
        var draft = await app.PackAsync(admin, await app.NowAsync(admin, order.Id));

        // it lies there once, not twice
        Assert.EndsWith(": A", (await FieldsAsync(admin, SalesDocuments.Delivery, draft.Id, serial.Id, 2m))["serials"].Hint, StringComparison.Ordinal);
        Assert.EndsWith(" 5 da", Assert.Single((await FieldsAsync(admin, SalesDocuments.Delivery, draft.Id, batch.Id, 5m))["batch1"].Options).Label, StringComparison.Ordinal);

        // and once somebody else has it, it is gone
        var theirs = await app.OrderAsync(admin, await app.CustomerAsync(admin, "Beta"), (serial, 1m), (batch, 5m));
        await IssuedAsync(admin, theirs, [1m, 5m], Serials("A"), Batch("K"));
        await CompleteAsync(admin, theirs);
        var refused = await RefusedAsync(admin, await app.NumberedAsync(admin, draft.Id, Serials("A"), Batch("K")));
        Assert.Equal(["tracking_not_in_stock", "tracking_not_in_stock"], refused.Select(p => p.Code));
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
    }

    [DatabaseFact]
    public async Task Another_batch_for_an_order_that_left_already_is_booked_by_hand_and_nothing_stays_taken()
    {
        var (_, admin) = await OnOrderAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 15m, Batches(("K", 5m, null), ("L", 10m, null)));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 5m));
        var first = await IssuedAsync(admin, order, [5m], Batch("K"));
        await CompleteAsync(admin, order);
        await app.TakeBackAsync(admin, first.Id);
        await IssuedAsync(admin, await app.NowAsync(admin, order.Id), [5m], Batch("L"));
        Assert.Equal([("L", 5m)], await NamedAsync(admin));
        await app.BookAsync(admin, item, 5m, Batch("K"));
        await app.BookAsync(admin, item, -5m, Batch("L"));
        await app.DispatchAsync();
        await CompleteAsync(admin, order);
        await app.AgreesAsync(admin, item);
        Assert.Empty(await NamedAsync(admin));
        Assert.Contains(("L", 5m), (await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 10m))).Batches.Select(p => (p.Number, p.Quantity)));
    }

    [DatabaseFact]
    public async Task A_booking_by_hand_does_not_stand_for_a_note_whose_movement_waits_for_its_numbers()
    {
        var (_, admin) = await app.CompanyAsync();
        var (_, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.BookAsync(admin, item, 10m, Batch("K"), north.Id);
        await app.DispatchAsync();
        await app.ShipAsync(admin, item, 5m, Batch("K"));
        Assert.True(Assert.Single(await app.OpenAsync(admin, item)).IsConflict);
        await app.BookAsync(admin, item, -2m, Batch("K"), north.Id);
        await app.AgreesAsync(admin, item);
        Assert.Equal([("K", 5m)], await NamedAsync(admin));
        Assert.Equal(3m, Assert.Single((await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 9m))).Batches).Quantity);

        // nor is it offered for one
        var line = new LineContext(TrackingLineExtension.BookingScope, Guid.Empty, Guid.Empty, item.Id, -9m) { LocationId = north.Id };
        Assert.Equal("3", (await app.FieldsAsync(admin, line)).Single(f => f.Key == "quantity1").Value);
    }

    [DatabaseFact]
    public async Task A_note_issued_after_its_order_left_names_its_own_part_of_a_batch()
    {
        var (_, admin) = await OnOrderAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("K"));
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin), (item, 10m));
        await IssuedAsync(admin, order, [5m], Batch("K"));
        var late = await app.PackAsync(admin, order, 5m);
        await CompleteAsync(admin, order);
        await app.IssueAsync(admin, await app.NumberedAsync(admin, late.Id, Batch("K")));
        await app.AgreesAsync(admin, item);
        Assert.Equal([("K", 5m)], await NamedAsync(admin));
        Assert.Empty((await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 5m))).Batches);

        // the movement of the order gets it, and all is said
        var open = Assert.Single(await app.OpenAsync(admin, item));
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Batches = [new AssignmentPart("K", 5m)] }));
        Assert.Empty(await NamedAsync(admin));
        await app.AgreesAsync(admin, item);
    }

    [DatabaseFact]
    public async Task While_orders_book_nothing_the_booking_by_hand_proposes_what_the_note_names()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.BookSales, "false", ModuleIds.Stock);
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batches(("K", 5m, Today.AddDays(40)), ("L", 5m, Today.AddDays(90))));
        await app.ShipAsync(admin, item, 5m, Batch("K"));
        Assert.Equal("K", (await FieldsAsync(admin, TrackingLineExtension.BookingScope, Guid.Empty, item.Id, -5m))["batch1"].Value);
        await app.BookAsync(admin, item, -5m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal("K", Assert.Single((await app.AssignmentsAsync(admin, a => a.SuggestForAsync(open))).Batches).Number);

        // the next delivery note gets the other one
        Assert.Equal("L", Assert.Single((await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 5m))).Batches).Number);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>What is claimed, by number.</summary>
    private async Task<IReadOnlyList<(string Number, decimal Quantity)>> NamedAsync(BizActor actor) =>
        [.. (await app.DbAsync(actor, db => db.TrackingClaim.AsNoTracking().OrderBy(c => c.Number).ToListAsync())).Select(c => (c.Number, c.Quantity))];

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
