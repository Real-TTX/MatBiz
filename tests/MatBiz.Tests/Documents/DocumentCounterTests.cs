using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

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

    [DatabaseFact]
    public async Task A_counter_document_takes_back_deductions_with_their_sign()
    {
        var company = await app.CompanyAsync();
        var original = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 100m), (-1m, 50m)));
        Assert.Equal(1130.50m, original.Totals.Gross);

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.Equal([-10m, 1m], counter.Lines.Select(l => l.Quantity));
        Assert.Empty(counter.Problems);
        Assert.Equal(-1130.50m, counter.Totals.Gross);

        // without the deduction the original is not taken back: it stays open for the rest
        var partOnly = await app.DocsAsync(company, d => d.UpdateAsync(counter.Id, DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Id = counter.Lines[0].Id, Name = "Position 1", Quantity = -10m, UnitPrice = 100m }],
        }, counter.Revision));
        await app.IssueAsync(company, partOnly);
        Assert.Equal(DocumentPhase.Issued, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);
        var rest = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.Equal(1m, Assert.Single(rest.Lines).Quantity);
        await app.IssueAsync(company, rest);
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);

        // a document of deductions only, first a part of it (1 or -1 is the same piece), then more than is left
        var minus = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (-3m, 50m)));
        var line = minus.Lines[0].Id;
        var one = await app.DocsAsync(company, d => d.CreateCounterAsync(minus.Id, new CounterInput([new CounterLineInput(line, 1m)])));
        Assert.Equal((1m, 59.50m), (one.Lines[0].Quantity, one.Totals.Gross));
        Assert.Equal("quantity_exceeds_open", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateCounterAsync(minus.Id, new CounterInput([new CounterLineInput(line, -3m)]))))).Code);
        await app.IssueAsync(company, one);
        await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(minus.Id, new CounterInput())));
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(minus.Id)))!.Phase);
    }

    [DatabaseFact]
    public async Task A_counter_document_keeps_the_tax_case_whatever_the_company_is_today()
    {
        var company = await app.CompanyAsync();
        var taxed = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 100m)));

        await SmallBusinessAsync(company, true);
        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(taxed.Id, new CounterInput()));
        Assert.Empty(counter.Problems);
        Assert.Equal(-119m, (await app.IssueAsync(company, counter)).Totals.Gross);
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(taxed.Id)))!.Phase);

        var small = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 100m)));
        Assert.Equal((TaxCaseKeys.SmallBusiness, 100m), (small.TaxCase, small.Totals.Gross));
        await SmallBusinessAsync(company, false);
        var back = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(small.Id, new CounterInput())));
        Assert.Equal((TaxCaseKeys.SmallBusiness, -100m), (back.TaxCase, back.Totals.Gross));
    }

    [DatabaseFact]
    public async Task A_counter_document_of_a_withdrawn_original_is_not_issued()
    {
        var company = await app.CompanyAsync();
        var original = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        await app.DocsAsync(company, d => d.TransitionAsync(original.Id, "withdraw", original.Revision, "Kunde sagt ab"));

        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, counter));
        Assert.Equal("source_cancelled", Assert.Single(refused.Problems).Code);
    }

    [DatabaseFact]
    public async Task The_counter_document_that_takes_the_last_quantity_takes_back_the_discount()
    {
        var company = await app.CompanyAsync();
        var input = DocumentsFactory.Input() with
        {
            DiscountAmount = 10m,
            Lines =
            [
                new DocumentLineInput { Name = "Tuner", Quantity = 1m, UnitPrice = 100m },
                new DocumentLineInput { Name = "Buch", Quantity = 1m, UnitPrice = 50m, RateClass = TaxRateClasses.Reduced },
            ],
        };
        var original = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));
        Assert.Equal((140m, 161m), (original.Totals.Net, original.Totals.Gross));

        var first = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput([new CounterLineInput(original.Lines[0].Id, 1m)])));
        Assert.Equal((null, -100m), (first.DiscountAmount, first.Totals.Net));
        var rest = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.Equal((-10m, -40m), (rest.DiscountAmount!.Value, rest.Totals.Net));

        // the discount stands on one of them, whichever is issued first
        await app.IssueAsync(company, first);
        var issued = await app.IssueAsync(company, rest);
        Assert.Equal((-10m, -40m), (issued.DiscountAmount!.Value, issued.Totals.Net));
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);
    }

    [DatabaseFact]
    public async Task A_counter_document_keeps_prices_buyer_and_currency_of_its_original()
    {
        var company = await app.CompanyAsync();
        var original = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m)));
        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));

        var changed = await app.DocsAsync(company, d => d.UpdateAsync(counter.Id, DocumentsFactory.Input() with
        {
            Subject = "Storno",
            Currency = "CHF",
            ContactId = Guid.NewGuid(),
            Contact = new DocumentPartyDto { Name = "Jemand anders", Country = "DE" },
            TaxCase = TaxCaseKeys.Exempt,
            DiscountPercent = 50m,
            Lines = [new DocumentLineInput { Id = counter.Lines[0].Id, Name = "Position 1", Quantity = -1m, UnitPrice = 5m, DiscountPercent = 10m }],
        }, counter.Revision));

        Assert.Equal(("Storno", "EUR", null, "Hafenkneipe"), (changed.Subject, changed.Currency, changed.ContactId, changed.Contact!.Name));
        Assert.Equal((original.TaxCase, null, 500m, 0m), (changed.TaxCase, changed.DiscountPercent, changed.Lines[0].UnitPrice, changed.Lines[0].DiscountPercent));
        Assert.Equal(-595m, (await app.IssueAsync(company, changed)).Totals.Gross);

        // prices with tax stay prices with tax, also when the client names no price mode
        var gross = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 119m)) with { PriceMode = PriceMode.Gross })));
        var back = await app.DocsAsync(company, d => d.CreateCounterAsync(gross.Id, new CounterInput()));
        var sent = await app.DocsAsync(company, d => d.UpdateAsync(back.Id, DocumentsFactory.Input() with
        {
            Lines = [new DocumentLineInput { Id = back.Lines[0].Id, Name = "Position 1", Quantity = -1m, UnitPrice = 119m }],
        }, back.Revision));
        Assert.Equal((PriceMode.Gross, -119m), (sent.PriceMode, sent.Totals.Gross));
    }

    [DatabaseFact]
    public async Task A_withdrawn_correction_gives_its_quantity_back()
    {
        var company = await app.CompanyAsync();
        var original = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (10m, 20m)));
        var correction = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput([new CounterLineInput(original.Lines[0].Id, 4m)]))));
        await app.DocsAsync(company, d => d.TransitionAsync(correction.Id, "withdraw", correction.Revision, "Irrtum"));

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        Assert.Equal(-10m, Assert.Single(counter.Lines).Quantity);
        await app.IssueAsync(company, counter);
        Assert.Equal(DocumentPhase.Cancelled, (await app.DocsAsync(company, d => d.GetAsync(original.Id)))!.Phase);
    }

    private Task SmallBusinessAsync(long company, bool small) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { SmallBusiness = small }, current.Revision);
    });
}
