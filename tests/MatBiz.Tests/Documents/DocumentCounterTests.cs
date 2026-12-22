using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.Documents;

[Collection(DocumentsCollection.Name)]
public sealed class DocumentCounterTests(DocumentsFactory app)
{
    /// <summary>Generation 2's <c>A_credit_note_cancels_an_invoice_and_numbers_never_have_gaps</c> on the document core.</summary>
    [DatabaseFact]
    public async Task A_full_counter_document_negates_every_total_and_cancels_the_original()
    {
        var company = await app.CompanyAsync();

        // two drafts, the second issued first: numbers follow the order of issue; an empty draft is never issued
        var first = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));
        var second = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));
        var empty = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input()));
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, empty));
        Assert.Equal("TN-0001", (await app.IssueAsync(company, second)).Number);
        var original = await app.IssueAsync(company, first);
        Assert.Equal("TN-0002", original.Number);

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.Equal((DocumentKind.Cancellation, DocumentPhase.Draft, original.Id), (counter.Kind, counter.Phase, counter.CounterOfId));
        Assert.Equal(-1m, Assert.Single(counter.Lines).Quantity);
        Assert.Equal(original.Lines[0].Id, counter.Lines[0].SourceLineId);
        Assert.Equal("TN-0002", counter.Reference);

        var issued = await app.IssueAsync(company, counter);
        Assert.Equal("TN-0003", issued.Number);
        Assert.Equal((-500m, -95m, -595m), (issued.Totals.Net, issued.Totals.Tax, issued.Totals.Gross));

        var cancelled = await app.DocsAsync(company, d => d.GetAsync(original.Id));
        Assert.Equal((DocumentPhase.Cancelled, "cancelled"), (cancelled!.Phase, cancelled.State));
        Assert.Contains(app.Probe.Heard, h => h.Document == original.Id && h.Action == DocumentTransitionContext.CounterAction && h.To == "cancelled");
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(original.Id))).IsValid);

        // nothing is left to take back, and a counter document has no counter document
        Assert.Equal("counter_not_allowed", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput())))).Code);
        Assert.Equal("counter_not_allowed", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateCounterAsync(issued.Id, new CounterInput())))).Code);
    }

    [DatabaseFact]
    public async Task A_full_counter_document_takes_back_the_discount_and_keeps_the_tax()
    {
        var company = await app.CompanyAsync();
        var input = DocumentsFactory.Input((1m, 100m), (2m, 25m)) with { DiscountAmount = 10m, SupplyDate = new DateOnly(2026, 6, 1) };
        var original = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));

        Assert.Equal(-10m, counter.DiscountAmount);
        Assert.Equal(original.SupplyDate, counter.SupplyDate);
        Assert.Equal(original.Lines.Select(l => (l.TaxCase, l.TaxPercent, l.TaxCategory)), counter.Lines.Select(l => (l.TaxCase, l.TaxPercent, l.TaxCategory)));
        Assert.Equal((-original.Totals.Net, -original.Totals.Tax, -original.Totals.Gross), (counter.Totals.Net, counter.Totals.Tax, counter.Totals.Gross));
    }

    [DatabaseFact]
    public async Task A_partial_counter_document_cannot_exceed_the_original()
    {
        var company = await app.CompanyAsync();
        var original = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m), (1m, 5m)));
        var line = original.Lines[0].Id;

        var correction = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput([new CounterLineInput(line, 4m)])));
        Assert.Equal(DocumentKind.Correction, correction.Kind);
        Assert.Equal(-4m, Assert.Single(correction.Lines).Quantity);
        Assert.Equal(-95.20m, correction.Totals.Gross);

        // 4 of 10 are taken back (even as a draft): 7 more are too many
        var tooMuch = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput([new CounterLineInput(line, 7m)]))));
        Assert.Equal("quantity_exceeds_open", tooMuch.Code);

        // a correction changed by hand is checked when it is saved and refused at the issue
        var changed = await app.DocsAsync(company, d => d.UpdateAsync(correction.Id, DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Id = correction.Lines[0].Id, Name = "Position 1", Quantity = -11m, UnitPrice = 20m }],
        }, correction.Revision));
        Assert.Contains(changed.Problems, p => p.Code == "quantity_exceeds_open");
        await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, changed));
        var back = await app.DocsAsync(company, d => d.UpdateAsync(correction.Id, DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Id = correction.Lines[0].Id, Name = "Position 1", Quantity = -4m, UnitPrice = 20m }],
        }, changed.Revision));
        Assert.Empty(back.Problems);
        await app.IssueAsync(company, back);
        Assert.Equal(DocumentPhase.Issued, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);

        // the rest of both lines: then all is taken back and the original is cancelled
        var rest = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput([new CounterLineInput(line, 6m), new CounterLineInput(original.Lines[1].Id, 1m)])));
        await app.IssueAsync(company, rest);
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);
    }
}
