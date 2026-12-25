using System.Text;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using static MatBiz.Tests.Sales.DeliveryKit;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>Serial numbers and batches from the goods receipt to the customer (E-02). After every scenario what is known by number and what waits give the stock.</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingTests(TrackingFactory app)
{
    private static readonly DateOnly Today = new(2026, 6, 15);

    [DatabaseFact]
    public async Task A_serial_comes_in_once_and_leaves_once()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        var receipt = await app.ReceiveAsync(admin, item, 3m, Serials("SN-1", "SN-2", "SN-3"));
        await app.AgreesAsync(admin, item);
        var one = await app.SerialAsync(admin, item, "SN-1");
        Assert.Equal((SerialStatus.InStock, item.Name), (one.Status, one.ItemName));
        Assert.NotNull(one.LocationName);
        Assert.Equal(3, (await app.EventsAsync<TrackingNumberEvent>(company.Id, TrackingEvents.SerialRegistered)).Count);

        // a second receipt of the same number is refused while it is there
        var again = await app.NumberedAsync(admin, (await app.ArrivingAsync(admin, (item, 1m))).Id, Serials("SN-1"));
        Assert.Contains("tracking_already_in_stock", await ProblemsAsync(() => app.BookReceiptAsync(admin, again)));

        // it leaves once; nobody delivers it twice
        var customer = await app.CustomerAsync(admin);
        var delivery = await app.ShipAsync(admin, item, 2m, Serials("SN-1", "SN-3"), customer);
        await app.AgreesAsync(admin, item);
        Assert.Equal((SerialStatus.Out, (string?)null), ((await app.SerialAsync(admin, item, "SN-1")).Status, (await app.SerialAsync(admin, item, "SN-1")).LocationName));
        Assert.Contains("tracking_not_in_stock", await ProblemsAsync(() => app.ShipAsync(admin, item, 1m, Serials("SN-1"), customer)));

        // where it came from and to whom it went
        var trace = (await app.TraceAsync(admin, t => t.TraceSerialAsync(one.Id)))!;
        Assert.Equal((receipt.Number, "HiFi-Versand"), (Assert.Single(trace.Received).DocumentNumber, trace.Received[0].ContactName));
        Assert.Equal((delivery.Number, "Marina"), (Assert.Single(trace.Issued).DocumentNumber, trace.Issued[0].ContactName));

        // sold it can come back in, with the receipt that was refused before
        await app.BookReceiptAsync(admin, again);
        await app.AgreesAsync(admin, item);
        Assert.Equal(SerialStatus.InStock, (await app.SerialAsync(admin, item, "SN-1")).Status);
        Assert.Equal(3, (await app.EventsAsync<TrackingNumberEvent>(company.Id, TrackingEvents.SerialRegistered)).Count);
        Assert.Empty(await app.OpenAsync(admin, item));
    }

    [DatabaseFact]
    public async Task A_batch_never_goes_below_zero_and_two_bookings_at_once_do_not_lose_stock()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);

        // twenty bookings at once, their events delivered at once and twice
        await Task.WhenAll(Enumerable.Range(1, 20).Select(i => Task.Run(() => app.BookAsync(admin, item, 5m, Batch(i % 2 == 0 ? "KL-1" : "KL-2")))));
        var events = await app.MovementsAsync(company, item);
        Assert.Equal(20, events.Count);
        await Task.WhenAll(events.Concat(events).Select(e => Task.Run(() => app.DeliverAsync(company, e))));
        await app.AgreesAsync(admin, item);
        Assert.Equal((50m, 50m), ((await app.BatchAsync(admin, item, "KL-1")).OnHand, (await app.BatchAsync(admin, item, "KL-2")).OnHand));

        // more than there is goes out of one batch: the stock books, the batch stops at zero and the rest waits
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => app.BookAsync(admin, item, -10m, Batch("KL-1")))));
        await app.AgreesAsync(admin, item);
        Assert.Equal(0m, (await app.BatchAsync(admin, item, "KL-1")).OnHand);
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal((-10m, true, "KL-1"), (open.Quantity, open.IsConflict, Assert.Single(open.Wanted)));
        Assert.Contains("KL-1", open.Reason, StringComparison.Ordinal);
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Batches = [new AssignmentPart("KL-2", 10m)] }));
        await app.AgreesAsync(admin, item);
        Assert.Equal(40m, (await app.BatchAsync(admin, item, "KL-2")).OnHand);
    }

    [DatabaseFact]
    public async Task The_same_serial_at_once_goes_in_and_out_once()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);

        // six bookings at once: whoever sees the number there is refused, the others are booked and one of them has it
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => CodeAsync(() => app.BookAsync(admin, item, 1m, Serials("SN-9"))))));
        Assert.All(answers, a => Assert.True(a is null or "extension", a));
        await Task.WhenAll((await app.MovementsAsync(company, item)).Reverse().Select(e => Task.Run(() => app.DeliverAsync(company, e))));
        await app.AgreesAsync(admin, item);
        Assert.Equal(answers.Count(a => a is null) - 1, (await app.OpenAsync(admin, item)).Count(o => o.IsConflict && o.Quantity == 1m));
        Assert.Equal(SerialStatus.InStock, (await app.SerialAsync(admin, item, "SN-9")).Status);
        Assert.Equal("extension", await CodeAsync(() => app.BookAsync(admin, item, 1m, Serials("SN-9"))));

        // two delivery notes with the same number, both written while it was there
        var customer = await app.CustomerAsync(admin);
        var first = await app.NumberedAsync(admin, (await app.PackedAsync(admin, customer, (item, 1m))).Id, Serials("SN-9"));
        var second = await app.NumberedAsync(admin, (await app.PackedAsync(admin, customer, (item, 1m))).Id, Serials("SN-9"));
        await Task.WhenAll(Task.Run(() => app.IssueAsync(admin, first)), Task.Run(() => CodeAsync(() => app.IssueAsync(admin, second))));
        await app.AgreesAsync(admin, item);
        var serial = await app.SerialAsync(admin, item, "SN-9");
        Assert.Equal(SerialStatus.Out, serial.Status);
        Assert.Single((await app.TraceAsync(admin, t => t.TraceSerialAsync(serial.Id)))!.Issued);
    }

    [DatabaseFact]
    public async Task A_draft_may_be_incomplete_but_issuing_is_refused()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true));

        // a goods receipt: numbers for every piece, a date for the batch
        var receipt = await app.ArrivingAsync(admin, (serial, 2m), (batch, 10m));
        Assert.Equal(2, (await ProblemsAsync(() => app.BookReceiptAsync(admin, receipt))).Count(p => p == "tracking_incomplete"));
        receipt = await app.NumberedAsync(admin, receipt.Id, Serials("A-1"), Batch("C-1"));
        Assert.Contains("SN: A-1", Text(receipt.Lines[0].Extensions), StringComparison.Ordinal);
        var problems = await ProblemsAsync(() => app.BookReceiptAsync(admin, receipt));
        Assert.Contains("tracking_incomplete", problems);
        Assert.Contains("tracking_best_before", problems);
        receipt = await app.NumberedAsync(admin, receipt.Id, Serials("A-1", "A-1"), Batch("C-1", Today.AddDays(90)));
        Assert.Contains("tracking_duplicate", await ProblemsAsync(() => app.BookReceiptAsync(admin, receipt)));
        receipt = await app.NumberedAsync(admin, receipt.Id, Serials("A-1", "A-2"), Batch("C-1", Today.AddDays(90)));
        await app.BookReceiptAsync(admin, receipt);
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Equal(Today.AddDays(90), (await app.BatchAsync(admin, batch, "C-1")).BestBefore);

        // a delivery note: the draft may wait, issuing needs what is there
        var delivery = await app.PackedAsync(admin, null, (serial, 2m), (batch, 4m));
        delivery = await app.NumberedAsync(admin, delivery.Id, Serials("A-1"), Batches(("C-1", 3m, null)));
        Assert.Equal(DeliveryStates.Draft, delivery.State);
        Assert.Equal(2, (await ProblemsAsync(() => app.IssueAsync(admin, delivery))).Count(p => p == "tracking_incomplete"));
        delivery = await app.NumberedAsync(admin, delivery.Id, Serials("A-1", "A-7"), Batch("C-7"));
        Assert.Equal(2, (await ProblemsAsync(() => app.IssueAsync(admin, delivery))).Count(p => p == "tracking_not_in_stock"));
        delivery = await app.NumberedAsync(admin, delivery.Id, Serials("A-1", "A-2"), Batch("C-1"));
        await app.IssueAsync(admin, delivery);
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Equal(6m, (await app.BatchAsync(admin, batch, "C-1")).OnHand);

        // and the paper names them
        var paper = await app.PdfTextAsync(admin, delivery.Id);
        Assert.Contains("SN: A-1, A-2", paper, StringComparison.Ordinal);
        Assert.Contains("MHD 13.09.2026", paper, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Lines_that_take_the_same_number_or_more_than_a_batch_has_are_refused()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 2m, Serials("Z-1", "Z-2"));
        await app.ReceiveAsync(admin, batch, 10m, Batch("Q-1"));
        var delivery = await app.PackedAsync(admin, null, (serial, 1m), (serial, 1m), (batch, 6m), (batch, 6m));
        delivery = await app.NumberedAsync(admin, delivery.Id, Serials("Z-1"), Serials("Z-1"), Batch("Q-1"), Batch("Q-1"));
        var problems = await ProblemsAsync(() => app.IssueAsync(admin, delivery));
        Assert.Contains("tracking_duplicate", problems);
        Assert.Contains("tracking_not_in_stock", problems);
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
    }

    [DatabaseFact]
    public async Task An_expired_batch_is_refused_or_warned_by_the_setting()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true);
        await app.ReceiveAsync(admin, item, 5m, Batch("OLD", Today.AddDays(-1)));
        await app.ReceiveAsync(admin, item, 5m, Batch("LAST", Today));

        var delivery = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 2m))).Id, Batch("OLD"));
        Assert.Contains("tracking_batch_expired", await ProblemsAsync(() => app.IssueAsync(admin, delivery)));

        // the day itself is still good
        await app.ShipAsync(admin, item, 2m, Batch("LAST"));

        // the setting only warns
        await app.SetAsync(company.Id, "tracking.blockExpired", "false");
        var warned = await app.NowAsync(admin, delivery.Id);
        Assert.Contains(warned.Problems, p => p is { Code: "tracking_batch_expired", Blocking: false });
        await app.IssueAsync(admin, warned);
        await app.AgreesAsync(admin, item);
        Assert.Equal((3m, 3m), ((await app.BatchAsync(admin, item, "OLD")).OnHand, (await app.BatchAsync(admin, item, "LAST")).OnHand));

        // a blocked batch stays, whatever the setting says; by hand it can be thrown away
        var old = await app.BatchAsync(admin, item, "OLD");
        await app.BatchesAsync(admin, b => b.BlockAsync(old.Id, "Rueckruf"));
        Assert.Single(await app.EventsAsync<TrackingNumberEvent>(company.Id, TrackingEvents.BatchBlocked));
        var blocked = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 1m))).Id, Batch("OLD"));
        Assert.Contains("tracking_batch_blocked", await ProblemsAsync(() => app.IssueAsync(admin, blocked)));
        await app.BookAsync(admin, item, -3m, Batch("OLD"));
        await app.AgreesAsync(admin, item);
        Assert.Equal(0m, (await app.BatchAsync(admin, item, "OLD")).OnHand);
    }

    [DatabaseFact]
    public async Task The_same_movement_event_twice_writes_one_entry()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.BookAsync(admin, item, 8m, Batch("B-1"));
        await app.BookAsync(admin, item, -3m, Batch("B-1"));
        await app.BookAsync(admin, item, 4m);

        // the last event first, then every one, then every one again
        var events = await app.MovementsAsync(company, item);
        await app.DeliverAsync(company, events[2]);
        foreach (var envelope in events.Concat(events))
        {
            await app.DeliverAsync(company, envelope);
        }

        await app.AgreesAsync(admin, item);
        Assert.Equal(3, await app.DbAsync(admin, db => db.TrackingEntry.CountAsync(t => t.ItemAppId == item.Id)));
        Assert.Equal(5m, (await app.BatchAsync(admin, item, "B-1")).OnHand);
        Assert.Equal(4m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);
    }

    [DatabaseFact]
    public async Task A_manual_booking_stays_open_until_its_numbers_are_assigned()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.BookAsync(admin, item, 3m);
        await app.AgreesAsync(admin, item);
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal((3m, false), (open.Quantity, open.IsConflict));

        // a part of it: the rest waits on
        var rest = await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Serials = ["M-1", " M-2 "] }));
        Assert.Equal(1m, rest!.Quantity);
        await app.AgreesAsync(admin, item);

        // too many, one twice, one that is there: nothing of it is taken
        Task Assign(params string[] numbers) => app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Serials = numbers }));
        Assert.Equal("tracking_too_many", await CodeAsync(() => Assign("M-3", "M-4")));
        Assert.Equal("tracking_already_in_stock", await CodeAsync(() => Assign("M-1")));
        Assert.Equal("tracking_empty", await CodeAsync(() => Assign()));
        await app.AgreesAsync(admin, item);
        await Assign("M-3");
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal("not_open", await CodeAsync(() => Assign("M-4")));

        // two people name the same movement at once: one wins, nothing is there twice
        await app.BookAsync(admin, item, 1m);
        await app.DispatchAsync();
        var next = Assert.Single(await app.OpenAsync(admin, item)).MovementId;
        var codes = await Task.WhenAll(new[] { "M-5", "M-6" }.Select(n => Task.Run(() => CodeAsync(() => app.AssignmentsAsync(admin, a => a.AssignAsync(next, new AssignmentInput { Serials = [n] }))))));
        Assert.Equal([null, "not_open"], codes.Order(StringComparer.Ordinal));
        await app.AgreesAsync(admin, item);
    }

    [DatabaseFact]
    public async Task A_batch_is_traced_from_its_receipt_to_every_customer()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true);
        var receipt = await app.ReceiveAsync(admin, item, 20m, Batches(("L-1", 15m, Today.AddDays(200)), ("L-2", 5m, Today.AddDays(300))));
        var (a, b, c) = (await app.CustomerAsync(admin, "Alpha"), await app.CustomerAsync(admin, "Beta"), await app.CustomerAsync(admin, "Gamma"));
        var first = await app.ShipAsync(admin, item, 4m, Batch("L-1"), a);
        await app.ShipAsync(admin, item, 7m, Batches(("L-1", 5m, null), ("L-2", 2m, null)), b);
        await app.ShipAsync(admin, item, 1m, Batch("L-2"), c);
        await app.AgreesAsync(admin, item);
        var batch = await app.BatchAsync(admin, item, "L-1");
        Assert.Equal(6m, batch.OnHand);

        var trace = (await app.TraceAsync(admin, t => t.TraceBatchAsync(batch.Id)))!;
        Assert.Equal((receipt.Number, 15m), (Assert.Single(trace.Received).DocumentNumber, trace.Received[0].Quantity));
        Assert.Equal([("Alpha", 4m), ("Beta", 5m)], trace.Issued.Select(s => (s.ContactName!, s.Quantity)));
        Assert.Equal((false, 0), (trace.HasHidden, trace.Open));

        // for a recall: whoever has some of it now, without the one whose delivery was taken back
        await app.TakeBackAsync(admin, first.Id);
        await app.AgreesAsync(admin, item);
        Assert.Equal(10m, (await app.BatchAsync(admin, item, "L-1")).OnHand);
        var file = (await app.TraceAsync(admin, t => t.RecipientsCsvAsync(batch.Id)))!.Value;
        var text = Encoding.UTF8.GetString(file.Content);
        Assert.Contains("Beta", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Alpha", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Gamma", text, StringComparison.Ordinal);
        Assert.Contains("Hamburg", text, StringComparison.Ordinal);
        Assert.EndsWith("L-1.csv", file.Name, StringComparison.Ordinal);

        // a movement without numbers may be one of it: the way says so
        await app.BookAsync(admin, item, -1m);
        await app.DispatchAsync();
        Assert.Equal(1, (await app.TraceAsync(admin, t => t.TraceBatchAsync(batch.Id)))!.Open);
    }

    [DatabaseFact]
    public async Task The_mode_of_an_item_with_stock_cannot_change()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.None);
        await app.BookAsync(admin, item, 2m);
        var refused = await Assert.ThrowsAnyAsync<Contracts.BizException>(() => app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Serial)));
        Assert.Equal("tracking_mode_stock", refused.Code);
        await app.BookAsync(admin, item, -2m);
        await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Serial));

        // what moved before is not asked for
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));

        // booked, not even read yet: the mode is fixed from the moment the stock is there
        await app.BookAsync(admin, item, 1m, Serials("T-1"));
        Assert.Equal("tracking_mode_stock", await CodeAsync(() => app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch))));
        await app.BookAsync(admin, item, -1m);
        await app.DispatchAsync();
        Assert.Equal("tracking_open", await CodeAsync(() => app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch))));
        await app.AssignmentsAsync(admin, async a => await a.AssignAsync(Assert.Single((await a.OpenAsync(item.Id)).Items).MovementId, new AssignmentInput { Serials = ["T-1"] }));
        Assert.Equal(TrackingMode.Batch, (await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch))).Mode);
        Assert.Equal(SerialStatus.Scrapped, (await app.SerialAsync(admin, item, "T-1")).Status);
    }

    // ------------------------------------------------------------------------------------------------------------- what is taken back

    [DatabaseFact]
    public async Task A_cancelled_delivery_note_brings_its_numbers_back()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.ReceiveAsync(admin, serial, 3m, Serials("R-1", "R-2", "R-3"));
        await app.ReceiveAsync(admin, batch, 10m, Batches(("P-1", 6m, null), ("P-2", 4m, null)));
        var delivery = await app.PackedAsync(admin, null, (serial, 2m), (batch, 8m));
        delivery = await app.IssueAsync(admin, await app.NumberedAsync(admin, delivery.Id, Serials("R-1", "R-3"), Batches(("P-1", 5m, null), ("P-2", 3m, null))));

        // taken back before the first event was even delivered: both are read in their order
        await app.TakeBackAsync(admin, delivery.Id);
        await app.AgreesAsync(admin, serial);
        await app.AgreesAsync(admin, batch);
        Assert.Empty(await app.OpenAsync(admin, serial));
        Assert.Empty(await app.OpenAsync(admin, batch));
        Assert.Equal((6m, 4m), ((await app.BatchAsync(admin, batch, "P-1")).OnHand, (await app.BatchAsync(admin, batch, "P-2")).OnHand));
        var back = await app.SerialAsync(admin, serial, "R-1");
        Assert.Equal(SerialStatus.InStock, back.Status);
        var trace = (await app.TraceAsync(admin, t => t.TraceSerialAsync(back.Id)))!;
        Assert.Equal((1m, true), (Assert.Single(trace.Issued).Returned, trace.Received.Any(r => r.IsReturn)));

        // and they can go out again
        await app.ShipAsync(admin, serial, 1m, Serials("R-1"));
        await app.AgreesAsync(admin, serial);
    }

    [DatabaseFact]
    public async Task A_goods_receipt_taken_back_takes_its_numbers_out_and_what_was_sold_waits()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        var receipt = await app.ReceiveAsync(admin, item, 2m, Serials("G-1", "G-2"));
        await app.ReceiveAsync(admin, item, 1m, Serials("G-3"));
        await app.ShipAsync(admin, item, 1m, Serials("G-1"));
        await app.DocsAsync(admin, d => d.TransitionAsync(receipt.Id, ReceiptActions.Reverse, receipt.Revision, "Falsche Ware"));
        await app.AgreesAsync(admin, item);

        // the stock took two out, one of them is at the customer: somebody has to say which piece really left
        Assert.Equal((SerialStatus.Out, SerialStatus.Out, SerialStatus.InStock),
            ((await app.SerialAsync(admin, item, "G-1")).Status, (await app.SerialAsync(admin, item, "G-2")).Status, (await app.SerialAsync(admin, item, "G-3")).Status));
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal((-1m, true, "G-1"), (open.Quantity, open.IsConflict, Assert.Single(open.Wanted)));
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Serials = ["G-3"] }));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
    }

    [DatabaseFact]
    public async Task What_waited_when_its_document_is_taken_back_waits_no_more()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("W-1"));

        // issued while the module was off: no numbers were asked for
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);
        var delivery = await app.IssueAsync(admin, await app.PackedAsync(admin, null, (item, 4m)));
        await app.DispatchAsync();
        await app.EnableAsync(admin);
        await app.AgreesAsync(admin, item);
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal((-4m, delivery.Number), (open.Quantity, open.DocumentNumber));

        // half of it is named, then the delivery note is cancelled
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Batches = [new AssignmentPart("W-1", 3m)] }));
        await app.TakeBackAsync(admin, delivery.Id);
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal(10m, (await app.BatchAsync(admin, item, "W-1")).OnHand);
        Assert.NotEqual(0, company.Id);
    }

    // ------------------------------------------------------------------------------------------------------------- transfers, the module off and on

    [DatabaseFact]
    public async Task A_transfer_carries_what_is_certain_and_asks_once_for_the_rest()
    {
        var (_, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.BookAsync(admin, serial, 3m, Serials("U-1", "U-2", "U-3"), main.Id);
        await app.BookAsync(admin, batch, 10m, Batch("V-1"), main.Id);

        // one batch lies there: it is that one
        await app.TransferAsync(admin, batch, 4m, main, north);
        await app.AgreesAsync(admin, batch);
        Assert.Empty(await app.OpenAsync(admin, batch));
        Assert.Equal([4m, 6m], (await app.BatchAsync(admin, batch, "V-1")).Levels.Select(l => l.Quantity).Order());

        // one of three pieces: nobody guesses which
        await app.TransferAsync(admin, serial, 1m, main, north);
        await app.AgreesAsync(admin, serial);
        var open = Assert.Single(await app.OpenAsync(admin, serial));
        Assert.Equal((-1m, "Hauptlager", "Lager Nord"), (open.Quantity, open.LocationName, open.TargetLocationName));
        Assert.Null(await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, new AssignmentInput { Serials = ["U-2"] })));
        await app.AgreesAsync(admin, serial);
        Assert.Empty(await app.OpenAsync(admin, serial));
        Assert.Equal((SerialStatus.InStock, "Lager Nord"), ((await app.SerialAsync(admin, serial, "U-2")).Status, (await app.SerialAsync(admin, serial, "U-2")).LocationName));

        // everything that lies there goes along by itself
        await app.TransferAsync(admin, serial, 2m, main, north);
        await app.AgreesAsync(admin, serial);
        Assert.Empty(await app.OpenAsync(admin, serial));
        var moved = await app.SerialAsync(admin, serial, "U-1");
        Assert.Equal("Lager Nord", moved.LocationName);
        Assert.Single((await app.TraceAsync(admin, t => t.TraceSerialAsync(moved.Id)))!.Moved);
    }

    [DatabaseFact]
    public async Task Off_for_a_while_the_module_catches_up_and_shows_what_nobody_named()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("X-1"));
        var draft = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 2m))).Id, Batch("X-1"));
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);

        // a delivery note that has its number already, two bookings that have none; their events are gone when the module is back
        await app.IssueAsync(admin, draft);
        await app.BookAsync(admin, item, 5m);
        await app.BookAsync(admin, item, -1m);
        await app.DispatchAsync();
        Assert.Equal(1, await app.DbAsync(admin, db => db.TrackingEntry.CountAsync(t => t.ItemAppId == item.Id)));

        await app.EnableAsync(admin);
        await app.AgreesAsync(admin, item);
        Assert.Equal([-1m, 5m], (await app.OpenAsync(admin, item)).Select(o => o.Quantity).Order());
        Assert.Equal(8m, (await app.BatchAsync(admin, item, "X-1")).OnHand);
        Assert.NotEqual(0, company.Id);
    }

    [DatabaseFact]
    public async Task More_movements_than_one_transaction_takes_are_read_in_their_order()
    {
        var (_, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);

        // the first half of the transfer is the last movement of the first transaction
        for (var i = 0; i < 199; i++)
        {
            await app.BookAsync(admin, item, 1m, location: main.Id);
        }

        await app.TransferAsync(admin, item, 50m, main, north);
        await app.EnableAsync(admin);
        await app.AgreesAsync(admin, item);
        var page = await app.AssignmentsAsync(admin, a => a.OpenAsync(item.Id, 8));
        Assert.Equal((200, 8), (page.Total, page.Page));
        Assert.Equal((-50m, "Lager Nord"), (page.Items[^1].Quantity, page.Items[^1].TargetLocationName));
    }

    private static string Text(IReadOnlyDictionary<string, System.Text.Json.JsonElement> extensions) =>
        extensions.TryGetValue(TrackingNames.Numbers, out var data) && data.TryGetProperty("serials", out var serials) ? "SN: " + serials.GetString() : string.Empty;

    /// <summary>The codes of the problems <paramref name="issue"/> is refused with.</summary>
    private static async Task<IReadOnlyList<string>> ProblemsAsync(Func<Task> issue) => [.. (await Assert.ThrowsAsync<DocumentProblemsException>(issue)).Problems.Select(p => p.Code)];
}
