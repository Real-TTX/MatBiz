using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents;

[Collection(DocumentsCollection.Name)]
public sealed class DocumentChainTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task A_successor_takes_open_quantities_and_never_more()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var line = note.Lines[0].Id;

        var four = await Successor(company, TestDocumentsModule.Bill, [note.Id], (line, 4m));
        Assert.Equal((4m, line), (four.Lines[0].Quantity, four.Lines[0].SourceLineId!.Value));
        Assert.Equal(("Hafenkneipe", "Kai 1"), (four.Contact!.Name, four.BillingAddress!.Street));
        Assert.Equal((0m, 4m, 6m), Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)));

        var tooMuch = await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [note.Id], (line, 7m)));
        Assert.Equal("quantity_exceeds_open", tooMuch.Code);

        // without lines the successor takes what is open
        var six = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id])));
        Assert.Equal(6m, Assert.Single(six.Lines).Quantity);
        await app.IssueAsync(company, four);
        await app.IssueAsync(company, six);
        Assert.Equal((10m, 0m, 0m), Open(await OpenAsync(company, note.Id, TestDocumentsModule.Bill)));
        await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id]))));

        // taken through a type in between counts the same: 10 → order of 10 → bill of 4; then at most 6 straight from the note
        var other = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var otherLine = other.Lines[0].Id;
        var order = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [other.Id])));
        Assert.Equal("TO-0001", order.Number);
        order = await app.IssueAsync(company, order);
        var fromOrder = await Successor(company, TestDocumentsModule.Bill, [order.Id], (order.Lines[0].Id, 4m));
        Assert.Equal((0m, 4m, 6m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
        await app.IssueAsync(company, fromOrder);
        Assert.Equal((4m, 0m, 6m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
        Assert.Equal("quantity_exceeds_open", (await Assert.ThrowsAsync<BizException>(() => Successor(company, TestDocumentsModule.Bill, [other.Id], (otherLine, 7m)))).Code);
        await app.IssueAsync(company, await Successor(company, TestDocumentsModule.Bill, [other.Id], (otherLine, 6m)));

        // the order has 6 left of its own, but the note behind it has nothing: the smallest rest counts
        Assert.Equal(0m, Open(await OpenAsync(company, order.Id, TestDocumentsModule.Bill)).Open);
        Assert.Equal(0m, Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)).Open);

        // a counter document gives the quantity back
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(fromOrder.Id, new CounterInput())));
        Assert.Equal((6m, 0m, 4m), Open(await OpenAsync(company, other.Id, TestDocumentsModule.Bill)));
    }

    [DatabaseFact]
    public async Task Sources_must_be_issued_allowed_and_alike()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m));
        Assert.Equal("source_not_issued", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [draft.Id]))))).Code);

        var bill = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 1m)));
        Assert.Equal("predecessor_not_allowed", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [bill.Id]))))).Code);

        var a = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { ContactId = Guid.NewGuid() })));
        var b = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { ContactId = Guid.NewGuid() })));
        Assert.Equal("sources_differ", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [a.Id, b.Id]))))).Code);
    }

    [DatabaseFact]
    public async Task The_chain_lists_predecessors_successors_and_counter_documents()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 10m)));
        var order = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.OrderId, [note.Id]))));
        var bill = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [order.Id]))));
        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput([new CounterLineInput(note.Lines[0].Id, 1m)])));

        var ofNote = await app.DocsAsync(company, d => d.ChainAsync(note.Id));
        Assert.Empty(ofNote.Predecessors);
        Assert.Equal([order.Id, bill.Id], ofNote.Successors.Select(s => s.Id));
        var counter = Assert.Single(ofNote.Counters);
        Assert.Equal((correction.Id, DocumentKind.Correction, DocumentPhase.Draft, -11.90m), (counter.Id, counter.Kind, counter.Phase, counter.Gross));

        var ofBill = await app.DocsAsync(company, d => d.ChainAsync(bill.Id));
        Assert.Equal([order.Id, note.Id], ofBill.Predecessors.Select(p => p.Id));
        Assert.Equal((TestDocumentsModule.OrderId, order.Number, "confirmed", 119m), (ofBill.Predecessors[0].TypeId, ofBill.Predecessors[0].Number, ofBill.Predecessors[0].State, ofBill.Predecessors[0].Gross));
        Assert.Empty(ofBill.Successors);

        // a deleted draft leaves the chain
        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(correction.Id, correction.Revision);
            return true;
        });
        Assert.Empty((await app.DocsAsync(company, d => d.ChainAsync(note.Id))).Counters);
    }

    private Task<DocumentDto> Successor(long company, string type, IReadOnlyList<Guid> sources, params (Guid Line, decimal Quantity)[] lines) =>
        app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(type, sources, [.. lines.Select(l => new SuccessorLineInput(l.Line, l.Quantity))])));

    private Task<IReadOnlyList<DocumentOpenQuantity>> OpenAsync(long company, Guid document, string target) =>
        app.DocsAsync(company, d => d.OpenQuantitiesAsync(document, target));

    private static (decimal Taken, decimal Drafted, decimal Open) Open(IReadOnlyList<DocumentOpenQuantity> lines)
    {
        var line = Assert.Single(lines);
        return (line.Taken, line.Drafted, line.Open);
    }
}
