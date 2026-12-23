using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>What V-06 added to the document core for every module: sources locked while they are taken over, the sums of a query.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentSourceTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task Successors_made_at_the_same_moment_never_take_more_than_is_open()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var line = note.Lines[0].Id;

        // eight at once ask for 3 of 10: three get them, and the numbers of the others were never drawn
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            try
            {
                await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [note.Id], [new SuccessorLineInput(line, 3m)])));
                return "made";
            }
            catch (BizException ex)
            {
                return ex.Code;
            }
        }));
        Assert.Equal((3, 5), (results.Count(r => r == "made"), results.Count(r => r == "quantity_exceeds_open")));
        Assert.Equal(1m, Assert.Single(await app.DocsAsync(company, d => d.OpenQuantitiesAsync(note.Id, TestDocumentsModule.OrderId))).Open);
        var orders = await app.DocsAsync(company, d => d.ListAsync(new DocumentQuery(TestDocumentsModule.OrderId)));
        Assert.Equal(["TO-0001", "TO-0002", "TO-0003"], orders.Items.Select(o => o.Number!).Order(StringComparer.Ordinal));
    }

    [DatabaseFact]
    public async Task A_refused_successor_leaves_the_scope_usable()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 20m)));
        var made = await app.DocsAsync(company, async d =>
        {
            await Assert.ThrowsAsync<BizException>(() => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [note.Id], [new SuccessorLineInput(note.Lines[0].Id, 3m)])));
            return await d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [note.Id]));
        });
        Assert.Equal(2m, made.Lines[0].Quantity);
        Assert.Equal(1, (await app.DocsAsync(company, d => d.ListAsync(new DocumentQuery(TestDocumentsModule.OrderId)))).Total);
    }

    [DatabaseFact]
    public async Task A_summary_counts_and_sums_what_the_query_finds_per_currency()
    {
        var company = await app.CompanyAsync();
        await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 100m));
        await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 50.25m)));
        await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 80m)) with { Currency = "CHF" }));
        await app.DraftAsync(company, TestDocumentsModule.OrderId, (1m, 7m)); // another type

        var all = await app.DocsAsync(company, d => d.SummaryAsync(new DocumentQuery(TestDocumentsModule.Note)));
        Assert.Equal(3, all.Count);
        Assert.Equal([new DocumentSumDto("EUR", 2, 200.50m, 238.60m), new DocumentSumDto("CHF", 1, 80m, 95.20m)], all.Sums);
        var drafts = await app.DocsAsync(company, d => d.SummaryAsync(new DocumentQuery(TestDocumentsModule.Note, State: "draft")));
        Assert.Equal((2, 100m), (drafts.Count, drafts.Sums.Single(s => s.Currency == "EUR").Net));
        var none = await app.DocsAsync(company, d => d.SummaryAsync(new DocumentQuery(TestDocumentsModule.Note, "gibt es nicht")));
        Assert.Equal(0, none.Count);
        Assert.Empty(none.Sums);

        // another company adds nothing, and without the right there is no sum
        Assert.Equal(0, (await app.DocsAsync(await app.CompanyAsync(), d => d.SummaryAsync(new DocumentQuery(TestDocumentsModule.Note)))).Count);
        var stranger = TestActors.Person(company);
        Assert.Equal(
            "forbidden",
            (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(stranger, sp => sp.GetRequiredService<IDocuments>().SummaryAsync(new DocumentQuery(TestDocumentsModule.Note))))).Code);
    }

    [DatabaseFact]
    public async Task A_query_finds_what_ends_until_a_day()
    {
        var company = await app.CompanyAsync();
        var day = new DateOnly(2026, 6, 20);
        foreach (var until in new DateOnly?[] { day.AddDays(-1), day, day.AddDays(1), null })
        {
            await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { ValidUntil = until }));
        }

        var found = await app.DocsAsync(company, d => d.ListAsync(new DocumentQuery(TestDocumentsModule.Note, ValidUntilTo: day)));
        Assert.Equal([day.AddDays(-1), day], found.Items.Select(i => i.ValidUntil!.Value).Order());
        Assert.Equal(2, found.Matching);
    }
}
