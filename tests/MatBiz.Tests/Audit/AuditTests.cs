using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using MatBiz.Web.Audit;
using MatBiz.Web.Pages.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatBiz.Tests.Audit;

/// <summary>
/// The audit log (K-14): every change of a record leaves an entry with old and new values in the transaction of the change; the entries are
/// never changed; a company sees only its own; the page, the API and the history of a record read them.
/// </summary>
public sealed class AuditTests(AuditFactory app) : IClassFixture<AuditFactory>
{
    private const string OrderType = TestOrderLine.OrderType;

    [DatabaseFact]
    public async Task A_change_is_audited_with_old_and_new_values()
    {
        var company = AuditFactory.NewCompany();
        var a = TestActors.Admin(company);
        var due = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        var now = app.Clock.GetUtcNow();

        var id = await app.OrdersAsync(a, async (db, _) =>
        {
            var order = new TestOrder { Name = "Erste", Amount = 12.5m, DueDate = due };
            db.TestOrder.Add(order);
            await db.SaveChangesAsync();
            return order.AppId;
        });
        await app.OrdersAsync(a, async (db, _) =>
        {
            var order = await db.TestOrder.SingleAsync(o => o.AppId == id);
            order.Name = "Zweite";
            order.Amount = 99.95m;
            order.DueDate = null;
            await db.SaveChangesAsync();
            return true;
        });
        await app.OrdersAsync(a, async (db, _) =>
        {
            db.TestOrder.Remove(await db.TestOrder.SingleAsync(o => o.AppId == id));
            return await db.SaveChangesAsync();
        });

        var history = await app.HistoryAsync(a, new RecordRef(OrderType, id));

        Assert.Equal(["deleted", "updated", "created"], history.Items.Select(e => e.Action));
        Assert.All(history.Items, e =>
        {
            Assert.Equal(("audittest", "Test Admin"), (e.Source, e.ActorName));
            Assert.Equal(new RecordRef(OrderType, id), e.Record);
            Assert.Equal(e.Record, e.Root);
            Assert.Equal(now, e.OccurredUtc);
        });
        var created = history.Items[2].Changes.ToDictionary(c => c.Field, c => (c.Old, c.New));
        Assert.Equal(
            new Dictionary<string, (string?, string?)> { ["Name"] = (null, "Erste"), ["Amount"] = (null, "12.5"), ["DueDate"] = (null, "2026-07-01T00:00:00.0000000Z") },
            created);
        var updated = history.Items[1].Changes.ToDictionary(c => c.Field, c => (c.Old, c.New));
        Assert.Equal(
            new Dictionary<string, (string?, string?)> { ["Name"] = ("Erste", "Zweite"), ["Amount"] = ("12.50", "99.95"), ["DueDate"] = ("2026-07-01T00:00:00.0000000Z", null) },
            updated);
        Assert.Empty(history.Items[0].Changes);

        // the rows themselves: company, person, correlation, the root of a record without one is itself
        var rows = await app.RowsAsync(id);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal((company, TestActors.AdminId, OrderType, id), (r.CompanyId!.Value, r.ActorId!.Value, r.RootType!, r.RootId!.Value)));
        Assert.All(rows, r => Assert.False(string.IsNullOrEmpty(r.CorrelationId)));
        Assert.Null(rows[2].Changes);

