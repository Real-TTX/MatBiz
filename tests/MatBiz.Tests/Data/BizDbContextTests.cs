using System.Net;
using MatBiz.Contracts;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Data;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using MatBiz.Sample.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Data;

/// <summary>
/// The rules every database of MatBiz keeps (ARCHITECTURE 5.1), shown on the sample module: the company, the revision, the change log, the
/// outbox and the audit, all in the transaction of the change (ports of <c>PlatformTests</c> of generation 2).
/// </summary>
public sealed class BizDbContextTests(DataFactory app) : IClassFixture<DataFactory>
{
    [DatabaseFact]
    public async Task The_data_of_one_company_is_invisible_to_another()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var b = TestActors.Admin(DataFactory.NewCompany());

        var note = await SaveAsync(a, new SampleNoteInput(null, "Nur in A", "Köln"));

        Assert.Contains(await ListAsync(a), n => n.Id == note.Id);
        Assert.DoesNotContain(await ListAsync(b), n => n.Id == note.Id);
        Assert.Null(await app.AsAsync(b, sp => Service(sp).GetAsync(note.Id)));
        using var fromA = await app.ClientAs(a).GetAsync(new Uri($"/api/apps/v1/sample/notes/{note.Id}", UriKind.Relative));
        using var fromB = await app.ClientAs(b).GetAsync(new Uri($"/api/apps/v1/sample/notes/{note.Id}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, fromA.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, fromB.StatusCode);

        // B's own note is B's alone
        var inB = await SaveAsync(b, new SampleNoteInput(null, "Nur in B", null));
        Assert.DoesNotContain(await ListAsync(a), n => n.Id == inB.Id);
    }

    [DatabaseFact]
    public async Task A_record_of_another_company_is_never_changed()
    {
        var companyA = DataFactory.NewCompany();
        var a = TestActors.Admin(companyA);
        var b = TestActors.Admin(DataFactory.NewCompany());
        var note = await SaveAsync(a, new SampleNoteInput(null, "Gehört A", "Text von A"));

        // through the service B does not even find it
        var save = await Assert.ThrowsAsync<BizException>(() => SaveAsync(b, new SampleNoteInput(note.Id, "Von B", null)));
        var delete = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(b, sp => Service(sp).DeleteAsync(note.Id)));
        Assert.Equal(("not_found", "not_found"), (save.Code, delete.Code));

        // past the service, with the row of A forged into B's context: as it is, with B's company, and deleted with B's company
        var row = await app.SampleAsync(a, (db, _) => db.Note.AsNoTracking().SingleAsync(n => n.AppId == note.Id));
        var asItIs = await Assert.ThrowsAsync<BizException>(() => ForgeAsync(b, row, companyA, n => n.Title = "Von B", delete: false));
        var withOurCompany = await Assert.ThrowsAsync<BizException>(() => ForgeAsync(b, row, b.CompanyId!.Value, n => n.Title = "Von B", delete: false));
        var deleted = await Assert.ThrowsAsync<BizException>(() => ForgeAsync(b, row, b.CompanyId!.Value, _ => { }, delete: true));
        Assert.Equal(["wrong_company", "wrong_company", "wrong_company"], [asItIs.Code, withOurCompany.Code, deleted.Code]);

        var after = await app.AsAsync(a, sp => Service(sp).GetAsync(note.Id));
        Assert.Equal(("Gehört A", "Text von A", 1L), (after!.Title, after.Body, after.Revision));
        Assert.Single(await app.ChangeLinesAsync(note.Id));
    }

