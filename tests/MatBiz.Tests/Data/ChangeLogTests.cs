using MatBiz.Contracts.Changes;
using MatBiz.Kernel.Changes;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Data;
using MatBiz.Sample.Models;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Data;

/// <summary>The reader of the change log: it never skips a change, however late its transaction ends.</summary>
public sealed class ChangeLogTests(DataFactory app) : IClassFixture<DataFactory>
{
    [DatabaseFact]
    public async Task A_reader_never_skips_a_change_that_commits_late()
    {
        var company = DataFactory.NewCompany();
        var actor = TestActors.Admin(company);
        await using var late = Open(actor, out var lateDb);
        await using var transaction = await lateDb.Database.BeginTransactionAsync();
        var first = new Note { Title = "Spät" };
        lateDb.Note.Add(first);
        await lateDb.SaveChangesAsync();

        // a second transaction writes and ends while the first is still open
        var second = await app.SampleAsync(actor, async (db, _) =>
        {
            var note = new Note { Title = "Früh" };
            db.Note.Add(note);
            await db.SaveChangesAsync();
            return note;
        });

        var before = await ReadAsync(company, 0);
        await transaction.CommitAsync();
        var after = await ReadAsync(company, 0);

        Assert.Empty(before.Items);
        Assert.Equal(0, before.Next);
        Assert.Equal([first.AppId, second.AppId], after.Items.Select(i => i.Id));
        Assert.True(after.Items[0].Seq < after.Items[1].Seq);
        Assert.All(after.Items, i => Assert.Equal(("sample.note", 1L, "created"), (i.RecordType, i.Revision, i.Kind)));
        Assert.Equal(after.Items[1].Seq, after.Next);
        Assert.False(after.HasMore);
    }

    [DatabaseFact]
    public async Task A_reader_never_skips_a_change_whose_line_came_first_but_commits_last()
    {
        var company = DataFactory.NewCompany();
        var actor = TestActors.Admin(company);

        // the early transaction gets its number first, the late one writes its line first (a smaller Seq) and ends last
        await using var early = Open(actor, out var earlyDb);
        await using var earlyTransaction = await earlyDb.Database.BeginTransactionAsync();
        await earlyDb.Database.ExecuteSqlRawAsync("SELECT pg_current_xact_id()");
        await using var late = Open(actor, out var lateDb);
        await using var lateTransaction = await lateDb.Database.BeginTransactionAsync();
        var lateNote = new Note { Title = "Zeile zuerst" };
        lateDb.Note.Add(lateNote);
        await lateDb.SaveChangesAsync();
        var earlyNote = new Note { Title = "Zeile danach" };
        earlyDb.Note.Add(earlyNote);
        await earlyDb.SaveChangesAsync();
        await earlyTransaction.CommitAsync();

        var first = await ReadAsync(company, 0);
        await lateTransaction.CommitAsync();
        var second = await ReadAsync(company, first.Next);

        Assert.Equal([earlyNote.AppId], first.Items.Select(i => i.Id));
        Assert.Equal([lateNote.AppId], second.Items.Select(i => i.Id));
        Assert.True(second.Items[0].Seq < first.Items[0].Seq);
    }

    [DatabaseFact]
    public async Task A_page_ends_at_its_limit_and_the_next_one_goes_on()
    {
        var company = DataFactory.NewCompany();
        var actor = TestActors.Admin(company);
        var other = TestActors.Admin(DataFactory.NewCompany());
        var notes = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            notes.Add(await AddAsync(actor, "Notiz " + i));
            await AddAsync(other, "Fremd " + i);
        }

        var one = await ReadAsync(company, 0, limit: 2);
        var two = await ReadAsync(company, one.Next, limit: 2);
        var three = await ReadAsync(company, two.Next, limit: 2);

        Assert.Equal((2, true), (one.Items.Count, one.HasMore));
        Assert.Equal((1, false), (two.Items.Count, two.HasMore));
        Assert.Empty(three.Items);
        Assert.Equal(two.Next, three.Next);
        Assert.Equal(notes, one.Items.Concat(two.Items).Select(i => i.Id));
    }

    private Task<ChangePage> ReadAsync(long company, long since, int limit = 100) =>
        app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<IChangeLog>().ReadAsync(company, since, limit));

    private Task<Guid> AddAsync(BizActor actor, string title) => app.SampleAsync(actor, async (db, _) =>
    {
        var note = new Note { Title = title };
        db.Note.Add(note);
        await db.SaveChangesAsync();
        return note.AppId;
    });

    /// <summary>A scope of its own that acts as <paramref name="actor"/> until it is disposed, with the sample module's context.</summary>
    private AsyncServiceScope Open(BizActor actor, out SampleDbContext db)
    {
        var scope = app.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor);
        db = scope.ServiceProvider.GetRequiredService<SampleDbContext>();
        return scope;
    }
}
