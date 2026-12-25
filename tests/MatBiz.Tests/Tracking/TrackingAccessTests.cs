using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Todos;
using MatBiz.Sales;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Sales.DeliveryKit;
using static MatBiz.Tests.Tracking.TrackingFactory;

namespace MatBiz.Tests.Tracking;

/// <summary>Rights, companies, the module switched off, the API and the pages of serial numbers and batches (E-02).</summary>
[Collection(TrackingCollection.Name)]
public sealed class TrackingAccessTests(TrackingFactory app)
{
    private const string Api = TrackingFactory.Api;

    private static readonly DateOnly Today = new(2026, 6, 15);

    [DatabaseFact]
    public async Task Reading_is_not_writing_and_a_document_is_shown_only_to_whoever_may_read_it()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 10m, Batch("RB-1"));
        await app.ShipAsync(admin, item, 4m, Batch("RB-1"));
        await app.BookAsync(admin, item, 1m);
        await app.DispatchAsync();
        var batch = await app.BatchAsync(admin, item, "RB-1");
        var open = Assert.Single(await app.OpenAsync(admin, item)).MovementId;

        var nobody = TestActors.Person(company.Id, "stock.read");
        Assert.Equal("forbidden", await CodeAsync(() => app.BatchesAsync(nobody, b => b.GetAsync(batch.Id))));
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(nobody, t => t.TraceBatchAsync(batch.Id))));
        Assert.Equal("forbidden", await CodeAsync(() => app.AssignmentsAsync(nobody, a => a.OpenAsync())));
        Assert.Equal("forbidden", await CodeAsync(() => app.SerialsAsync(nobody, s => s.ListAsync(ListRequest.Default))));

        var reader = TestActors.Person(company.Id, TrackingRights.Read, KernelRights.TransferExport);
        Assert.Equal("forbidden", await CodeAsync(() => app.SetupAsync(reader, item.Id, new TrackingSetupInput(TrackingMode.Batch))));
        Assert.Equal("forbidden", await CodeAsync(() => app.BatchesAsync(reader, b => b.SaveAsync(new BatchInput { ItemId = item.Id, Number = "RB-2" }))));
        Assert.Equal("forbidden", await CodeAsync(() => app.BatchesAsync(reader, b => b.BlockAsync(batch.Id, "x"))));
        Assert.Equal("forbidden", await CodeAsync(() => app.AssignmentsAsync(reader, a => a.AssignAsync(open, new AssignmentInput { Batches = [new AssignmentPart("RB-1", 1m)] }))));

        // neither the number nor the customer of a document, and no short list of recipients
        var trace = (await app.TraceAsync(reader, t => t.TraceBatchAsync(batch.Id)))!;
        Assert.True(trace.HasHidden);
        Assert.All(trace.Issued.Concat(trace.Received), s => Assert.Equal((null, null, null, null, null), (s.DocumentId, s.DocumentNumber, s.DocumentType, s.ContactId, s.ContactName)));
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(reader, t => t.RecipientsCsvAsync(batch.Id))));
        var seller = TestActors.Person(company.Id, TrackingRights.Read, SalesModule.DeliveriesRead);
        Assert.Equal("Marina", Assert.Single((await app.TraceAsync(seller, t => t.TraceBatchAsync(batch.Id)))!.Issued).ContactName);
        Assert.Equal("forbidden", await CodeAsync(() => app.TraceAsync(seller, t => t.RecipientsCsvAsync(batch.Id))));

        // blocking is a right of its own
        var writer = TestActors.Person(company.Id, TrackingRights.Read, TrackingRights.Write);
        Assert.Equal("forbidden", await CodeAsync(() => app.BatchesAsync(writer, b => b.BlockAsync(batch.Id, "x"))));
        await app.AssignmentsAsync(writer, a => a.AssignAsync(open, new AssignmentInput { Batches = [new AssignmentPart("RB-1", 1m)] }));
        await app.AgreesAsync(admin, item);

        using var client = app.ClientAs(reader);
        foreach (var page in new[] { $"/tracking/Batches/Edit?id={batch.Id}", $"/tracking/Batches/Block?id={batch.Id}", $"/tracking/Assign?id={open}" })
        {
            using var refused = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task Another_company_sees_and_changes_nothing()
    {
        var (_, admin) = await app.CompanyAsync("Eins");
        var (_, other) = await app.CompanyAsync("Zwei");
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 1m, Serials("K-1"));
        await app.BookAsync(admin, item, 1m);
        await app.DispatchAsync();
        var serial = await app.SerialAsync(admin, item, "K-1");
        var open = Assert.Single(await app.OpenAsync(admin, item)).MovementId;

        Assert.Null(await app.SerialsAsync(other, s => s.GetAsync(serial.Id)));
        Assert.Empty(await app.SerialsAsync(other, s => s.FindAsync("K-1")));
        Assert.Null(await app.TraceAsync(other, t => t.TraceSerialAsync(serial.Id)));
        Assert.Empty(await app.OpenAsync(other, item));
        Assert.Equal("not_found", await CodeAsync(() => app.AssignmentsAsync(other, a => a.AssignAsync(open, new AssignmentInput { Serials = ["K-2"] }))));

        // the same number is another one there
        var own = await app.ItemAsync(other, TrackingMode.Serial);
        await app.ReceiveAsync(other, own, 1m, Serials("K-1"));
        await app.AgreesAsync(other, own);
        await app.AgreesAsync(admin, item);
        Assert.NotEqual(serial.Id, (await app.SerialAsync(other, own, "K-1")).Id);
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_nothing_and_its_data_stay()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch);
        await app.ReceiveAsync(admin, item, 3m, Batch("OFF-1"));
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/tracking/Batches");
        await app.SwitchOffAsync(admin, ModuleIds.Tracking);
        using (var list = await client.GetAsync(new Uri(Api + "batches", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.NotFound, "module_off"), (list.StatusCode, (await DocumentsKit.ProblemAsync(list)).GetProperty("code").GetString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/tracking/Batches", UriKind.Relative))).StatusCode);

        // goods still come and go without numbers, and no line asks for any
        await app.BookReceiptAsync(admin, await app.ArrivingAsync(admin, (item, 1m)));
        await app.DispatchAsync();
        await app.EnableAsync(admin);
        await app.AgreesAsync(admin, item);
        Assert.Equal(3m, (await app.BatchAsync(admin, item, "OFF-1")).OnHand);
        Assert.Equal(1m, Assert.Single(await app.OpenAsync(admin, item)).Quantity);
    }

    [DatabaseFact]
    public async Task The_api_does_what_the_pages_do()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.None);
        using var client = app.ClientAs(admin);
        using (var set = await client.PutAsJsonAsync(Api + $"items/{item.Id}", new { mode = "Batch", bestBeforeRequired = true, warnDays = 10 }))
        {
            var setup = await ReadAsync<TrackingSetupDto>(set);
            Assert.Equal((TrackingMode.Batch, 10), (setup.Mode, setup.WarnDays));
        }

        var key = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
        {
            using var made = await client.PostAsJsonAsync(Api + "batches", new { id = key, itemId = item.Id, number = "API-1", bestBefore = Today.AddDays(5) });
            Assert.True(made.IsSuccessStatusCode, made.StatusCode.ToString());
            Assert.Equal(key, (await ReadAsync<BatchDto>(made)).Id);
        }

        using (var twice = await client.PostAsJsonAsync(Api + "batches", new { itemId = item.Id, number = "API-1", bestBefore = Today }))
        {
            Assert.Equal((HttpStatusCode)422, twice.StatusCode);
            Assert.Equal("tracking_batch_exists", (await DocumentsKit.ProblemAsync(twice)).GetProperty("code").GetString());
        }

        await app.BookAsync(admin, item, 6m);
        await app.DispatchAsync();
        var open = Assert.Single((await GetAsync<PageResult<OpenAssignmentDto>>(client, "open?item=" + item.Id)).Items);
        using (var part = await client.PostAsJsonAsync(Api + $"movements/{open.MovementId}/assign", new { batches = new[] { new { number = "API-1", quantity = 4 } } }))
        {
            Assert.Equal(2m, (await ReadAsync<OpenAssignmentDto>(part)).Quantity);
        }

        using (var rest = await client.PostAsJsonAsync(Api + $"movements/{open.MovementId}/assign", new { batches = new[] { new { number = "API-1", quantity = 2 } } }))
        {
            Assert.Equal(HttpStatusCode.NoContent, rest.StatusCode);
        }

        await app.AgreesAsync(admin, item);
        Assert.Equal((6m, true), (Assert.Single(await GetAsync<List<BatchDto>>(client, "expiring")) is var b ? (b.OnHand, b.IsExpiring) : default));
        var suggestion = await GetAsync<AssignmentSuggestionDto>(client, $"suggest?item={item.Id}&quantity=8");
        Assert.Equal((6m, 2m), (Assert.Single(suggestion.Batches).Quantity, suggestion.Missing));

        using (var blocked = await client.PostAsJsonAsync(Api + $"batches/{key}/block", new { reason = "Rueckruf" }))
        {
            Assert.True((await ReadAsync<BatchDto>(blocked)).IsBlocked);
        }

        Assert.Empty((await GetAsync<AssignmentSuggestionDto>(client, $"suggest?item={item.Id}&quantity=8")).Batches);
        using (var released = await client.PostAsync(new Uri(Api + $"batches/{key}/unblock", UriKind.Relative), null))
        {
            Assert.False((await ReadAsync<BatchDto>(released)).IsBlocked);
        }

        Assert.Equal(6m, Assert.Single((await GetAsync<TraceDto>(client, $"batches/{key}/trace")).Received).Quantity);
        using (var file = await client.GetAsync(new Uri(Api + $"batches/{key}/recipients", UriKind.Relative)))
        {
            Assert.Equal("text/csv", file.Content.Headers.ContentType?.MediaType);
            Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(Api + $"batches/{Guid.NewGuid()}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri(Api + $"serials/{Guid.NewGuid()}/trace", UriKind.Relative))).StatusCode);
    }

    [DatabaseFact]
    public async Task What_expires_first_is_proposed_first_and_never_what_is_blocked_or_over()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true);
        await app.ReceiveAsync(admin, item, 40m, Batches(("LATE", 10m, Today.AddDays(90)), ("SOON", 10m, Today.AddDays(9)), ("OVER", 10m, Today.AddDays(-2)), ("STOP", 10m, Today.AddDays(1))));
        await app.BatchesAsync(admin, async b => await b.BlockAsync((await app.BatchAsync(admin, item, "STOP")).Id, "Bruch"));
        var proposed = await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 15m));
        Assert.Equal([("SOON", 10m), ("LATE", 5m)], proposed.Batches.Select(p => (p.Number, p.Quantity)));
        await app.SetAsync(company.Id, "tracking.suggestEarliest", "false");
        Assert.Equal("LATE", (await app.AssignmentsAsync(admin, a => a.SuggestAsync(item.Id, null, 15m))).Batches[0].Number);
        Assert.Equal(["OVER", "STOP", "SOON"], (await app.BatchesAsync(admin, b => b.ExpiringAsync())).Select(b => b.Number));

        // told once for each batch, and only for what is there
        await app.BatchesAsync(admin, async b => await b.NotifyExpiringAsync(CancellationToken.None));
        await app.BatchesAsync(admin, async b => await b.NotifyExpiringAsync(CancellationToken.None));
        var told = await app.EventsAsync<TrackingNumberEvent>(company.Id, TrackingEvents.BatchExpiring);
        Assert.Equal(told.Count, told.Select(t => t.Id).Distinct().Count());
        Assert.Contains(told, t => t.Number == "SOON");
        Assert.DoesNotContain(told, t => t.Number == "LATE");
    }

    [DatabaseFact]
    public async Task The_pages_show_lists_forms_and_the_way_of_a_number()
    {
        var (_, admin) = await app.CompanyAsync();
        var (serial, batch) = (await app.ItemAsync(admin, TrackingMode.Serial), await app.ItemAsync(admin, TrackingMode.Batch, bestBefore: true));
        using var client = app.ClientAs(admin);
        foreach (var page in new[] { "/tracking/Batches", "/tracking/Serials", "/tracking/Open", "/tracking/Expiring", "/tracking/Batches/Edit" })
        {
            await client.AssertPageAsync(page);
        }

        await app.ReceiveAsync(admin, serial, 2m, Serials("PG-1", "PG-2"));
        await app.ReceiveAsync(admin, batch, 9m, Batch("PB-1", Today.AddDays(12)));
        await app.ShipAsync(admin, serial, 1m, Serials("PG-2"));
        var id = (await app.BatchAsync(admin, batch, "PB-1")).Id;
        Assert.Contains("PB-1", await client.AssertPageAsync("/tracking/Batches"), StringComparison.Ordinal);
        Assert.Contains("PB-1", await client.AssertPageAsync("/tracking/Expiring"), StringComparison.Ordinal);
        Assert.Contains("PG-1", await client.AssertPageAsync("/tracking/Serials?item=" + serial.Id), StringComparison.Ordinal);
        Assert.Contains("Marina", await client.AssertPageAsync("/tracking/Serials/Details?id=" + (await app.SerialAsync(admin, serial, "PG-2")).Id), StringComparison.Ordinal);
        Assert.Contains("HiFi-Versand", await client.AssertPageAsync("/tracking/Batches/Details?id=" + id), StringComparison.Ordinal);
        Assert.Contains("PG-1", await client.AssertPageAsync("/tracking/Item?id=" + serial.Id), StringComparison.Ordinal);

        // block with a reason, release
        var block = $"/tracking/Batches/Block?id={id}";
        using (var refused = await client.PostFormAsync(block, new Dictionary<string, string> { ["Id"] = id.ToString(), ["Reason"] = " " }))
        {
            Assert.Contains("Schreib den Grund dazu.", WebUtility.HtmlDecode(await refused.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        using (var done = await client.PostFormAsync(block, new Dictionary<string, string> { ["Id"] = id.ToString(), ["Reason"] = "Bruch" }))
        {
            Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);
        }

        var details = $"/tracking/Batches/Details?id={id}";
        Assert.Contains("Gesperrt: Bruch", await client.AssertPageAsync(details), StringComparison.Ordinal);
        using (var free = await client.PostFormAsync(details, new Dictionary<string, string> { ["Revision"] = (await app.BatchAsync(admin, batch, "PB-1")).Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) }, details + "&handler=Unblock"))
        {
            Assert.Equal(HttpStatusCode.Redirect, free.StatusCode);
        }

        Assert.False((await app.BatchAsync(admin, batch, "PB-1")).IsBlocked);

        // a movement that waits has a page of its own; the second row takes the rest
        await app.BookAsync(admin, batch, -4m);
        await app.DispatchAsync();
        var open = Assert.Single(await app.OpenAsync(admin, batch)).MovementId;
        Assert.Contains(open.ToString(), await client.AssertPageAsync("/tracking/Open"), StringComparison.Ordinal);
        using (var named = await client.PostFormAsync($"/tracking/Assign?id={open}", new Dictionary<string, string> { ["Id"] = open.ToString(), ["Batches[0].Number"] = "PB-1", ["Batches[0].Quantity"] = "" }))
        {
            Assert.Equal("/tracking/Open", named.Headers.Location?.ToString());
        }

        await app.AgreesAsync(admin, batch);
        Assert.Equal(5m, (await app.BatchAsync(admin, batch, "PB-1")).OnHand);
    }

    [DatabaseFact]
    public async Task Goods_that_need_numbers_lead_from_all_arrived_to_a_draft()
    {
        var (_, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        var order = await app.PlacedAsync(admin, await app.SupplierAsync(admin), (item, 2m));
        using var client = app.ClientAs(admin);
        var page = $"/purchasing/Receive?id={order.Id}";
        using var answer = await client.PostFormAsync(page, new Dictionary<string, string> { ["ReceiptDate"] = "2026-06-15" });
        var target = answer.Headers.Location?.ToString();
        Assert.StartsWith("/purchasing/Receipts/Edit?id=", target, StringComparison.Ordinal);
        Assert.Contains("Trag bei den Positionen noch die Nummern ein", await client.AssertPageAsync(target!), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task What_waits_is_one_point_to_do_and_numbers_are_found_by_the_search()
    {
        var (company, admin) = await app.CompanyAsync();
        var item = await app.ItemAsync(admin, TrackingMode.Serial);
        await app.ReceiveAsync(admin, item, 1m, Serials("FIND-4711"));
        await app.BookAsync(admin, item, 1m);
        await app.DispatchAsync();
        var found = await app.AsAsync(admin, sp => sp.GetRequiredService<ISearch>().SearchAsync("4711"));
        Assert.Equal("FIND-4711", Assert.Single(Assert.Single(found.Groups, g => g.Type == TrackingNames.SerialRecord).Items).Title);

        Assert.Equal("Nummern f\u00fcr 1 Buchung nachtragen", Assert.Single(await WaitingAsync()).Title);
        var open = Assert.Single(await app.OpenAsync(admin, item)).MovementId;
        await app.AssignmentsAsync(admin, a => a.AssignAsync(open, new AssignmentInput { Serials = ["FIND-4712"] }));
        Assert.Empty(await WaitingAsync());

        async Task<IReadOnlyList<TodoDto>> WaitingAsync()
        {
            await app.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company.Id);
            return [.. (await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items.Where(t => t.Module == ModuleIds.Tracking)];
        }
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path)
    {
        using var answer = await client.GetAsync(new Uri(Api + path, UriKind.Relative));
        return await ReadAsync<T>(answer);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage answer)
    {
        Assert.True(answer.IsSuccessStatusCode, answer.StatusCode + " " + await answer.Content.ReadAsStringAsync());
        return (await answer.Content.ReadFromJsonAsync<T>(PageKit.Json))!;
    }
}

/// <summary>Serial numbers and batches of the demo „Klangwerk" (E-02).</summary>
public sealed class TrackingDemoTests
{
    [DatabaseFact]
    public async Task The_demo_has_serial_numbers_and_a_cable_in_batches_and_a_second_run_changes_nothing()
    {
        await using var app = new BizFactory();
        var seeder = app.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var (batches, serials) = await CountAsync();
        Assert.Equal((2, 7), (batches, serials));
        await seeder.RunAsync();
        Assert.Equal((batches, serials), await CountAsync());

        async Task<(int Batches, int Serials)> CountAsync() => (
            (await app.AsAsync(admin, sp => sp.GetRequiredService<BatchService>().ListAsync(ListRequest.Default))).Total,
            (await app.AsAsync(admin, sp => sp.GetRequiredService<SerialService>().ListAsync(ListRequest.Default))).Total);
    }
}
