using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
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
}