    [DatabaseFact]
    public async Task Without_a_company_nothing_is_created()
    {
        var title = "Ohne Firma " + Guid.NewGuid().ToString("N");

        var service = await Assert.ThrowsAsync<BizException>(() => SaveAsync(TestActors.System(null), new SampleNoteInput(null, title, null)));
        var context = await Assert.ThrowsAsync<BizException>(() => app.SampleAsync(TestActors.Person(0) with { CompanyId = null }, async (db, _) =>
        {
            db.Note.Add(new Note { Title = title });
            return await db.SaveChangesAsync();
        }));

        Assert.Equal(("no_company", "kernel.Error.NoCompany"), (service.Code, service.TextKey));
        Assert.Equal("no_company", context.Code);
        Assert.False(await app.SampleAsync(TestActors.System(null), (db, _) => db.Note.IgnoreQueryFilters().AnyAsync(n => n.Title == title)));
    }

    [DatabaseFact]
    public async Task A_delete_is_soft_audited_and_published()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var note = await SaveAsync(a, new SampleNoteInput(null, "Wird gelöscht", null));

        await app.AsAsync(a, sp => Service(sp).DeleteAsync(note.Id, note.Revision));

        Assert.DoesNotContain(await ListAsync(a), n => n.Id == note.Id);
        await app.SampleAsync(a, async (db, _) =>
        {
            var row = await db.Note.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).SingleAsync(n => n.AppId == note.Id);
            Assert.Equal(UpdateState.Deleted, row.UpdateState);
            var events = await db.OutboxMessage.Where(m => m.Type == SampleService.DeletedEvent && m.CompanyId == a.CompanyId).Select(m => m.Payload).ToListAsync();
            Assert.Contains(events, p => p.Contains("Wird gelöscht", StringComparison.Ordinal) && p.Contains(note.Id.ToString(), StringComparison.Ordinal));
            return true;
        });

        var audit = app.Audit.Of(note.Id);
        Assert.Equal(["created", "deleted"], audit.Select(r => r.Action));
        Assert.All(audit, r => Assert.Equal("sample.note", r.EntityType));
        Assert.Equal("Wird gelöscht", audit[0].NewValue("Title"));
        Assert.Empty(audit[1].Changes);
        Assert.Contains(app.Audit.Records, r => r.Source == "sample" && r.Record.RecordId == note.Id);
    }

    [DatabaseFact]
    public async Task Every_change_raises_the_revision_and_writes_one_line_to_the_change_log()
    {
        var company = DataFactory.NewCompany();
        var a = TestActors.Admin(company);
        var created = await SaveAsync(a, new SampleNoteInput(null, "Erst", null));

        // a change that tries to give the note another app id: the change counts, the id stays
        var (changedId, revision) = await app.SampleAsync(a, async (db, _) =>
        {
            var note = await db.Note.SingleAsync(n => n.AppId == created.Id);
            note.AppId = Guid.NewGuid();
            note.Title = "Dann";
            await db.SaveChangesAsync();
            return (note.AppId, note.Revision);
        });
        await app.AsAsync(a, sp => Service(sp).DeleteAsync(created.Id));
        var deleted = await app.SampleAsync(a, (db, _) => db.Note.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AsNoTracking().SingleAsync(n => n.AppId == created.Id));

        Assert.Equal(1, created.Revision);
        Assert.Equal((created.Id, 2L), (changedId, revision));
        Assert.Equal((3L, "Dann"), (deleted.Revision, deleted.Title));
        var lines = await app.ChangeLinesAsync(created.Id);
        Assert.Equal(
            [(company, "sample.note", 1L, "created"), (company, "sample.note", 2L, "updated"), (company, "sample.note", 3L, "deleted")],
            lines.Select(l => (l.CompanyId!.Value, l.RecordType, l.Revision, l.Kind)));
    }

    [DatabaseFact]
    public async Task A_failed_save_leaves_nothing_behind()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var first = await SaveAsync(a, new SampleNoteInput(null, "Die erste", null));
        var audited = app.Audit.Records.Count;
        var type = "sample.test." + Guid.NewGuid().ToString("N");
        var second = Guid.NewGuid();

        // the second note is fine, the third takes the app id of the first: the unique index says no, and nothing of the save stays
        var taken = await Assert.ThrowsAsync<BizException>(() => app.SampleAsync(a, async (db, _) =>
        {
            db.Note.Add(new Note { AppId = second, Title = "Die zweite" });
            db.Note.Add(new Note { AppId = first.Id, Title = "Die dritte" });
            db.Publish(type, 1, new { second });
            return await db.SaveChangesAsync();
        }));
        Assert.Equal(("id_taken", "Id"), (taken.Code, taken.Field));

        Assert.Single(await app.ChangeLinesAsync(first.Id));
        Assert.Empty(await app.ChangeLinesAsync(second));
        Assert.Equal(audited, app.Audit.Records.Count);
        await app.SampleAsync(a, async (db, _) =>
        {
            Assert.False(await db.OutboxMessage.AnyAsync(m => m.Type == type));
            Assert.Equal(["Die erste"], await db.Note.Select(n => n.Title).ToListAsync());
            return true;
        });
    }

    [DatabaseFact]
    public async Task A_stale_revision_is_a_conflict()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var note = await SaveAsync(a, new SampleNoteInput(null, "Version 1", null));
        var changed = await SaveAsync(a, new SampleNoteInput(note.Id, "Version 2", null), revision: 1);

        var stale = await Assert.ThrowsAsync<BizConflictException>(() => SaveAsync(a, new SampleNoteInput(note.Id, "Version 2b", null), revision: 1));
        Assert.Equal((2L, 2L, "conflict"), (changed.Revision, stale.CurrentRevision!.Value, stale.Code));

        // two changes of the same revision at the same time: exactly one wins, the other learns the revision of the winner
        await using var first = app.Services.CreateAsyncScope();
        await using var second = app.Services.CreateAsyncScope();
        using var actor = first.ServiceProvider.GetRequiredService<Kernel.Hosting.IBizHost>().RunAs(a);
        var one = first.ServiceProvider.GetRequiredService<SampleDbContext>();
        var two = second.ServiceProvider.GetRequiredService<SampleDbContext>();
        var mine = await one.Note.SingleAsync(n => n.AppId == note.Id);
        var theirs = await two.Note.SingleAsync(n => n.AppId == note.Id);
        mine.Title = "Meins";
        theirs.Title = "Deins";

        var outcomes = await Task.WhenAll(TryAsync(one), TryAsync(two));

        Assert.Single(outcomes, o => o is null);
        var conflict = Assert.Single(outcomes, o => o is not null);
        Assert.Equal(3, conflict!.CurrentRevision);
        var after = await app.AsAsync(a, sp => Service(sp).GetAsync(note.Id));
        Assert.Equal(3, after!.Revision);
        Assert.Contains(after.Title, new[] { "Meins", "Deins" });

        static async Task<BizConflictException?> TryAsync(SampleDbContext db)
        {
            try
            {
                await Task.Yield();
                await db.SaveChangesAsync();
                return null;
            }
            catch (BizConflictException ex)
            {
                return ex;
            }
        }
    }

    [DatabaseFact]
    public async Task A_lock_needs_a_transaction_and_reads_the_record_anew()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var note = await SaveAsync(a, new SampleNoteInput(null, "Version 1", null));
        await app.SampleAsync(a, async (db, _) =>
        {
            var row = await db.Note.SingleAsync(n => n.AppId == note.Id);
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.LockAsync(row));
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.LockAllAsync<Note>());
            await SaveAsync(a, new SampleNoteInput(note.Id, "Version 2", null));

            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                await db.LockAllAsync<Note>();
                Assert.True(await db.LockAsync(row));
                Assert.Equal(("Version 2", 2L), (row.Title, row.Revision));

                // a refused save inside the caller's transaction leaves it usable
                db.Note.Add(new Note { AppId = note.Id, Title = "Zwilling" });
                Assert.Equal("id_taken", (await Assert.ThrowsAsync<BizException>(() => db.SaveChangesAsync())).Code);
                Assert.Equal(1, await db.Note.CountAsync());
                await transaction.RollbackAsync();
            }

            await app.AsAsync(a, async sp =>
            {
                await Service(sp).DeleteAsync(note.Id);
                return true;
            });
            await using var last = await db.Database.BeginTransactionAsync();
            Assert.False(await db.LockAsync(row));
            return true;
        });
    }

    [DatabaseFact]
    public async Task A_secret_never_reaches_the_audit_record()
    {
        var a = TestActors.Admin(DataFactory.NewCompany());
        var note = await SaveAsync(a, new SampleNoteInput(null, "Mit Geheimnis", "geheim-1"));
        await SaveAsync(a, new SampleNoteInput(note.Id, "Mit Geheimnis", "geheim-2"), note.Revision);
        await SaveAsync(a, new SampleNoteInput(note.Id, "Neuer Titel", "geheim-2"), note.Revision + 1);

        var audit = app.Audit.Of(note.Id);

        Assert.Equal(["created", "updated", "updated"], audit.Select(r => r.Action));
        Assert.Equal(["Title"], audit[0].Changes.Select(c => c.Field));
        Assert.Empty(audit[1].Changes);
        var title = Assert.Single(audit[2].Changes);
        Assert.Equal(("Title", "Mit Geheimnis", "Neuer Titel"), (title.Field, title.Old, title.New));
        Assert.DoesNotContain(audit.SelectMany(r => r.Changes).SelectMany(c => new[] { c.Old, c.New }), v => v is not null && v.Contains("geheim", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task A_change_without_the_tracker_writes_its_line_in_the_callers_transaction()
    {
        var company = DataFactory.NewCompany();
        var a = TestActors.Admin(company);
        var note = await SaveAsync(a, new SampleNoteInput(null, "Roh", null));

        // rolled back: no line; committed: one line with the revision the raw SQL set
        foreach (var commit in new[] { false, true })
        {
            await app.SampleAsync(a, async (db, _) =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                await db.Database.ExecuteSqlAsync($"UPDATE sample.\"Note\" SET \"Revision\" = \"Revision\" + 1 WHERE \"AppId\" = {note.Id}");
                await db.LogChangeAsync<Note>(note.Id, 2, ChangeKind.Updated);
                if (commit)
                {
                    await transaction.CommitAsync();
                }

                return true;
            });
        }

        Assert.Equal([(1L, "created"), (2L, "updated")], (await app.ChangeLinesAsync(note.Id)).Select(l => (l.Revision, l.Kind)));
    }

    private Task<SampleNoteDto> SaveAsync(Kernel.Hosting.BizActor actor, SampleNoteInput input, long? revision = null) =>
        app.AsAsync(actor, sp => Service(sp).SaveAsync(input, revision));

    private Task<IReadOnlyList<SampleNoteDto>> ListAsync(Kernel.Hosting.BizActor actor) => app.AsAsync(actor, sp => Service(sp).ListAsync());

    private static SampleService Service(IServiceProvider sp) => sp.GetRequiredService<SampleService>();

    /// <summary>Attaches a copy of <paramref name="row"/> with <paramref name="companyId"/> to a context of <paramref name="actor"/>, changes or deletes it, saves.</summary>
    private Task<int> ForgeAsync(Kernel.Hosting.BizActor actor, Note row, long companyId, Action<Note> change, bool delete) =>
        app.SampleAsync(actor, async (db, _) =>
        {
            var forged = new Note
            {
                Id = row.Id,
                AppId = row.AppId,
                Revision = row.Revision,
                CompanyId = companyId,
                Title = row.Title,
                Body = row.Body,
                UpdateState = row.UpdateState,
                CreateDate = row.CreateDate,
                UpdateDate = row.UpdateDate,
            };
            db.Note.Attach(forged);
            change(forged);
            if (delete)
            {
                db.Note.Remove(forged);
            }

            return await db.SaveChangesAsync();
        });
}
