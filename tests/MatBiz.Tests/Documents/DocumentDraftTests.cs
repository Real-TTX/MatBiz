using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

[Collection(DocumentsCollection.Name)]
public sealed class DocumentDraftTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task A_draft_is_created_changed_and_deleted()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 12.99m), (1m, 100m));

        Assert.Equal((DocumentKind.Regular, DocumentPhase.Draft, "draft"), (draft.Kind, draft.Phase, draft.State));
        Assert.Null(draft.Number);
        Assert.Equal(TaxCaseKeys.Taxable, draft.TaxCase);
        Assert.Equal(new DateOnly(2026, 6, 15), draft.DocumentDate);
        Assert.Equal([25.98m, 100m], draft.Lines.Select(l => l.Amount));
        Assert.Equal((125.98m, 23.94m, 149.92m), (draft.Totals.Net, draft.Totals.Tax, draft.Totals.Gross));
        Assert.Empty(draft.Problems);
        Assert.Equal(["issue"], draft.Actions.Select(a => a.Action));

        // the whole document again: one line changed, one gone, one new; the lines keep their ids
        var first = draft.Lines[0];
        var input = DocumentsFactory.Input() with
        {
            Subject = "Feier",
            DiscountPercent = 10m,
            Lines =
            [
                new DocumentLineInput { Id = first.Id, Name = first.Name, Quantity = 3m, UnitPrice = 12.99m },
                new DocumentLineInput { Kind = DocumentLineKind.Text, Name = "Danke" },
                new DocumentLineInput { Name = "Brot", Quantity = 1m, UnitPrice = 10m, RateClass = TaxRateClasses.Reduced },
            ],
        };
        var changed = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, input, draft.Revision));

        Assert.Equal(draft.Revision + 1, changed.Revision);
        Assert.Equal(first.Id, changed.Lines[0].Id);
        Assert.Equal([38.97m, 0m, 10m], changed.Lines.Select(l => l.Amount));
        Assert.Equal([19m, 0m, 7m], changed.Lines.Select(l => l.TaxPercent));
        Assert.Equal((48.97m, 4.90m, 44.07m), (changed.Totals.LinesTotal, changed.Totals.Discount, changed.Totals.Net));
        Assert.Equal("Feier", (await app.DocsAsync(company, d => d.GetAsync(draft.Id)))!.Subject);

        // the line that is gone stays as a deleted row
        var rows = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<KernelDbContext>().Set<DocumentLine>()
            .IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).Where(l => l.Document!.AppId == draft.Id).Select(l => l.UpdateState).ToListAsync());
        Assert.Equal(4, rows.Count);
        Assert.Equal(1, rows.Count(s => s == UpdateState.Deleted));

        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, changed.Revision);
            return true;
        });
        Assert.Null(await app.DocsAsync(company, d => d.GetAsync(draft.Id)));
    }

    [DatabaseFact]
    public async Task An_old_revision_is_a_conflict()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));
        await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input((2m, 10m)), draft.Revision));

        var conflict = await Assert.ThrowsAsync<BizConflictException>(() => app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input((3m, 10m)), draft.Revision)));
        Assert.Equal(draft.Revision + 1, conflict.CurrentRevision);
        await Assert.ThrowsAsync<BizConflictException>(() => app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, draft.Revision);
            return true;
        }));
    }

    [DatabaseFact]
    public async Task A_draft_with_a_problem_is_saved_and_names_it()
    {
        var company = await app.CompanyAsync();
        var input = DocumentsFactory.Input((1m, 100m)) with
        {
            Contact = new DocumentPartyDto { Name = "Bistro Lyon", Country = "FR", IsBusiness = true },
            TaxCase = TaxCaseKeys.IntraEuSupply,
        };

        var draft = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input));

        var problem = Assert.Single(draft.Problems, p => p.Code == TaxProblems.BuyerVatIdMissing);
        Assert.True(problem.Blocking);
        Assert.Equal("Contact.VatId", problem.Field);
        Assert.NotEqual("doc.Problem." + TaxProblems.BuyerVatIdMissing, problem.Text);
        var stored = await app.DocsAsync(company, d => d.GetAsync(draft.Id));
        Assert.Contains(stored!.Problems, p => p.Code == TaxProblems.BuyerVatIdMissing);
        Assert.Equal(0m, stored.Totals.Tax);
    }

    [DatabaseFact]
    public async Task The_document_of_another_company_is_invisible()
    {
        var mine = await app.CompanyAsync();
        var other = await app.CompanyAsync();
        var draft = await app.DraftAsync(mine, TestDocumentsModule.Note, (1m, 10m));

        Assert.Null(await app.DocsAsync(other, d => d.GetAsync(draft.Id)));
        await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(other, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input((1m, 1m)), draft.Revision)));
        Assert.Equal(0, (await app.DocsAsync(other, d => d.ListAsync(new DocumentQuery(TestDocumentsModule.Note)))).Total);
        Assert.Equal(1, (await app.DocsAsync(mine, d => d.ListAsync(new DocumentQuery(TestDocumentsModule.Note, Search: "hafen")))).Matching);
    }

    [DatabaseFact]
    public async Task A_deleted_draft_tells_the_modules()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));

        await app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(draft.Id, draft.Revision);
            return true;
        });

        var deleted = Assert.Single(await app.OutboxAsync(company), e => e.StartsWith(DocumentEvents.Deleted + " ", StringComparison.Ordinal));
        var payload = JsonDocument.Parse(deleted[(DocumentEvents.Deleted.Length + 1)..]).RootElement;
        Assert.Equal(draft.Id, payload.GetProperty("appId").GetGuid());
        Assert.Equal(TestDocumentsModule.Note, payload.GetProperty("typeId").GetString());
    }

    [DatabaseFact]
    public async Task An_extension_of_lines_lets_a_draft_pass_what_it_refuses_at_the_issue()
    {
        var company = await app.CompanyAsync();
        var input = DocumentsFactory.Input() with
        {
            Lines =
            [
                new DocumentLineInput
                {
                    Name = "Plattenspieler", Quantity = 1m, UnitPrice = 300m,
                    Extensions = new Dictionary<string, JsonElement> { ["test.check"] = JsonSerializer.SerializeToElement(new { ok = false }) },
                    Fields = new Dictionary<string, JsonElement> { ["color"] = JsonSerializer.SerializeToElement("black"), ["size"] = JsonSerializer.SerializeToElement("XL") },
                },
            ],
        };

        var draft = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input));
        Assert.Empty(draft.Problems);
        var line = Assert.Single(draft.Lines);
        Assert.False(line.Extensions["test.check"].GetProperty("ok").GetBoolean());
        Assert.Equal("black", line.Fields["color"].GetString());
        Assert.False(line.Fields.ContainsKey("size"));

        var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, draft));
        var problem = Assert.Single(refused.Problems);
        Assert.Equal(("ext.test.check.ok", line.Id), (problem.Code, problem.LineId));
        Assert.Null((await app.DocsAsync(company, d => d.GetAsync(draft.Id)))!.Number);

        var fixedInput = input with { Lines = [input.Lines[0] with { Id = line.Id, Extensions = new Dictionary<string, JsonElement> { ["test.check"] = JsonSerializer.SerializeToElement(new { ok = true }) } }] };
        var ready = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, fixedInput, draft.Revision));
        Assert.Equal(DocumentPhase.Issued, (await app.IssueAsync(company, ready)).Phase);
    }

    [DatabaseFact]
    public async Task The_dates_of_sending_change_after_the_issue()
    {
        var company = await app.CompanyAsync();
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m)));

        await app.DocsAsync(company, d => d.SetSentDatesAsync(issued.Id, new DateOnly(2026, 6, 16)));
        var again = await app.DocsAsync(company, d => d.SetSentDatesAsync(issued.Id, new DateOnly(2026, 6, 20)));

        Assert.Equal((new DateOnly(2026, 6, 16), new DateOnly(2026, 6, 20)), (again.FirstSentDate!.Value, again.LastSentDate!.Value));
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(issued.Id))).IsValid);
    }

    [DatabaseFact]
    public async Task Calculating_saves_nothing_and_a_type_numbered_when_made_shows_its_next_number()
    {
        var company = await app.CompanyAsync();
        var calculated = await app.DocsAsync(company, d => d.CalculateAsync(TestDocumentsModule.OrderId, DocumentsFactory.Input((1m, 50m))));
        Assert.Equal("TO-0001", calculated.Number);
        Assert.Equal(59.50m, calculated.Totals.Gross);
        Assert.Null(await app.DocsAsync(company, d => d.GetAsync(calculated.Id)));

        var order = await app.DraftAsync(company, TestDocumentsModule.OrderId, (1m, 50m));
        Assert.Equal("TO-0001", order.Number);
    }

    [DatabaseFact]
    public async Task Payment_terms_start_with_four_and_keep_one_default()
    {
        var company = await app.CompanyAsync();
        var terms = await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync());

        Assert.Equal(["Sofort", "14 Tage netto", "30 Tage netto", "14 Tage netto, 2 % Skonto in 7 Tagen"], terms.Select(t => t.Name));
        Assert.Equal("14 Tage netto", Assert.Single(terms, t => t.IsDefault).Name);
        await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IPaymentTerms>().SaveAsync(new PaymentTermInput(null, "60 Tage", 60), null)));

        var saved = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IPaymentTerms>().SaveAsync(new PaymentTermInput(null, "60 Tage", 60, IsDefault: true), null));
        var after = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync());
        Assert.Equal(saved.Id, Assert.Single(after, t => t.IsDefault).Id);
        Assert.Equal(5, after.Count);
    }

    [DatabaseFact]
    public async Task A_line_that_was_removed_comes_back_with_its_id()
    {
        var company = await app.CompanyAsync();
        var note = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 10m)));
        var draft = await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [note.Id])));
        var line = new DocumentLineInput { Id = draft.Lines[0].Id, Name = "Position 1", Quantity = 2m, UnitPrice = 10m };

        var without = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input(), draft.Revision));
        Assert.Empty(without.Lines);
        var back = await app.DocsAsync(company, d => d.UpdateAsync(draft.Id, DocumentsFactory.Input() with { Lines = [line] }, without.Revision));

        // it is the line it was: from the same line of the note
        Assert.Equal((line.Id!.Value, note.Lines[0].Id, 20m), (back.Lines[0].Id, back.Lines[0].SourceLineId!.Value, back.Totals.Net));
        var stored = await app.DocsAsync(company, d => d.GetAsync(draft.Id));
        Assert.Equal(line.Id, Assert.Single(stored!.Lines).Id);

        // the id of a line of another document stays there: the new line gets one of its own
        var copy = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input() with { Lines = [line, line with { Id = note.Lines[0].Id }] }));
        Assert.Equal(2, copy.Lines.Count);
        Assert.DoesNotContain(copy.Lines, l => l.Id == line.Id || l.Id == note.Lines[0].Id);
        Assert.All(copy.Lines, l => Assert.Null(l.SourceLineId));

        // an id of another company is taken too, without saying whose it is
        var foreign = await Assert.ThrowsAsync<BizException>(async () =>
        {
            var other = await app.CompanyAsync();
            await app.DocsAsync(other, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input() with { Lines = [line] }));
        });
        Assert.Equal(("id_taken", "Id"), (foreign.Code, foreign.Field));

        // what is only worked out keeps the ids the client sent, so it finds its lines again
        Assert.Equal(line.Id, (await app.DocsAsync(company, d => d.CalculateAsync(TestDocumentsModule.Note, DocumentsFactory.Input() with { Lines = [line] }))).Lines[0].Id);
    }

    [DatabaseFact]
    public async Task A_deleted_payment_term_comes_back_with_its_id()
    {
        var company = await app.CompanyAsync();
        var admin = TestActors.Admin(company);
        var term = (await app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentTerms>().ListAsync()))[2];
        await app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentTerms>().DeleteAsync(term.Id));

        var saved = await app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentTerms>().SaveAsync(new PaymentTermInput(term.Id, "30 Tage", 30), null));
        Assert.Equal((term.Id, "30 Tage"), (saved.Id, saved.Name));
        Assert.Contains(await app.AsAsync(admin, sp => sp.GetRequiredService<IPaymentTerms>().ListAsync()), t => t.Id == term.Id);
    }

    [DatabaseFact]
    public async Task The_id_of_a_payment_term_of_another_company_is_refused()
    {
        var (one, other) = (await app.CompanyAsync(), await app.CompanyAsync());
        var term = (await app.AsAsync(TestActors.Admin(one), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync()))[2];

        // the terms copied from one company to the other with their ids, as the default too
        var refused = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Admin(other), sp => sp.GetRequiredService<IPaymentTerms>().SaveAsync(new PaymentTermInput(term.Id, term.Name, term.NetDays, IsDefault: true), null)));
        Assert.Equal(("id_taken", nameof(PaymentTermInput.Id)), (refused.Code, refused.Field));

        var terms = await app.AsAsync(TestActors.Admin(other), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync());
        Assert.Equal((4, "14 Tage netto"), (terms.Count, Assert.Single(terms, t => t.IsDefault).Name));
    }

    [DatabaseFact]
    public async Task Two_first_reads_at_once_make_the_payment_terms_once()
    {
        var company = await app.CompanyAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync())));

        var terms = await app.AsAsync(TestActors.Person(company), sp => sp.GetRequiredService<IPaymentTerms>().ListAsync());
        Assert.Equal(4, terms.Count);
        Assert.Single(terms, t => t.IsDefault);
    }

    [DatabaseFact]
    public async Task A_text_above_the_limit_is_refused_at_its_field()
    {
        var company = await app.CompanyAsync();
        var longText = new string('x', 20_000);
        var input = DocumentsFactory.Input((1m, 1m));

        await Refused("IntroText", input with { IntroText = longText });
        await Refused("ClosingText", input with { ClosingText = longText });
        await Refused("Lines.Description", input with { Lines = [input.Lines[0] with { Description = longText }] });
        var allowed = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input with { IntroText = longText[..10_000] }));
        Assert.Equal(10_000, allowed.IntroText!.Length);

        async Task Refused(string field, DocumentInput bad)
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, bad)));
            Assert.Equal(("invalid", field), (refused.Code, refused.Field));
        }
    }

    [DatabaseFact]
    public async Task An_amount_too_large_to_store_is_refused()
    {
        var company = await app.CompanyAsync();
        await Refused(DocumentsFactory.Input((99_999_999_999m, 99_999_999_999_999m)));

        // each line fits, the sum does not; the net fits, the gross does not; the discount is spread over amounts that fit
        await Refused(DocumentsFactory.Input((90m, 99_999_999_999_999m), (90m, 99_999_999_999_999m)));
        await Refused(DocumentsFactory.Input((90m, 99_999_999_999_999m)));
        var spread = DocumentsFactory.Input((80m, 99_999_999_999_999m)) with { DiscountAmount = 9_999_999_999_999_999m };
        await Refused(spread with { Lines = [spread.Lines[0], spread.Lines[0] with { RateClass = TaxRateClasses.Reduced, Quantity = -79m }] });

        var fits = await app.DraftAsync(company, TestDocumentsModule.Note, (80m, 99_999_999_999_999m));
        Assert.Equal(fits.Totals.Gross, (await app.DocsAsync(company, d => d.GetAsync(fits.Id)))!.Totals.Gross);

        async Task Refused(DocumentInput input)
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));
            Assert.Equal(("invalid", "doc.Error.AmountTooLarge", "Lines"), (refused.Code, refused.TextKey, refused.Field));
            Assert.Equal("invalid", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.CalculateAsync(TestDocumentsModule.Note, input)))).Code);
        }
    }

    [DatabaseFact]
    public async Task The_day_of_a_document_is_the_day_of_the_company()
    {
        var company = await app.CompanyAsync();
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { TimeZone = "Pacific/Auckland" }, current.Revision);
        });

        // the clock of the tests stands at 2026-06-15 08:00 UTC: 20:00 in Auckland, still the 14th in Pago Pago (UTC-11)
        var traveller = TestActors.Admin(company) with { TimeZone = "Pacific/Pago_Pago" };
        var draft = await app.AsAsync(traveller, sp => sp.GetRequiredService<IDocuments>().CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { PaymentTermDays = 14 }));
        Assert.Equal((new DateOnly(2026, 6, 15), new DateOnly(2026, 6, 29)), (draft.DocumentDate, draft.DueDate!.Value));

        // the editor offers the same day, for a new document and for a copy
        var (fresh, copy) = await app.AsAsync(traveller, async sp =>
        {
            var editor = sp.GetRequiredService<IDocumentEditor>();
            return (await editor.NewAsync(TestDocumentsModule.Note, new DocumentDefaults(ValidDays: 30)), await editor.CopyAsync(draft.Id));
        });
        Assert.Equal((new DateOnly(2026, 6, 15), new DateOnly(2026, 7, 15), new DateOnly(2026, 6, 15)), (fresh.DocumentDate!.Value, fresh.ValidUntil!.Value, copy.DocumentDate!.Value));
    }
}
