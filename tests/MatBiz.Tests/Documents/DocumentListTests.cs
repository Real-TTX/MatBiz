using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>The questions a module's own list asks the core (V-09): several types, several states, the kind, what is due.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentListTests(DocumentsFactory app)
{
    private const string Note = TestDocumentsModule.Note;

    private const string Bill = TestDocumentsModule.Bill;

    [DatabaseFact]
    public async Task Two_types_stand_in_one_list_for_whoever_may_read_both()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, Note, (1m, 100m)));
        var bill = await app.DraftAsync(company, Bill, (2m, 100m));
        await app.DraftAsync(company, TestDocumentsModule.Slip, (3m, 100m));
        var both = new DocumentQuery(Note) { AlsoTypes = [Bill, Note] };

        var page = await app.DocsAsync(company, d => d.ListAsync(both));
        Assert.Equal((2, 2), (page.Total, page.Matching));
        Assert.Equal(new[] { note.Id, bill.Id }.Order(), page.Items.Select(i => i.Id).Order());
        Assert.Equal((2, 300m), await SumAsync(company, both));
        Assert.Equal([note.Id], (await app.DocsAsync(company, d => d.ListAsync(both with { States = ["open", "done"] }))).Items.Select(i => i.Id));

        // one of the rights is not enough: nothing is left out silently
        var clerk = TestActors.Person(company, TestDocumentsModule.Read);
        Assert.Equal(1, (await ReadAsync(clerk, d => d.ListAsync(new DocumentQuery(Note)))).Total);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => ReadAsync(clerk, d => d.ListAsync(both)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => ReadAsync(clerk, d => d.SummaryAsync(both)))).Code);
    }

    [DatabaseFact]
    public async Task The_list_asks_for_what_is_due_and_for_the_kind()
    {
        var company = await app.CompanyAsync();
        var day = new DateOnly(2026, 6, 10);
        async Task<DocumentDto> DueAsync(int days) => await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(Note, DocumentsFactory.Input((1m, 100m)) with { DocumentDate = day, PaymentTermDays = days })));
        var (late, soon) = (await DueAsync(20), await DueAsync(5));
        Assert.Equal((day.AddDays(20), day.AddDays(5)), (late.DueDate, soon.DueDate));

        // the day itself is in time
        Assert.Equal([soon.Id], await IdsAsync(company, new DocumentQuery(Note) { DueBefore = day.AddDays(6) }));
        Assert.Empty(await IdsAsync(company, new DocumentQuery(Note) { DueBefore = day.AddDays(5) }));
        Assert.Equal([soon.Id, late.Id], await IdsAsync(company, new DocumentQuery(Note, Sort: DocumentSorts.Due, Descending: false)));
        Assert.Equal([late.Id, soon.Id], await IdsAsync(company, new DocumentQuery(Note, Sort: DocumentSorts.Due, Descending: true)));

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(soon.Id, new CounterInput([new CounterLineInput(soon.Lines[0].Id, 0.5m)])));
        Assert.Equal([counter.Id], await IdsAsync(company, new DocumentQuery(Note) { Kind = DocumentKind.Correction }));
        Assert.Equal([late.Id, soon.Id], (await IdsAsync(company, new DocumentQuery(Note) { Kind = DocumentKind.Regular })).OrderBy(i => i == soon.Id));
    }

    private async Task<List<Guid>> IdsAsync(long company, DocumentQuery query) => [.. (await app.DocsAsync(company, d => d.ListAsync(query))).Items.Select(i => i.Id)];

    private async Task<(int Count, decimal Net)> SumAsync(long company, DocumentQuery query)
    {
        var sum = Assert.Single((await app.DocsAsync(company, d => d.SummaryAsync(query))).Sums);
        return (sum.Count, sum.Net);
    }

    private Task<T> ReadAsync<T>(BizActor actor, Func<IDocuments, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<IDocuments>()));
}