        // from generation 2 (A_delete_is_soft_audited_and_published): a delete through a module's service is soft and audited
        var note = await app.AsAsync(a, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Wird gelöscht", null), null));
        await app.AsAsync(a, sp => sp.GetRequiredService<SampleService>().DeleteAsync(note.Id, note.Revision));
        var noteRows = await app.RowsAsync(note.Id);
        Assert.Equal(["created", "deleted"], noteRows.Select(r => r.Action));
        Assert.All(noteRows, r => Assert.Equal(("sample", "sample.note"), (r.Source, r.RecordType!)));
        Assert.Contains("Wird gelöscht", noteRows[0].Changes, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_property_marked_NoAudit_never_reaches_the_log()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var id = await NewOrderAsync(a, "Mit Geheimnis", o => o.Secret = "geheim-1");
        await ChangeOrderAsync(a, id, o => o.Secret = "geheim-2");
        await ChangeOrderAsync(a, id, o => (o.Secret, o.Name) = ("geheim-3", "Anderer Name"));

        var rows = await app.RowsAsync(id);

        // the change of the secret alone is a change without fields; the secret is in no row
        Assert.Equal(["created", "updated", "updated"], rows.Select(r => r.Action));
        Assert.Null(rows[1].Changes);
        Assert.All(rows, r => Assert.DoesNotContain("geheim", r.Changes ?? string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain("Secret", rows[2].Changes, StringComparison.Ordinal);
        Assert.Contains("Anderer Name", rows[2].Changes, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Values_longer_than_500_characters_are_cut()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var id = await NewOrderAsync(a, "Lang", o => o.Note = new string('a', 800));
        await ChangeOrderAsync(a, id, o => o.Note = new string('b', 501));

        var history = await app.HistoryAsync(a, new RecordRef(OrderType, id));

        var created = Assert.Single(history.Items[1].Changes, c => c.Field == "Note");
        var updated = Assert.Single(history.Items[0].Changes, c => c.Field == "Note");
        Assert.Equal(new string('a', 500), created.New);
        Assert.Equal((new string('a', 500), new string('b', 500)), (updated.Old, updated.New));
    }

    [DatabaseFact]
    public async Task A_change_that_is_rolled_back_leaves_no_entry()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());

        // in the caller's transaction: the entry is there before the commit, and gone with the rollback
        var id = await app.OrdersAsync(a, async (db, _) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            var order = new TestOrder { Name = "Zurück" };
            db.TestOrder.Add(order);
            await db.SaveChangesAsync();
            await using (var command = db.Database.GetDbConnection().CreateCommand())
            {
                command.Transaction = transaction.GetDbTransaction();
                command.CommandText = $"SELECT count(*) FROM kernel.\"AuditLog\" WHERE \"RecordId\" = '{order.AppId}'";
                Assert.Equal(1L, await command.ExecuteScalarAsync());
            }

            await transaction.RollbackAsync();
            return order.AppId;
        });

        // a save that fails (a second order with the same app id): nothing of it stays, the entry of the first neither
        var twin = Guid.NewGuid();
        await Assert.ThrowsAsync<BizException>(() => app.OrdersAsync(a, async (db, _) =>
        {
            db.TestOrder.Add(new TestOrder { AppId = twin, Name = "Eins" });
            db.TestOrder.Add(new TestOrder { AppId = twin, Name = "Zwei" });
            return await db.SaveChangesAsync();
        }));

        Assert.Empty(await app.RowsAsync(id));
        Assert.Empty(await app.RowsAsync(twin));
    }

    [DatabaseFact]
    public async Task The_history_of_a_record_includes_its_children()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());

        // the order and its lines in one save: the lines name the order's new app id
        var (orderId, lineId) = await app.OrdersAsync(a, async (db, _) =>
        {
            var order = new TestOrder { Name = "Mit Positionen" };
            order.Lines.Add(new TestOrderLine { Text = "Verstärker" });
            order.Lines.Add(new TestOrderLine { Text = "Kabel" });
            db.TestOrder.Add(order);
            await db.SaveChangesAsync();
            return (order.AppId, order.Lines[0].AppId);
        });
        await app.OrdersAsync(a, async (db, _) =>
        {
            var line = await db.TestOrderLine.Include(l => l.Order).SingleAsync(l => l.AppId == lineId);
            line.Text = "Röhrenverstärker";
            return await db.SaveChangesAsync();
        });

        var history = await app.HistoryAsync(a, new RecordRef(OrderType, orderId));
        var count = await app.AsAsync(a, sp => sp.GetRequiredService<AuditTrail>().CountAsync(new RecordRef(OrderType, orderId)));

