using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>The one lock rule of a chain (V-04, R-06): whoever changes something in it holds everything it goes back to, and reads only then.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentLockTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task Whoever_changes_a_chain_waits_for_its_first_document()
    {
        // note, order, a bill with the draft of its correction, and the draft of another bill: the note is two or three steps away from each of them
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((10m, 100m)) with { DiscountAmount = 100m })));
        var order = await app.IssueAsync(company, await SuccessorAsync(TestDocumentsModule.OrderId, note, 10m));
        var bill = await app.IssueAsync(company, await SuccessorAsync(TestDocumentsModule.Bill, order, 5m));
        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(bill.Id, new CounterInput([new CounterLineInput(bill.Lines[0].Id, 2m)])));
        var draft = await SuccessorAsync(TestDocumentsModule.Bill, order, 2m);

        Assert.Equal(1m, (await WaitsAsync(() => SuccessorAsync(TestDocumentsModule.Bill, order, 1m))).Lines[0].Quantity);
        Assert.Equal(-1m, (await WaitsAsync(() => app.DocsAsync(company, d => d.CreateCounterAsync(bill.Id, new CounterInput([new CounterLineInput(bill.Lines[0].Id, 1m)]))))).Lines[0].Quantity);
        Assert.Equal(3m, (await WaitsAsync(() => app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.ByHand(draft, _ => 3m), draft.Revision)))).Lines[0].Quantity);
        Assert.Equal(DocumentPhase.Issued, (await WaitsAsync(() => app.IssueAsync(company, correction))).Phase);
        Assert.True(await WaitsAsync(() => app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, null);
            return await d.GetAsync(draft.Id) is null;
        })));

        Task<DocumentDto> SuccessorAsync(string type, DocumentDto source, decimal quantity) => app.DocsAsync(company, d =>
            d.CreateSuccessorAsync(new SuccessorInput(type, [source.Id], [new SuccessorLineInput(source.Lines[0].Id, quantity)])));

        // another connection holds the row of the note: the call waits for it, and goes on when it is let go
        Task<T> WaitsAsync<T>(Func<Task<T>> call) => app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            await using var holding = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"kernel\".\"Document\" WHERE \"AppId\" = {note.Id} FOR UPDATE");
            var run = call();
            await SomebodyWaitsAsync(db, run);
            Assert.False(run.IsCompleted, "The call went through without waiting.");
            await holding.RollbackAsync();
            return await run;
        });
    }

    [DatabaseFact]
    public async Task A_bill_made_while_another_one_is_taken_back_has_the_discount_of_its_own_pieces()
    {
        // two lines of 1000.00 less 200.00, the first one billed with its 100.00. The bill of the second one is being made, what is taken is read
        // and the amounts are not yet, when the first bill is taken back, whole or half: the second has its 100.00, not 200.00 or 150.00
        var company = await app.CompanyAsync();
        foreach (var back in new[] { 10m, 5m })
        {
            var order = await app.IssueAsync(company, await app.DocsAsync(company, d =>
                d.CreateAsync(TestDocumentsModule.OrderId, DocumentsFactory.Input((10m, 100m), (10m, 100m)) with { DiscountAmount = 200m })));
            var first = await app.IssueAsync(company, await BillAsync(order, 0));
            var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(first.Id, new CounterInput([new CounterLineInput(first.Lines[0].Id, back)])));
            var pause = app.Probe.Pause = new ReadPause("sum(");
            try
            {
                var making = BillAsync(order, 1);
                await Task.WhenAny(pause.Reached, making);
                Assert.True(pause.Reached.IsCompletedSuccessfully, "The bill was made without a sum of the amounts: this test stops it at the wrong place.");
                var issuing = app.IssueAsync(company, counter);
                await app.AsAsync(TestActors.Admin(company), async sp =>
                {
                    await SomebodyWaitsAsync(sp.GetRequiredService<KernelDbContext>(), issuing);
                    return true;
                });
                pause.GoOn();
                var second = await making;
                Assert.Equal((100m, 900m), (second.DiscountAmount!.Value, second.Totals.Net));
                Assert.Equal((-10m * back, DocumentPhase.Issued), ((await issuing).DiscountAmount!.Value, (await issuing).Phase));
            }
            finally
            {
                pause.GoOn();
                app.Probe.Pause = null;
            }
        }

        Task<DocumentDto> BillAsync(DocumentDto order, int line) => app.DocsAsync(company, d =>
            d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [order.Id], [new SuccessorLineInput(order.Lines[line].Id, 10m)])));
    }

    /// <summary>Until a connection to the database of the tests waits for a lock of another one, or <paramref name="call"/> is through without.</summary>
    private static async Task SomebodyWaitsAsync(KernelDbContext db, Task call)
    {
        for (var round = 0; round < 600 && !call.IsCompleted; round++)
        {
            // inside a transaction PostgreSQL keeps the first list of connections; a later one would never be seen
            await db.Database.ExecuteSqlRawAsync("SELECT pg_stat_clear_snapshot()");
            if (await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND cardinality(pg_blocking_pids(pid)) > 0").SingleAsync() > 0)
            {
                return;
            }

            await Task.Delay(20);
        }

        Assert.True(call.IsCompleted, "Nobody waits, and the call does not end.");
    }
}
