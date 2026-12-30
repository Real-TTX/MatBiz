using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Sales;
using MatBiz.Stock;
using MatBiz.Stock.Business;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Sales;
using MatBiz.Tests.Support;
using MatBiz.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Tracking.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using static MatBiz.Tests.Sales.DeliveryKit;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>What goes wrong at the edges of serial numbers and batches (E-02): a module that is off, a kind that changes, parts of a piece, numbers nobody can keep.</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingEdgeTests(TrackingFactory app)
{
    private const string Numbers = LineExtensionsResult.Prefix + TrackingNames.Numbers + ".";

    private static readonly DateOnly Today = new(2026, 6, 15);

    // ------------------------------------------------------------------------------------------------------------- following the journal

    [DatabaseFact]
    public async Task Goods_receipts_of_a_module_that_is_off_wait_for_their_numbers()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);
        await app.ReceiveAsync(admin, item, 10m, Batch("P-1"));
        await app.SwitchOffAsync(admin, ModuleIds.Purchasing);
        await app.EnableAsync(admin);
        Assert.Equal(10m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);
        await app.AgreesAsync(admin, item);
    }

    [DatabaseFact]
    public Task What_comes_back_after_serial_numbers_became_batches_waits_for_a_batch() => ComesBackAsync(TrackingMode.Serial, TrackingMode.Batch);

    [DatabaseFact]
    public Task What_comes_back_after_batches_became_serial_numbers_waits_for_a_serial_number() => ComesBackAsync(TrackingMode.Batch, TrackingMode.Serial);

    private async Task ComesBackAsync(TrackingMode before, TrackingMode after)
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, before);
        await app.ReceiveAsync(admin, item, 1m, Numbered(before, "OLD"));
        var delivery = await app.ShipAsync(admin, item, 1m, Numbered(before, "OLD"));
        await app.AgreesAsync(admin, item);
        await app.SetupAsync(admin, item.Id, new TrackingSetupInput(after));
        await app.TakeBackAsync(admin, delivery.Id);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, item));
        Assert.Equal(1m, open.Quantity);
        await app.AgreesAsync(admin, item);

        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.MovementId, after == TrackingMode.Serial
            ? new AssignmentInput { Serials = ["NEW"] }
            : new AssignmentInput { Batches = [new AssignmentPart("NEW", 1m)] }));
        await app.ShipAsync(admin, item, 1m, Numbered(after, "NEW"));
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        if (before == TrackingMode.Serial)
        {
            Assert.Equal(SerialStatus.Out, (await app.SerialAsync(admin, item, "OLD")).Status);
        }
        else
        {
            Assert.Equal(0m, (await app.BatchAsync(admin, item, "OLD")).OnHand);
        }
    }

    [DatabaseFact]
    public async Task A_booking_in_the_middle_of_a_change_of_the_kind_is_read_first()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 1m, Serials("A"));
        await app.AsAsync(admin, async sp =>
        {
            // the piece leaves after the journal was followed and before the stock is looked at
            var journal = new LateJournal(sp.GetRequiredService<IStockJournal>(), () => app.BookAsync(admin, item, -1m, Serials("A")));
            var scope = new TrackingScope(
                new Exchanged(sp, journal), sp.GetRequiredService<TrackingDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(),
                sp.GetRequiredService<IModuleSettings<TrackingModule>>());
            var claims = new LineClaims(scope);
            var setup = await new TrackingSetupService(scope, new JournalFollower(scope, claims, NullLogger<JournalFollower>.Instance), claims).SetAsync(item.Id, new TrackingSetupInput(TrackingMode.Batch));
            Assert.Equal((TrackingMode.Batch, true), (setup.Mode, journal.Booked));
            return 0;
        });
        Assert.Equal(SerialStatus.Scrapped, (await app.SerialAsync(admin, item, "A")).Status);
        Assert.Empty(await app.OpenAsync(admin, item));
    }

    [DatabaseFact]
    public async Task A_part_of_a_piece_is_refused_and_one_that_was_counted_away_waits_no_more()
    {
        var (_, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        Assert.Equal("extension", await CodeAsync(() => app.BookAsync(admin, item, 1.5m)));
        Assert.Equal(0m, await OnHandAsync(admin, item));

        // whole pieces without numbers wait as ever
        await app.BookAsync(admin, item, 2m);
        await CountAsync(admin, item, 1.5m, main.Id);
        await app.AgreesAsync(admin, item);
        Assert.Equal([-0.5m, 2m], (await app.OpenAsync(admin, item)).Select(o => o.Quantity).Order());
        await CountAsync(admin, item, 2m, main.Id);
        await app.AgreesAsync(admin, item);
        Assert.Equal(2m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);

        // a transfer of a half that goes back, then everything is counted away: only the sum of all is nothing
        await app.TransferAsync(admin, item, 0.5m, main, north);
        await app.TransferAsync(admin, item, 0.5m, north, main);
        await app.AgreesAsync(admin, item);
        Assert.Equal(2m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);
        await CountAsync(admin, item, 0.5m, main.Id);
        await CountAsync(admin, item, 0m, main.Id);
        await app.AgreesAsync(admin, item);
        Assert.Empty(await app.OpenAsync(admin, item));
        Assert.Equal(TrackingMode.Batch, (await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch))).Mode);
    }

    [DatabaseFact]
    public async Task An_item_nobody_counts_any_more_asks_for_no_numbers_and_can_lose_its_kind()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ItemService>().UpdateAsync(item.Id, new ItemInput { Name = item.Name, SalesPrice = 100m, TracksStock = false }, null));
        var draft = await app.PackedAsync(admin, null, (item, 2m));
        Assert.Empty(await app.FieldsAsync(admin, new LineContext(draft.TypeId, draft.Id, draft.Lines[0].Id, item.Id, 2m)));
        await app.IssueAsync(admin, draft);

        // the tab stays until nobody needs it
        using var client = app.ClientAs(admin);
        Assert.Contains("/tracking/Item?id=" + item.Id, await client.AssertPageAsync("/items/Details?id=" + item.Id), StringComparison.Ordinal);
        Assert.True((await app.AsAsync(admin, sp => sp.GetRequiredService<TrackingSetupService>().GetAsync(item.Id)))!.CanChangeMode);
        Assert.Equal("not_tracked", await CodeAsync(() => app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch))));
        Assert.Equal(TrackingMode.None, (await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.None))).Mode);
        Assert.DoesNotContain("/tracking/Item?id=" + item.Id, await client.AssertPageAsync("/items/Details?id=" + item.Id), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- lines and bookings

    [DatabaseFact]
    public async Task A_booking_by_hand_takes_only_what_lies_at_its_location()
    {
        var (_, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.BookAsync(admin, serial, 1m, Serials("X-1"), main.Id);
        await app.BookAsync(admin, serial, 1m, Serials("X-2"), north.Id);
        await app.BookAsync(admin, batch, 5m, Batch("Q-1"), main.Id);
        await app.BookAsync(admin, batch, 2m, Batch("Q-1"), north.Id);
        await app.DispatchAsync();
        Assert.Equal("X-1 liegt in Hauptlager.", await ReasonAsync(() => app.BookAsync(admin, serial, -1m, Serials("X-1"), north.Id)));
        Assert.Equal("Von Charge Q-1 sind nur 2 in Lager Nord.", await ReasonAsync(() => app.BookAsync(admin, batch, -3m, Batch("Q-1"), north.Id)));
        Assert.Equal((2m, 7m), (await OnHandAsync(admin, serial), await OnHandAsync(admin, batch)));
        Assert.Empty(await app.OpenAsync(admin, serial));

        // the form names what lies there
        var line = new LineContext(TrackingLineExtension.BookingScope, Guid.Empty, Guid.Empty, serial.Id, -1m) { LocationId = north.Id };
        Assert.EndsWith(": X-2", Assert.Single(await app.FieldsAsync(admin, line)).Hint, StringComparison.Ordinal);
        await app.BookAsync(admin, serial, -1m, Serials("X-2"), north.Id);
        await app.AgreesAsync(admin, serial);

        // what may not be sold can be chosen to be booked out
        await app.BatchesAsync(admin, async b => await b.BlockAsync((await app.BatchAsync(admin, batch, "Q-1")).Id, "Bruch"));
        Assert.Equal("Q-1", Assert.Single((await app.FieldsAsync(admin, line with { ItemId = batch.Id }))[0].Options).Value);
    }

    [DatabaseFact]
    public async Task A_new_batch_has_one_date()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true);
        var (one, other) = (Today.AddDays(90), Today.AddDays(30));
        var line = await app.NumberedAsync(admin, (await app.ArrivingAsync(admin, (item, 10m))).Id, Batches(("L-1", 6m, one), ("L-1", 4m, other)));
        var refused = Assert.Single(await RefusedAsync(() => app.BookReceiptAsync(admin, line)));
        Assert.Equal(("tracking_best_before_other", Numbers + "bestBefore2"), (refused.Code, refused.Field));

        var lines = await app.NumberedAsync(admin, (await app.ArrivingAsync(admin, (item, 6m), (item, 4m))).Id, Batch("L-1", one), Batch("L-1", other));
        refused = Assert.Single(await RefusedAsync(() => app.BookReceiptAsync(admin, lines)));
        Assert.Equal(("tracking_best_before_other", lines.Lines[1].Id), (refused.Code, refused.LineId));
        await app.DispatchAsync();
        Assert.Equal(0, await app.DbAsync(admin, db => db.Batch.CountAsync()));

        // named afterwards it is the same
        await app.BookAsync(admin, item, 10m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, item)).MovementId;
        var late = await Assert.ThrowsAnyAsync<BizException>(() => app.AssignmentsAsync(admin, a => a.AssignAsync(open, new AssignmentInput { Batches = [new("L-1", 6m, one), new("L-1", 4m, other)] })));
        Assert.Equal(("tracking_best_before_other", "Batches[1].BestBefore"), (late.Code, late.Field));
    }

    [DatabaseFact]
    public async Task What_is_wrong_with_a_number_stands_at_its_row_and_says_what()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));

        // the second row was left empty: the third one is meant
        var form = JsonSerializer.SerializeToElement(new { batch1 = "A", quantity1 = 8, quantity3 = 4 });
        var draft = await app.NumberedAsync(admin, (await app.ArrivingAsync(admin, (batch, 12m), (serial, 1m))).Id, form, Serials(new string('9', 101)));
        var problems = await RefusedAsync(() => app.BookReceiptAsync(admin, draft));
        Assert.Contains(problems, p => p.Field == Numbers + "batch2" && p.Text == "Trag die Charge ein.");
        Assert.Contains(problems, p => p.Field == Numbers + "serials" && p.Text == "Eine Nummer hat h\u00f6chstens 100 Zeichen.");
        var typed = await ValidateAsync(admin, new LineContext(PurchasingDocuments.Receipt, Guid.NewGuid(), Guid.NewGuid(), batch.Id, 12m), form);
        Assert.Equal(Numbers[LineExtensionsResult.Prefix.Length..] + "batch3", TrackingNames.Numbers + "." + Assert.Single(typed.Errors).Key);
        typed = await ValidateAsync(admin, new LineContext(PurchasingDocuments.Receipt, Guid.NewGuid(), Guid.NewGuid(), batch.Id, 12m), Batches(("A", 8m, null), (new string('B', 61), 4m, null)));
        Assert.Equal(("batch2", "60"), (Assert.Single(typed.Errors).Key, Assert.Single(typed.Errors.Values.Single().Args)));

        // the page that names them afterwards does it too
        await app.BookAsync(admin, batch, 12m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, batch)).MovementId;
        using var client = app.ClientAs(admin);
        using var answer = await client.PostFormAsync($"/tracking/Assign?id={open}", new Dictionary<string, string>
        {
            ["Id"] = open.ToString(), ["Batches[0].Number"] = "A", ["Batches[0].Quantity"] = "8", ["Batches[1].Number"] = "", ["Batches[1].Quantity"] = "",
            ["Batches[2].Number"] = "", ["Batches[2].Quantity"] = "4",
        });
        var html = await answer.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.True(IsInvalid(html, "Batches[2].Number"));
        Assert.False(IsInvalid(html, "Batches[0].Number"));
    }

    [DatabaseFact]
    public async Task What_no_scanner_should_send_is_refused_and_not_dropped()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        Assert.Equal("Scanne oder tippe die Nummer noch einmal.", await ReasonAsync(() => app.BookAsync(admin, serial, 1m, Serials("SN\u001d4711"))));
        Assert.NotEmpty(await ReasonAsync(() => app.BookAsync(admin, batch, 1m, JsonSerializer.SerializeToElement(new { batch2 = "A\u001d1" }))));
        Assert.Equal((0m, 0m), (await OnHandAsync(admin, serial), await OnHandAsync(admin, batch)));
        var line = new LineContext(TrackingLineExtension.BookingScope, Guid.Empty, Guid.Empty, serial.Id, 1m);
        Assert.Equal(("serials", "tracking_number"), Where(await ValidateAsync(admin, line, Serials("SN\u001d4711"))));
        Assert.Equal(("batch2", "tracking_number"), Where(await ValidateAsync(admin, line with { ItemId = batch.Id }, JsonSerializer.SerializeToElement(new { batch2 = "A\u001d1" }))));

        static (string, string?) Where(LineExtensionResult result) => (Assert.Single(result.Errors).Key, Assert.Single(result.Errors.Values).Code);
    }

    [DatabaseFact]
    public async Task What_two_lines_name_together_stands_at_the_row_of_the_batch()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batches(("A", 3m, null), ("B", 7m, Today.AddDays(-1))));
        await app.SetAsync(company.Id, TrackingModule.BlockExpiredKey, "false");
        var draft = await app.NumberedAsync(admin, (await app.PackedAsync(admin, null, (item, 6m), (item, 5m))).Id, Batches(("A", 3m, null), ("B", 3m, null)), Batch("B"));
        var over = Assert.Single(await RefusedAsync(() => app.IssueAsync(admin, draft)), p => p.Blocking);
        Assert.Equal((Numbers + "batch1", draft.Lines[1].Id), (over.Field, over.LineId));
        Assert.Equal((Numbers + "batch2", draft.Lines[0].Id), Assert.Single(draft.Problems.Where(p => p.Code == "tracking_batch_expired").Select(p => (p.Field, p.LineId)).Distinct()));

        draft = await app.NumberedAsync(admin, draft.Id, Batches(("B", 6m, null)), Batches(("A", 3m, null), ("B", 2m, null)));
        over = Assert.Single(await RefusedAsync(() => app.IssueAsync(admin, draft)), p => p.Blocking);
        Assert.Equal((Numbers + "batch2", draft.Lines[1].Id), (over.Field, over.LineId));
    }

    [DatabaseFact]
    public async Task Every_row_that_was_typed_into_counts_when_the_quantity_is_corrected()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 8m, Batches(("A", 2m, null), ("B", 2m, null), ("C", 2m, null), ("D", 2m, null)));
        using var client = app.ClientAs(admin);
        var form = new Dictionary<string, string> { ["item"] = item.Id.ToString(), ["Kind"] = "Issue", ["Quantity"] = "5" };
        foreach (var (row, number, quantity) in new[] { ("1", "", ""), ("2", "", ""), ("3", "C", "2"), ("4", "D", "2") })
        {
            form[$"Ext[tracking.numbers.batch{row}]"] = number;
            form[$"Ext[tracking.numbers.quantity{row}]"] = quantity;
        }

        using (var refused = await client.PostFormAsync("/stock/Book", form))
        {
            var html = await refused.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            var at = html.IndexOf("name=\"Ext[tracking.numbers.batch4]\"", StringComparison.Ordinal);
            Assert.True(at > 0, "the fourth row is gone");
            Assert.Contains("value=\"D\"", html[html.LastIndexOf('<', at)..html.IndexOf('>', at)], StringComparison.Ordinal);
        }

        form["Quantity"] = "4";
        using (var booked = await client.PostFormAsync("/stock/Book", form))
        {
            Assert.Equal(HttpStatusCode.Redirect, booked.StatusCode);
        }

        await app.AgreesAsync(admin, item);
        Assert.Equal((0m, 0m, 4m), ((await app.BatchAsync(admin, item, "C")).OnHand, (await app.BatchAsync(admin, item, "D")).OnHand, await OnHandAsync(admin, item)));
    }

    [DatabaseFact]
    public async Task A_goods_receipt_has_empty_rows_for_more_batches()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        var line = new LineContext(PurchasingDocuments.Receipt, Guid.NewGuid(), Guid.NewGuid(), item.Id, 9m);
        var fields = await app.FieldsAsync(admin, line, Batches(("A", 3m, null), ("B", 3m, null), ("C", 3m, null)));
        Assert.Equal(["batch1", "batch2", "batch3", "batch4", "batch5", "batch6"], fields.Select(f => f.Key).Where(k => k.StartsWith("batch", StringComparison.Ordinal)));
        Assert.Equal("Mehr Chargen: Speichere und \u00f6ffne die Position noch einmal.", fields.Single(f => f.Key == "batch6").Hint);
        Assert.Null(fields.Single(f => f.Key == "batch5").Hint);
    }

    [DatabaseFact]
    public async Task The_form_of_a_booking_shows_the_fields_of_an_item_chosen_in_it_before_it_books()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        using var client = app.ClientAs(admin);
        var form = new Dictionary<string, string> { ["item"] = item.Id.ToString(), ["Kind"] = "Receipt", ["Quantity"] = "2", ["Note"] = "aus dem Regal" };
        using (var first = await client.PostFormAsync("/stock/Book", form))
        {
            var html = await first.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Contains("name=\"Ext[tracking.numbers.serials]\"", html, StringComparison.Ordinal);
            Assert.Contains("data-stock-new-fields", html, StringComparison.Ordinal);
            Assert.Contains("aus dem Regal", html, StringComparison.Ordinal);
        }

        Assert.Equal(0m, await OnHandAsync(admin, item));
        form["Ext[tracking.numbers.serials]"] = string.Empty;
        using (var second = await client.PostFormAsync("/stock/Book", form))
        {
            Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        }

        await app.AgreesAsync(admin, item);
        Assert.Equal(2m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);
    }

    [DatabaseFact]
    public async Task What_no_database_and_no_sum_can_hold_is_refused_and_the_movement_waits_on()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch));
        await app.BookAsync(admin, serial, 1m);
        await app.BookAsync(admin, batch, 3m);
        await app.DispatchAsync();
        var (one, many) = (Assert.Single(await app.OpenAsync(admin, serial)).MovementId, Assert.Single(await app.OpenAsync(admin, batch)).MovementId);
        using var client = app.ClientAs(admin);
        Assert.Equal("tracking_number", await AssignAsync(many, "{\"batches\":[null]}"));
        Assert.Equal("tracking_too_many", await AssignAsync(many, "{\"batches\":[{\"number\":\"A\",\"quantity\":79228162514264337593543950335},{\"number\":\"B\",\"quantity\":79228162514264337593543950335}]}"));
        // NUL is refused at the edge of the API, before the module sees it (NulBody)
        Assert.Equal("invalid_value", await AssignAsync(many, "{\"batches\":[{\"number\":\"A\\u0000\",\"quantity\":3}]}", HttpStatusCode.BadRequest));
        Assert.Equal("tracking_number", await AssignAsync(many, "{\"batches\":[{\"number\":\"A\\u0001\",\"quantity\":3}]}"));
        Assert.Equal("invalid_value", await AssignAsync(one, "{\"serials\":[\"A\\u0000\"]}", HttpStatusCode.BadRequest));
        Assert.Equal("tracking_number", await AssignAsync(one, "{\"serials\":[\"A\\u0001\"]}"));
        Assert.Single(await app.OpenAsync(admin, serial));
        Assert.Single(await app.OpenAsync(admin, batch));
        Assert.Empty(await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().FindAsync("A\0")));

        // a draft keeps what can be kept
        var draft = (await app.ArrivingAsync(admin, (batch, 3m), (serial, 1m))).Id;
        var saved = await app.NumberedAsync(admin, draft, Batches(("A", decimal.MaxValue, null), ("B", decimal.MaxValue, null)), Serials("C\0"));
        Assert.Contains("tracking_incomplete", (await RefusedAsync(() => app.BookReceiptAsync(admin, saved))).Select(p => p.Code));

        async Task<string?> AssignAsync(Guid movement, string json, HttpStatusCode refusal = HttpStatusCode.UnprocessableEntity)
        {
            using var body = new StringContent(json, Encoding.UTF8, "application/json");
            using var answer = await client.PostAsync(new Uri(Api + $"movements/{movement}/assign", UriKind.Relative), body);
            Assert.Equal(refusal, answer.StatusCode);
            return (await DocumentsKit.ProblemAsync(answer)).GetProperty("code").GetString();
        }
    }

    // ------------------------------------------------------------------------------------------------------------- the recall list

    [DatabaseFact]
    public async Task The_recall_list_has_customers_only_and_says_who_is_not_confirmed()
    {
        var (company, admin) = await app.CompanyAsync();
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Batch);

        // received, taken back, received again: the supplier is no recipient
        var receipt = await app.ReceiveAsync(admin, item, 10m, Batch("RC"));
        await app.DocsAsync(admin, d => d.TransitionAsync(receipt.Id, ReceiptActions.Reverse, receipt.Revision, "Falsche Ware"));
        await app.DispatchAsync();
        await app.ReceiveAsync(admin, item, 10m, Batch("RC"));
        await app.ShipAsync(admin, item, 5m, Batch("RC"), await app.CustomerAsync(admin, "Alpha"));

        // a stocktake that finds less has no customer
        await app.AsAsync(admin, async sp =>
        {
            var stocktakes = sp.GetRequiredService<StocktakeService>();
            var take = await stocktakes.StartAsync(new StocktakeStartInput());
            take = await stocktakes.SetCountsAsync(take.Id, new StocktakeCountsInput { Counts = [new StocktakeCountInput(item.Id, 4m)], Revision = take.Revision });
            return await stocktakes.PostAsync(take.Id, take.Revision);
        });
        await app.DispatchAsync();
        var loss = Assert.Single(await app.OpenAsync(admin, item));
        await app.AssignmentsAsync(admin, a => a.AssignAsync(loss.MovementId, new AssignmentInput { Batches = [new AssignmentPart("RC", 1m)] }));
        var batch = await app.BatchAsync(admin, item, "RC");
        var rows = await RowsAsync(admin, batch.Id);
        Assert.Contains("Alpha", Assert.Single(rows), StringComparison.Ordinal);
        Assert.EndsWith("best\u00e4tigt", rows[0], StringComparison.Ordinal);

        // the batch lies elsewhere: the delivery waits, and its customer has the goods all the same
        await app.TransferAsync(admin, item, 4m, main, north);
        await app.DispatchAsync();
        await app.ShipAsync(admin, item, 2m, Batch("RC"), await app.CustomerAsync(admin, "Mueller"));
        await app.ReceiveAsync(admin, item, 3m, Batch("ANDERE"));
        await app.AgreesAsync(admin, item);
        rows = await RowsAsync(admin, batch.Id);
        Assert.Equal(2, rows.Count);
        Assert.Contains("Mueller", rows[1], StringComparison.Ordinal);
        Assert.EndsWith("noch offen", rows[1], StringComparison.Ordinal);

        // the delivery named RC: nobody looks for its customer because of another batch
        Assert.Empty(await RowsAsync(admin, (await app.BatchAsync(admin, item, "ANDERE")).Id));

        // a supplier who takes back more than there is waits for numbers, and is no customer either
        var other = await app.ItemAsync(admin, TrackingMode.Batch);
        var returned = await app.ReceiveAsync(admin, other, 5m, Batch("RT"));
        await app.ShipAsync(admin, other, 2m, Batch("RT"), await app.CustomerAsync(admin, "Beta"));
        await app.DocsAsync(admin, d => d.TransitionAsync(returned.Id, ReceiptActions.Reverse, returned.Revision, "Falsche Ware"));
        await app.AgreesAsync(admin, other);
        Assert.Equal(-2m, Assert.Single(await app.OpenAsync(admin, other)).Quantity);
        Assert.Contains("Beta", Assert.Single(await RowsAsync(admin, (await app.BatchAsync(admin, other, "RT")).Id)), StringComparison.Ordinal);

        // the right to read the kinds in the file is enough, and the page offers it to nobody else
        var reader = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport, SalesModule.DeliveriesRead);
        Assert.Equal(2, (await RowsAsync(reader, batch.Id)).Count);
        var details = "/tracking/Batches/Details?id=" + batch.Id;
        using (var client = app.ClientAs(reader))
        {
            Assert.Contains("data-recipients", await client.AssertPageAsync(details), StringComparison.Ordinal);
        }

        var blind = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport);
        Assert.Equal("forbidden", await CodeAsync(() => RowsAsync(blind, batch.Id)));
        using (var client = app.ClientAs(blind))
        {
            Assert.DoesNotContain("data-recipients", await client.AssertPageAsync(details), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task What_nobody_named_of_a_delivery_may_be_of_any_batch()
    {
        var (company, admin) = await app.CompanyAsync();
        await app.SetAsync(company.Id, StockModule.IssueOn, StockModule.IssueOnOrder, ModuleIds.Stock);
        var (main, north) = await app.TwoLocationsAsync(admin);
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.BookAsync(admin, item, 10m, Batch("A"), main.Id);
        await app.BookAsync(admin, item, 10m, Batch("B"), north.Id);
        await app.DispatchAsync();
        var order = await app.OrderAsync(admin, await app.CustomerAsync(admin, "Gamma"), (item, 10m));
        await app.IssueAsync(admin, await app.NumberedAsync(admin, (await app.PackAsync(admin, order, 4m)).Id, Batch("B")));
        var now = await app.NowAsync(admin, order.Id);
        await app.DocsAsync(admin, d => d.TransitionAsync(order.Id, OrderActions.Complete, now.Revision));
        await app.AgreesAsync(admin, item);
        Assert.Equal(["B"], Assert.Single(await app.OpenAsync(admin, item)).Wanted);
        var row = Assert.Single(await RowsAsync(admin, (await app.BatchAsync(admin, item, "A")).Id));
        Assert.Contains("Gamma", row, StringComparison.Ordinal);
        Assert.Contains(";6;", row.Replace("\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.EndsWith("noch offen", row, StringComparison.Ordinal);
        Assert.Contains("Gamma", Assert.Single(await RowsAsync(admin, (await app.BatchAsync(admin, item, "B")).Id)), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- clients, rights, pages

    [DatabaseFact]
    public async Task Clients_hear_of_the_stock_of_a_batch_and_of_the_kind_of_an_item_when_they_may_read_it()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("CH-1"));
        var batch = await app.BatchAsync(admin, item, "CH-1");
        using var client = app.ClientAs(admin);
        using var stranger = app.ClientAs(TestActors.Person(company.Id, StockModule.Read));
        var (seen, his) = (await ChangesAsync(client, "0"), await ChangesAsync(stranger, "0"));
        Assert.DoesNotContain(his.Changes, c => c.Type == TrackingModule.SetupType);

        await app.ShipAsync(admin, item, 4m, Batch("CH-1"));
        await app.AgreesAsync(admin, item);
        await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch, BestBeforeRequired: true));
        var news = await ChangesAsync(client, seen.Cursor);
        Assert.Contains(news.Changes, c => c.Type == TrackingNames.BatchRecord && c.Id == batch.Id);
        var setup = Assert.Single(news.Changes, c => c.Type == TrackingModule.SetupType);
        Assert.Equal(["bestBeforeRequired", "itemId", "mode", "revision"], setup.Record!.Value.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null).Select(p => p.Name).Order());
        Assert.Equal((item.Id, true), (setup.Record!.Value.GetProperty("itemId").GetGuid(), setup.Record.Value.GetProperty("bestBeforeRequired").GetBoolean()));
        Assert.DoesNotContain((await ChangesAsync(stranger, his.Cursor)).Changes, c => c.Module == ModuleIds.Tracking);

        static async Task<ChangesDto> ChangesAsync(HttpClient client, string since)
        {
            var all = new List<ChangeEntryDto>();
            while (true)
            {
                var part = await client.GetJsonAsync<ChangesDto>("/api/apps/v1/changes?since=" + Uri.EscapeDataString(since));
                all.AddRange(part.Changes);
                since = part.Cursor;
                if (!part.HasMore)
                {
                    return part with { Changes = all };
                }
            }
        }
    }

    [DatabaseFact]
    public async Task Naming_the_last_number_needs_no_right_to_read()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.BookAsync(admin, item, 2m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, item)).MovementId;
        using var writer = app.ClientAs(TestActors.Person(company.Id, TrackingRights.Write));
        using (var part = await writer.PostAsJsonAsync(Api + $"movements/{open}/assign", new { serials = new[] { "W-1" } }))
        {
            Assert.Equal(HttpStatusCode.OK, part.StatusCode);
        }

        using (var rest = await writer.PostAsJsonAsync(Api + $"movements/{open}/assign", new { serials = new[] { "W-2" } }))
        {
            Assert.Equal(HttpStatusCode.NoContent, rest.StatusCode);
        }

        Assert.Empty(await app.OpenAsync(admin, item));
    }

    [DatabaseFact]
    public async Task The_first_setting_of_somebody_else_is_not_overwritten()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.None);
        using var client = app.ClientAs(admin);
        var page = "/tracking/Item?id=" + item.Id;
        Assert.Contains("name=\"Revision\" value=\"0\"", await client.AssertPageAsync(page), StringComparison.Ordinal);
        await app.SetupAsync(admin, item.Id, new TrackingSetupInput(TrackingMode.Batch));
        using var late = await client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = item.Id.ToString(), ["Revision"] = "0", ["Mode"] = "Serial" });
        Assert.Contains("Inzwischen hat jemand etwas ge\u00e4ndert.", WebUtility.HtmlDecode(await late.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.Equal(TrackingMode.Batch, (await app.AsAsync(admin, sp => sp.GetRequiredService<TrackingSetupService>().GetAsync(item.Id)))!.Mode);
    }

    [DatabaseFact]
    public async Task A_client_that_saw_no_setting_yet_overwrites_none()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.None);
        using var client = app.ClientAs(admin);
        var path = Api + "items/" + item.Id;
        var seen = (await client.GetJsonAsync<JsonElement>(path)).GetProperty("revision");
        using (var first = await client.PutAsJsonAsync(path, new { mode = "Batch", revision = seen }))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        }

        using (var second = await client.PutAsJsonAsync(path, new { mode = "Serial", revision = seen }))
        {
            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        }

        Assert.Equal("Batch", (await client.GetJsonAsync<JsonElement>(path)).GetProperty("mode").GetString());
    }

    [DatabaseFact]
    public async Task The_tile_says_what_its_number_counts()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        Assert.Equal((0m, "Nichts l\u00e4uft ab"), await TileAsync());
        await app.ReceiveAsync(admin, item, 2m, Batch("T-1", Today.AddDays(9)));
        Assert.Equal((1m, null), await TileAsync());
        await app.ReceiveAsync(admin, item, 2m, Batch("T-2", Today.AddDays(-1)));
        Assert.Equal((2m, "1 schon abgelaufen"), await TileAsync());

        async Task<(decimal?, string?)> TileAsync()
        {
            var tile = await app.AsAsync(admin, sp => new ExpiringTile(sp.GetRequiredService<BatchService>()).LoadAsync(new TileContext(HomePeriod.Month, Today, Today, Today), default));
            return (tile!.Kpi!.RawValue, tile.Kpi.Note);
        }
    }

    [DatabaseFact]
    public async Task What_is_in_stock_stands_before_what_is_gone_and_blocked_batches_are_all_counted()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        var early = Enumerable.Range(1, 11).Select(i => ($"EARLY-{i:00}", (decimal?)1m, (DateOnly?)Today.AddDays(i))).ToArray();
        await app.ReceiveAsync(admin, item, 11m, Batches(early));
        await app.BookAsync(admin, item, -11m, Batches([.. early.Select(e => (e.Item1, e.Item2, (DateOnly?)null))]));
        await app.ReceiveAsync(admin, item, 2m, Batch("THERE", Today.AddDays(300)));
        foreach (var direction in new[] { false, true })
        {
            var page = await app.BatchesAsync(admin, b => b.ListAsync(ListRequest.Default with
            {
                PageSize = 10, Sort = "bestBefore", Descending = direction, Filters = new Dictionary<string, string> { [TrackingLists.ItemFilter] = item.Id.ToString("D") },
            }));
            Assert.Equal("THERE", page.Items[0].Number);
        }

        using var client = app.ClientAs(admin);
        Assert.Contains("THERE", await client.AssertPageAsync("/tracking/Item?id=" + item.Id), StringComparison.Ordinal);

        // a blocked batch that is gone is in the view, so it is in its number
        await app.BatchesAsync(admin, async b => await b.BlockAsync((await app.BatchAsync(admin, item, "EARLY-01")).Id, "Rueckruf"));
        var blocked = await app.BatchesAsync(admin, b => b.ListAsync(ListRequest.Default with { Filters = new Dictionary<string, string> { [TrackingLists.StateFilter] = "blocked" } }));
        Assert.Equal((1, 1), ((await app.BatchesAsync(admin, b => b.SummaryAsync())).Blocked, blocked.Matching));
    }

    [DatabaseFact]
    public async Task Pages_say_that_a_batch_is_blocked_and_that_none_lies_there()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        using var client = app.ClientAs(admin);
        await app.BookAsync(admin, item, 10m);
        await app.BookAsync(admin, item, -4m);
        await app.DispatchAsync();
        var open = await app.OpenAsync(admin, item);
        var assign = "/tracking/Assign?id=" + open.Single(o => o.Quantity < 0m).MovementId;
        Assert.Contains("Keine Charge auf Lager.", await client.AssertPageAsync(assign), StringComparison.Ordinal);
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open.Single(o => o.Quantity > 0m).MovementId, new AssignmentInput { Batches = [new AssignmentPart("PB-9", 10m, Today.AddDays(12))] }));
        var offered = await client.AssertPageAsync(assign);
        Assert.DoesNotContain("Keine Charge auf Lager.", offered, StringComparison.Ordinal);
        Assert.Contains("value=\"PB-9\"", offered, StringComparison.Ordinal);

        Assert.DoesNotContain("data-expiring-blocked", await client.AssertPageAsync("/tracking/Expiring"), StringComparison.Ordinal);
        var id = (await app.BatchAsync(admin, item, "PB-9")).Id;
        await app.BatchesAsync(admin, b => b.BlockAsync(id, "Bruch"));
        var expiring = await client.AssertPageAsync("/tracking/Expiring");
        Assert.Contains("data-expiring-blocked", expiring, StringComparison.Ordinal);
        Assert.Contains("Gesperrt", expiring, StringComparison.Ordinal);
        Assert.Contains("mat-alert--danger", await client.AssertPageAsync("/tracking/Batches/Details?id=" + id), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static JsonElement Numbered(TrackingMode mode, string number) => mode == TrackingMode.Serial ? Serials(number) : Batch(number);

    private static async Task<IReadOnlyList<DocumentProblemDto>> RefusedAsync(Func<Task> issue) => (await Assert.ThrowsAsync<DocumentProblemsException>(issue)).Problems;

    /// <summary>The text of a booking that is refused at a field of the numbers.</summary>
    private static async Task<string> ReasonAsync(Func<Task> booking)
    {
        var refused = await Assert.ThrowsAnyAsync<BizException>(booking);
        Assert.Equal("extension", refused.Code);
        return MatBiz.Kernel.Texts.Text.In("de", refused.TextKey, [.. refused.Args]);
    }

    private static bool IsInvalid(string html, string field)
    {
        var at = html.IndexOf($"name=\"{field}\"", StringComparison.Ordinal);
        Assert.True(at > 0, field + " is not in the form");
        var (start, end) = (html.LastIndexOf('<', at), html.IndexOf('>', at));
        return html[start..end].Contains("aria-invalid=\"true\"", StringComparison.Ordinal);
    }

    private Task<LineExtensionResult> ValidateAsync(BizActor actor, LineContext line, JsonElement data) =>
        app.AsAsync(actor, sp => ActivatorUtilities.CreateInstance<TrackingLineExtension>(sp).ValidateAsync(line, data, LineStage.Commit, CancellationToken.None));

    private async Task<decimal> OnHandAsync(BizActor actor, ItemDto item) => (await app.AsAsync(actor, sp => sp.GetRequiredService<StockService>().LevelAsync(item.Id)))!.OnHand;

    private Task CountAsync(BizActor actor, ItemDto item, decimal counted, Guid location) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<StockService>().CountAsync(new CountInput { ItemId = item.Id, Counted = counted, LocationId = location }));

    private async Task<IReadOnlyList<string>> RowsAsync(BizActor actor, Guid batch)
    {
        var file = (await app.TraceAsync(actor, t => t.RecipientsCsvAsync(batch)))!.Value;
        return [.. Encoding.UTF8.GetString(file.Content).Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(r => r.TrimEnd('\r'))];
    }

    /// <summary>The services of a scope with another journal.</summary>
    private sealed class Exchanged(IServiceProvider services, IStockJournal journal) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IStockJournal) ? journal : services.GetService(serviceType);
    }

    /// <summary>The journal of an item that is booked just before its stock is looked at, once.</summary>
    private sealed class LateJournal(IStockJournal journal, Func<Task> book) : IStockJournal
    {
        public bool Booked { get; private set; }

        public bool Available => journal.Available;

        public bool LeavesWithOrder => journal.LeavesWithOrder;

        public async Task<StockPosition> PositionAsync(Guid itemId, CancellationToken ct = default)
        {
            if (!Booked)
            {
                Booked = true;
                await book();
            }

            return await journal.PositionAsync(itemId, ct);
        }

        public Task<IReadOnlyList<StockJournalEntry>> AfterAsync(Guid itemId, long sequence, int max, CancellationToken ct = default) => journal.AfterAsync(itemId, sequence, max, ct);
    }
}