        Assert.Equal(4, count);
        Assert.Equal(4, history.Matching);
        Assert.All(history.Items, e => Assert.Equal(new RecordRef(OrderType, orderId), e.Root));
        Assert.Equal(3, history.Items.Count(e => e.Record!.Type == "audittest.testOrderLine"));
        var changed = history.Items[0];
        Assert.Equal(("updated", new RecordRef("audittest.testOrderLine", lineId)), (changed.Action, changed.Record));
        Assert.Equal(("Text", "Verstärker", "Röhrenverstärker"), (changed.Changes[0].Field, changed.Changes[0].Old, changed.Changes[0].New));

        // the line is no main record: its own history is empty
        Assert.Empty((await app.HistoryAsync(a, new RecordRef("audittest.testOrderLine", lineId))).Items);
    }

    [DatabaseFact]
    public async Task The_log_cannot_be_changed_or_deleted()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var id = await NewOrderAsync(a, "Fest");

        foreach (var delete in new[] { false, true })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.AsAsync(TestActors.System(null), async sp =>
            {
                var kernel = sp.GetRequiredService<KernelDbContext>();
                var row = await kernel.Set<AuditLog>().SingleAsync(r => r.RecordId == id);
                if (delete)
                {
                    kernel.Remove(row);
                }
                else
                {
                    row.Action = "deleted";
                }

                return await kernel.SaveChangesAsync();
            }));
        }

        var rows = await app.RowsAsync(id);
        Assert.Equal("created", Assert.Single(rows).Action);
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_the_entries()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var b = TestActors.Admin(AuditFactory.NewCompany());
        var id = await NewOrderAsync(a, "Nur A");
        await app.AsAsync(a, sp => sp.GetRequiredService<IAuditLog>().WriteAsync("export", new RecordRef(OrderType, id), "Export von A"));
        var record = new RecordRef(OrderType, id);

        Assert.Equal(2, (await app.HistoryAsync(a, record)).Matching);
        Assert.Empty((await app.HistoryAsync(b, record)).Items);
        Assert.Equal(0, await app.AsAsync(b, sp => sp.GetRequiredService<AuditTrail>().CountAsync(record)));
        var search = await app.AsAsync(b, sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery(Search: id.ToString())));
        Assert.Empty(search.Items);
        Assert.DoesNotContain(
            (await app.AsAsync(b, sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery(Page: new PageQuery(1, PageQuery.MaxPageSize))))).Items,
            e => e.Record?.Id == id || e.Summary == "Export von A");

        // nor through the API or the page
        var fromB = await app.ClientAs(b).GetJsonAsync<PageResult<AuditEntryDto>>($"/api/apps/v1/audit/records/{OrderType}/{id}");
        var fromA = await app.ClientAs(a).GetJsonAsync<PageResult<AuditEntryDto>>($"/api/apps/v1/audit/records/{OrderType}/{id}");
        Assert.Empty(fromB.Items);
        Assert.Equal(["export", "created"], fromA.Items.Select(e => e.Action));
        Assert.DoesNotContain("Export von A", await app.ClientAs(b).TextAsync("/Settings/Audit"), StringComparison.Ordinal);
        Assert.Contains("Export von A", await app.ClientAs(a).TextAsync("/Settings/Audit"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task An_entry_without_a_change_of_data_never_fails_the_caller()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var record = new RecordRef("sample.note", Guid.NewGuid());

        await app.AsAsync(a, sp => sp.GetRequiredService<IAuditLog>().WriteAsync("issued", record, "Ausgestellt"));
        await app.AsAsync(a, sp => sp.GetRequiredService<IAuditLog>().WriteAsync("signin"));

        var row = Assert.Single(await app.RowsAsync(record.Id));
        Assert.Equal(("sample", "issued", "Ausgestellt", "sample.note", record.Id), (row.Source, row.Action, row.Summary!, row.RootType!, row.RootId!.Value));
        var signin = await app.AsAsync(a, sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery(Kind: AuditQuery.OtherKind, Source: "kernel")));
        Assert.Equal(("signin", null), (Assert.Single(signin.Items).Action, signin.Items[0].Record));

        // a database that is not there: logged, not thrown
        var broken = new AuditLogWriter(new BrokenHost(a), new BizDataOptions(), NullLogger<AuditLogWriter>.Instance);
        await broken.WriteAsync("signin");
    }

    // ------------------------------------------------------------------------------------------------------------- page and API

    [DatabaseFact]
    public async Task The_page_answers_403_without_the_right()
    {
        var company = AuditFactory.NewCompany();
        foreach (var actor in new[] { TestActors.Nobody, TestActors.Person(company), TestActors.Person(company, "kernel.other") })
        {
            // nobody is led to the sign-in first (K-03) and gets 401 from the client API (K-16); a person without the right gets 403
            using var page = await app.ClientAs(actor).GetAsync(new Uri("/Settings/Audit", UriKind.Relative));
            using var api = await app.ClientAs(actor).GetAsync(new Uri("/api/apps/v1/audit", UriKind.Relative));
            using var history = await app.ClientAs(actor).GetAsync(new Uri($"/api/apps/v1/audit/records/{OrderType}/{Guid.NewGuid()}", UriKind.Relative));
            Assert.Equal(
                actor.PersonId is null
                    ? (HttpStatusCode.Redirect, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized)
                    : (HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden),
                (page.StatusCode, api.StatusCode, history.StatusCode));
        }

        await Assert.ThrowsAsync<Contracts.BizException>(() =>
            app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<AuditTrail>().SearchAsync(new AuditQuery())));
    }

    [DatabaseFact]
    public async Task The_page_searches_filters_and_pages()
    {
        var company = AuditFactory.NewCompany();
        var reader = TestActors.Person(company, KernelRights.AuditRead);
        var admin = TestActors.Admin(company);
        var first = await NewOrderAsync(admin, "Plattenspieler");
        for (var i = 0; i < 54; i++)
        {
            await ChangeOrderAsync(admin, first, o => o.Amount += 1);
        }

        app.Clock.Advance(TimeSpan.FromDays(2));
        var late = await NewOrderAsync(admin, "Lautsprecher");
        await app.AsAsync(admin, sp => sp.GetRequiredService<IAuditLog>().WriteAsync("export", null, "Kontakte exportiert"));
        var client = app.ClientAs(reader);

        // everything: 57 entries, 50 on the first page, a pager to the second
        var all = await client.AssertPageAsync("/Settings/Audit", "Audit-Log");
        Assert.Contains("57 Einträge", all, StringComparison.Ordinal);
        Assert.Contains("href=\"/Settings/Audit?page=2\"", all, StringComparison.Ordinal);
        Assert.Contains("Kontakte exportiert", all, StringComparison.Ordinal);
        var second = await client.AssertPageAsync("/Settings/Audit?page=2");
        Assert.Contains("angelegt", second, StringComparison.Ordinal);

        // the search by person, by record and by correlation id; the filters
        Assert.Contains("57 Einträge", await client.TextAsync("/Settings/Audit?q=Test+Admin"), StringComparison.Ordinal);
        Assert.Contains("1 von 57 Einträge", await client.TextAsync($"/Settings/Audit?q={late}"), StringComparison.Ordinal);
        Assert.Contains("55 von 57 Einträge", await client.TextAsync($"/Settings/Audit?q={first}"), StringComparison.Ordinal);
        Assert.Contains("54 von 57 Einträge", await client.TextAsync("/Settings/Audit?kind=updated"), StringComparison.Ordinal);
        Assert.Contains("1 von 57 Einträge", await client.TextAsync("/Settings/Audit?kind=other&source=kernel"), StringComparison.Ordinal);
        Assert.Contains("2 von 57 Einträge", await client.TextAsync("/Settings/Audit?period=day"), StringComparison.Ordinal);
        var nothing = await client.TextAsync("/Settings/Audit?q=gibt-es-nicht");
        Assert.Contains("Keine Einträge", nothing, StringComparison.Ordinal);

        // the changed fields unfold under an entry, with the old and the new value
        var changed = await client.TextAsync($"/Settings/Audit?q={first}&kind=updated");
        Assert.Contains("1 Feld geändert", changed, StringComparison.Ordinal);
        Assert.Contains("<dt>Amount</dt>", changed, StringComparison.Ordinal);

        // the API: the same search as JSON
        var api = await client.GetJsonAsync<PageResult<AuditEntryDto>>($"/api/apps/v1/audit?q={late}");
        Assert.Equal(("created", new RecordRef(OrderType, late)), (Assert.Single(api.Items).Action, api.Items[0].Record));
    }

    [DatabaseFact]
    public async Task The_history_shows_old_and_new_with_the_names_of_the_fields()
    {
        var a = TestActors.Admin(AuditFactory.NewCompany());
        var client = app.ClientAs(a);
        var note = await app.AsAsync(a, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, "Alter Titel", null), null));
        await app.AsAsync(a, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(note.Id, "Neuer Titel", null), note.Revision));

        var page = await client.AssertPageAsync($"/sample/Edit?id={note.Id}");

        Assert.Contains("<ol class=\"mat-timeline\">", page, StringComparison.Ordinal);
        Assert.Contains("<dt>Titel</dt>", page, StringComparison.Ordinal);
        Assert.Contains("<dd><span class=\"mat-muted\">Alter Titel</span> → <span>Neuer Titel</span></dd>", page, StringComparison.Ordinal);
        Assert.Matches("<strong>geändert</strong>\\s*<span class=\"mat-muted\">Test Admin</span>", page);

        // a new record changed nothing: its values alone, counted as such
        Assert.Contains("<dd>Alter Titel</dd>", page, StringComparison.Ordinal);
        Assert.Matches("<summary>(1 Angabe|\\d+ Angaben)<", page);

        // in English, the name of the field in English; a field without a text keeps its name
        var english = await app.AsAsync(a with { Language = "en" }, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(SampleService.RecordType, note.Id)));
        Assert.Equal("Title", english.Items[0].Changes[0].Label);
        Assert.Equal("Name", AuditTrail.FieldLabel(OrderType, "Name", "de"));
    }

    /// <summary>The keys the page makes at run time (<c>"audit.Action." + action</c>) are all in the catalogue, in German and English.</summary>
    [Fact]
    public void Keys_built_at_run_time_exist()
    {
        var texts = Kernel.Texts.TextCatalog.Entries(typeof(AuditView).Assembly).Select(e => (e.Key, e.Language)).ToHashSet();
        foreach (var keys in new[]
        {
            AuditView.KnownActions.Select(a => "audit.Action." + a).ToList(), AuditModel.Kinds.Select(k => "audit.Kind." + k).ToList(),
            AuditModel.Periods.Keys.Select(p => "audit.Period." + p).ToList(),
        })
        {
            Assert.NotEmpty(keys);
            Assert.All(keys, key => Assert.True(texts.Contains((key, "de")) && texts.Contains((key, "en")), key));
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private Task<Guid> NewOrderAsync(BizActor actor, string name, Action<TestOrder>? set = null) =>
        app.OrdersAsync(actor, async (db, _) =>
        {
            var order = new TestOrder { Name = name };
            set?.Invoke(order);
            db.TestOrder.Add(order);
            await db.SaveChangesAsync();
            return order.AppId;
        });

    private Task<int> ChangeOrderAsync(BizActor actor, Guid id, Action<TestOrder> change) =>
        app.OrdersAsync(actor, async (db, _) =>
        {
            change(await db.TestOrder.SingleAsync(o => o.AppId == id));
            return await db.SaveChangesAsync();
        });

    private sealed class BrokenHost(BizActor actor) : IBizHost
    {
        public BizActor Actor => actor;

        public TimeProvider Clock => TimeProvider.System;

        public string ConnectionString => "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2";

        public string DataDirectory => Path.GetTempPath();

        public string BasePath => "/";

        public string Layout => "_Layout";

        public IDisposable RunAs(BizActor other) => throw new NotSupportedException();
    }
}
