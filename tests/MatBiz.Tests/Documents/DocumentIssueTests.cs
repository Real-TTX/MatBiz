using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

[Collection(DocumentsCollection.Name)]
public sealed class DocumentIssueTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task Issuing_takes_the_number_in_the_same_transaction()
    {
        var company = await app.CompanyAsync();
        var first = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));
        var second = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));

        // two issues at the same moment: the second waits for the counter of the first and gets the next number
        app.Probe.IssueDelay = TimeSpan.FromMilliseconds(300);
        DocumentDto[] issued;
        try
        {
            issued = await Task.WhenAll(app.IssueAsync(company, first), app.IssueAsync(company, second));
        }
        finally
        {
            app.Probe.IssueDelay = TimeSpan.Zero;
        }

        Assert.Equal(["TN-0001", "TN-0002"], issued.Select(d => d.Number).Order());
        Assert.All(issued, d => Assert.Equal((DocumentPhase.Issued, "open"), (d.Phase, d.State)));
        Assert.All(issued, d => Assert.Matches("^[0-9a-f]{64}$", d.ContentHash!));
        Assert.All(issued, d => Assert.Equal("Belege", d.Seller!.Name![..6]));

        // a step of the issue fails: the document stays a draft and the number is not used
        var third = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));
        app.Probe.FailingIssue[company] = true;
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.IssueAsync(company, third));
        }
        finally
        {
            app.Probe.FailingIssue.TryRemove(company, out _);
        }

        var still = await app.DocsAsync(company, d => d.GetAsync(third.Id));
        Assert.Equal((DocumentPhase.Draft, (string?)null, (string?)null), (still!.Phase, still.Number, still.ContentHash));
        Assert.Equal("TN-0003", (await app.IssueAsync(company, still)).Number);

        // the handler heard every issue, and its event is in the outbox with the change
        Assert.Equal(3, app.Probe.Heard.Count(h => issued.Select(d => d.Id).Append(third.Id).Contains(h.Document) && h.Action == "issue"));
        Assert.Equal(3, (await app.OutboxAsync(company)).Count(e => e.StartsWith(TestDocumentsModule.IssuedEvent + " ", StringComparison.Ordinal)));
    }

    [DatabaseFact]
    public async Task A_note_is_not_withdrawn_while_a_bill_made_from_it_is_issued()
    {
        var company = await app.CompanyAsync();
        app.Probe.KeepingSources[company] = true;
        var (note, bill) = await NoteAndBillAsync();
        var (other, otherBill) = await NoteAndBillAsync();
        app.Probe.IssueDelay = TimeSpan.FromMilliseconds(500);
        try
        {
            // the bill is being issued: whoever withdraws the note waits for it, then is told that it has a bill
            var issuing = app.IssueAsync(company, bill);
            await UntilAsync(() => app.Probe.Issuing.Contains(bill.Id));
            Assert.Equal("has_successors", (await Assert.ThrowsAsync<BizException>(() => WithdrawAsync(note))).Code);
            Assert.Equal((DocumentPhase.Issued, DocumentPhase.Issued), ((await issuing).Phase, (await app.DocsAsync(company, d => d.GetAsync(note.Id)))!.Phase));

            // the note is being withdrawn: the issue of the bill waits for it, then its source is gone
            var withdrawing = WithdrawAsync(other);
            await UntilAsync(() => app.Probe.Heard.Any(h => h.Document == other.Id && h.Action == "withdraw"));
            var refused = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, otherBill));
            Assert.Equal("source_cancelled", Assert.Single(refused.Problems).Code);
            Assert.Equal(DocumentPhase.Cancelled, (await withdrawing).Phase);
        }
        finally
        {
            app.Probe.IssueDelay = TimeSpan.Zero;
        }

        async Task<(DocumentDto Note, DocumentDto Bill)> NoteAndBillAsync()
        {
            var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m)));
            return (issued, await app.DocsAsync(company, d => d.CreateSuccessorAsync(new SuccessorInput(TestDocumentsModule.Bill, [issued.Id]))));
        }

        Task<DocumentDto> WithdrawAsync(DocumentDto document) => app.DocsAsync(company, d => d.TransitionAsync(document.Id, "withdraw", document.Revision, "Kunde sagt ab"));

        static async Task UntilAsync(Func<bool> reached)
        {
            for (var round = 0; round < 400 && !reached(); round++)
            {
                await Task.Delay(10);
            }

            Assert.True(reached());
        }
    }

    [DatabaseFact]
    public async Task Issuing_one_draft_twice_at_once_is_a_conflict()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m));

        // a double click: both ask with the revision of the draft
        app.Probe.IssueDelay = TimeSpan.FromMilliseconds(500);
        var tries = new[] { app.IssueAsync(company, draft), app.IssueAsync(company, draft) };
        try
        {
            await Task.WhenAll(tries);
        }
        catch (BizConflictException)
        {
            // looked at below
        }
        finally
        {
            app.Probe.IssueDelay = TimeSpan.Zero;
        }

        Assert.Equal("TN-0001", (await Assert.Single(tries, t => t.IsCompletedSuccessfully)).Number);
        Assert.IsType<BizConflictException>(Assert.Single(tries, t => t.IsFaulted).Exception!.InnerException);
        Assert.Equal(2, await app.AsAsync(TestActors.Admin(company), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<Kernel.Documents.Output.DocumentArtifact>().CountAsync(a => a.DocumentAppId == draft.Id)));

        // no number is lost
        Assert.Equal("TN-0002", (await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 500m)))).Number);
    }

    [DatabaseFact]
    public async Task An_issued_document_never_changes()
    {
        var company = await app.CompanyAsync();
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 50m)));

        var update = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.UpdateAsync(issued.Id, DocumentsFactory.Input((1m, 1m)), issued.Revision)));
        Assert.Equal(DocumentGuard.IssuedCode, update.Code);
        var delete = await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, async d =>
        {
            await d.DeleteDraftAsync(issued.Id, issued.Revision);
            return true;
        }));
        Assert.Equal(DocumentGuard.IssuedCode, delete.Code);

        // straight through the context: the head, a line, a new line, a soft delete; each save breaks off
        await Refused(db => db.Set<Document>().SingleAsync(d => d.AppId == issued.Id), d => d.Subject = "anders");
        await Refused(db => db.Set<Document>().SingleAsync(d => d.AppId == issued.Id), d => d.GrossTotal = 1m);
        await Refused(db => db.Set<DocumentLine>().SingleAsync(l => l.AppId == issued.Lines[0].Id), l => l.Quantity = 3m);
        await Refused(db => db.Set<Document>().SingleAsync(d => d.AppId == issued.Id), d => d.UpdateState = UpdateState.Deleted);
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var document = await db.Set<Document>().SingleAsync(d => d.AppId == issued.Id);
            db.Add(new DocumentLine { DocumentId = document.Id, Name = "dazu", Quantity = 1m });
            Assert.Equal(DocumentGuard.IssuedCode, (await Assert.ThrowsAsync<BizException>(() => db.SaveChangesAsync())).Code);
        });

        // the state fields may change
        var done = await app.DocsAsync(company, d => d.TransitionAsync(issued.Id, "finish", issued.Revision));
        Assert.Equal(("done", DocumentPhase.Issued, issued.ContentHash), (done.State, done.Phase, done.ContentHash));
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(issued.Id))).IsValid);

        // a line changed behind MatBiz's back
        await app.AsAsync(TestActors.Admin(company), sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var sql = "UPDATE \"" + db.DatabaseSchema + "\".\"DocumentLine\" SET \"Name\" = 'Gefaelscht' WHERE \"AppId\" = {0}";
            return db.Database.ExecuteSqlRawAsync(sql, issued.Lines[0].Id);
        });
        var verified = await app.DocsAsync(company, d => d.VerifyAsync(issued.Id));
        Assert.False(verified.IsValid);
        Assert.Equal(issued.ContentHash, verified.StoredHash);
        Assert.NotEqual(verified.StoredHash, verified.ComputedHash);

        // the moment of the issue belongs to what is fixed: turning it back shows
        var dated = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m)));
        await app.AsAsync(TestActors.Admin(company), sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var sql = "UPDATE \"" + db.DatabaseSchema + "\".\"Document\" SET \"IssuedAt\" = \"IssuedAt\" - interval '1 day' WHERE \"AppId\" = {0}";
            return db.Database.ExecuteSqlRawAsync(sql, dated.Id);
        });
        Assert.False((await app.DocsAsync(company, d => d.VerifyAsync(dated.Id))).IsValid);

        async Task Refused<T>(Func<KernelDbContext, Task<T>> load, Action<T> change)
        {
            await app.AsAsync(TestActors.Admin(company), async sp =>
            {
                var db = sp.GetRequiredService<KernelDbContext>();
                change(await load(db));
                var refused = await Assert.ThrowsAsync<BizException>(() => db.SaveChangesAsync());
                Assert.Equal(DocumentGuard.IssuedCode, refused.Code);
            });
        }
    }

    [DatabaseFact]
    public async Task The_snapshot_survives_changes_of_company_and_contact()
    {
        var company = await app.CompanyAsync("Klang");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 100m));
        var issued = await app.IssueAsync(company, draft);
        var sellerName = issued.Seller!.Name;

        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var current = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await sp.GetRequiredService<CompanyService>().SaveAsync(current.Id, current.ToInput() with { Name = "Ganz anders GmbH", City = "Bremen" }, current.Revision);
        });

        // the contact is a value of the document: a later draft with another name changes nothing of the issued one
        await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with
        {
            ContactId = issued.ContactId,
            Contact = new DocumentPartyDto { Name = "Neuer Name", Country = "DE" },
        }));

        var again = await app.DocsAsync(company, d => d.GetAsync(issued.Id));
        Assert.Equal(sellerName, again!.Seller!.Name);
        Assert.Null(again.Seller.City);
        Assert.Equal("Hafenkneipe", again.Contact!.Name);
        Assert.Equal("Kai 1", again.BillingAddress!.Street);
        Assert.Equal(issued.ContentHash, again.ContentHash);
        Assert.True((await app.DocsAsync(company, d => d.VerifyAsync(issued.Id))).IsValid);

        // a draft takes the company as it is now
        var later = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m)));
        Assert.Equal(("Ganz anders GmbH", "Bremen"), (later.Seller!.Name, later.Seller.City));
    }

    [DatabaseFact]
    public async Task Issuing_is_refused_while_problems_block()
    {
        var company = await app.CompanyAsync();

        var empty = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input()));
        Assert.Contains(empty.Problems, p => p.Code == "lines_missing");
        var noLines = await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, empty));
        Assert.Equal("document_problems", noLines.Code);
        Assert.Contains(noLines.Problems, p => p.Code == "lines_missing");

        var noAddress = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { BillingAddress = null }));
        Assert.Contains((await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, noAddress))).Problems, p => p.Code == "address_missing");

        var old = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 1m)) with { SupplyDate = new DateOnly(2019, 5, 1) }));
        Assert.Contains(old.Problems, p => p.Code == TaxProblems.RateMissing && p.LineId == old.Lines[0].Id);
        Assert.Contains((await Assert.ThrowsAsync<DocumentProblemsException>(() => app.IssueAsync(company, old))).Problems, p => p.Code == TaxProblems.RateMissing);

        // none of them used a number
        Assert.Equal("TN-0001", (await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 1m)))).Number);
    }

    [DatabaseFact]
    public async Task A_transition_checks_its_right_its_reason_and_where_it_starts()
    {
        var company = await app.CompanyAsync();
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));
        var writer = TestActors.Person(company, TestDocumentsModule.Read, TestDocumentsModule.Write);

        var dto = await app.AsAsync(writer, sp => sp.GetRequiredService<IDocuments>().GetAsync(draft.Id));
        Assert.Empty(dto!.Actions);
        var forbidden = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(writer, sp => sp.GetRequiredService<IDocuments>().TransitionAsync(draft.Id, "issue", draft.Revision)));
        Assert.Equal("forbidden", forbidden.Code);
        Assert.Equal("action_not_allowed", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.TransitionAsync(draft.Id, "finish", draft.Revision)))).Code);

        var issued = await app.IssueAsync(company, draft);
        Assert.Equal(["finish", "withdraw"], issued.Actions.Select(a => a.Action));
        Assert.Equal("required", (await Assert.ThrowsAsync<BizException>(() => app.DocsAsync(company, d => d.TransitionAsync(issued.Id, "withdraw", issued.Revision)))).Code);
        var withdrawn = await app.DocsAsync(company, d => d.TransitionAsync(issued.Id, "withdraw", issued.Revision, "Kunde sagt ab"));
        Assert.Equal((DocumentPhase.Cancelled, "void", "Kunde sagt ab"), (withdrawn.Phase, withdrawn.State, withdrawn.StateReason));
        Assert.Empty(withdrawn.Actions);
    }
}
