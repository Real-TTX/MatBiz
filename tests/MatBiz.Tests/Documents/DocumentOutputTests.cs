using System.Text.Json;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>The paper of the documents (V-07): drafts drawn fresh, issued documents from what was stored in the transaction of the issue.</summary>
[Collection(DocumentsCollection.Name)]
public sealed class DocumentOutputTests(DocumentsFactory app)
{
    [DatabaseFact]
    public async Task A_draft_is_drawn_fresh_and_an_issued_document_returns_the_stored_bytes()
    {
        var company = await app.CompanyAsync("Papier");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (2m, 50m));

        var fresh = await OutputAsync(company, o => o.PdfAsync(draft.Id));
        Assert.Equal("application/pdf", fresh.ContentType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(fresh.Content, 0, 4), StringComparison.Ordinal);
        Assert.Contains("ENTWURF", fresh.FileName, StringComparison.Ordinal);
        Assert.Empty(await OutputAsync(company, o => o.ArtifactsAsync(draft.Id)));

        var issued = await app.IssueAsync(company, draft);
        var first = await OutputAsync(company, o => o.PdfAsync(issued.Id));
        var second = await OutputAsync(company, o => o.PdfAsync(issued.Id));
        Assert.Equal(first.Content, second.Content);
        Assert.Equal(first.Sha256, second.Sha256);
        Assert.Equal("TN-0001", issued.Number);
        Assert.Contains("TN-0001", first.FileName, StringComparison.Ordinal);

        var files = await OutputAsync(company, o => o.ArtifactsAsync(issued.Id));
        Assert.Equal([DocumentArtifactKind.Pdf, DocumentArtifactKind.PrintModel], files.Select(f => f.Kind));
        Assert.Equal(first.Sha256, files[0].Sha256);
        Assert.Equal(first.Content.LongLength, files[0].Length);

        // stationery, logo and master data change: the issued document stays as it was
        await ChangePaperAsync(company);
        var later = await OutputAsync(company, o => o.PdfAsync(issued.Id));
        Assert.Equal(first.Content, later.Content);
        Assert.Equal(first.Sha256, later.Sha256);

        // a draft follows today's paper
        var next = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));
        Assert.NotEqual(fresh.Sha256, (await OutputAsync(company, o => o.PdfAsync(next.Id))).Sha256);
    }

    [DatabaseFact]
    public async Task Issuing_stores_the_pdf_in_the_same_transaction()
    {
        var company = await app.CompanyAsync("Papier");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 100m));

        app.Probe.FailingPrint[company] = true;
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => app.IssueAsync(company, draft));
        }
        finally
        {
            app.Probe.FailingPrint.TryRemove(company, out _);
        }

        // neither a number nor a stored file
        var still = await app.DocsAsync(company, d => d.GetAsync(draft.Id));
        Assert.Equal((DocumentPhase.Draft, (string?)null), (still!.Phase, still.Number));
        Assert.Equal(0, await ArtifactCountAsync(company, draft.Id));

        // the next try takes the first number and stores both files
        var issued = await app.IssueAsync(company, still);
        Assert.Equal("TN-0001", issued.Number);
        Assert.Equal(2, await ArtifactCountAsync(company, draft.Id));

        // the files of an issued document are never changed or deleted
        await Assert.ThrowsAsync<InvalidOperationException>(() => app.AsAsync(TestActors.Admin(company), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var artifact = await db.Set<DocumentArtifact>().FirstAsync(a => a.DocumentAppId == draft.Id);
            artifact.FileName = "anders.pdf";
            await db.SaveChangesAsync();
        }));
    }

    [DatabaseFact]
    public async Task The_preview_of_an_issued_document_keeps_the_paper_of_the_day_of_issue()
    {
        var company = await app.CompanyAsync("Papier");
        var draft = await app.DraftAsync(company, TestDocumentsModule.Note, (3m, 20m));
        var draftBefore = await OutputAsync(company, o => o.PreviewAsync(draft.Id));
        var issued = await app.IssueAsync(company, await app.DraftAsync(company, TestDocumentsModule.Note, (3m, 20m)));

        var before = await OutputAsync(company, o => o.PreviewAsync(issued.Id));
        Assert.Equal((1, 1, 110), (before.Page, before.PageCount, before.Dpi));
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], before.Content.Take(4));

        await ChangePaperAsync(company);
        var after = await OutputAsync(company, o => o.PreviewAsync(issued.Id));
        Assert.Equal(before.Content, after.Content);

        // the draft is drawn with today's paper
        Assert.NotEqual(draftBefore.Content, (await OutputAsync(company, o => o.PreviewAsync(draft.Id))).Content);

        // 300 dpi for printing: a larger picture; outside 72 to 300 dpi and beyond the last page: refused at the field
        var print = await OutputAsync(company, o => o.PreviewAsync(issued.Id, 1, 300));
        Assert.True(print.Content.Length > after.Content.Length);
        Assert.Equal("dpi", (await Assert.ThrowsAsync<Contracts.BizException>(() => OutputAsync(company, o => o.PreviewAsync(issued.Id, 1, 301)))).Field);
        var beyond = await Assert.ThrowsAsync<Contracts.BizException>(() => OutputAsync(company, o => o.PreviewAsync(issued.Id, 2)));
        Assert.Equal("page", beyond.Field);
        Assert.Contains("Seiten: 1", Text.In("de", beyond.TextKey, [.. beyond.Args]), StringComparison.Ordinal);
        Assert.Contains("Pages: 1", Text.In("en", beyond.TextKey, [.. beyond.Args]), StringComparison.Ordinal);
        foreach (var (missing, text) in new[] { (2, "doc.Error.Page"), (0, "doc.Error.Page"), (IDocumentOutput.MaxPreviewPages + 1, "doc.Error.PreviewPages") })
        {
            var refused = await Assert.ThrowsAsync<Contracts.BizException>(() => OutputAsync(company, o => o.PreviewAsync(issued.Id, missing)));
            Assert.Equal(("page", text), (refused.Field, refused.TextKey));
        }
    }

    [DatabaseFact]
    public async Task A_long_reference_is_printed_and_never_stops_an_issue()
    {
        var company = await app.CompanyAsync("Papier");
        var reference = "Bestellung 4711 vom 12.11.2026, Abteilung Einkauf Nord ".PadRight(200, 'W');
        var draft = await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, DocumentsFactory.Input((1m, 100m)) with { Reference = reference }));
        Assert.Equal(200, draft.Reference!.Length);

        Assert.NotEmpty((await OutputAsync(company, o => o.PdfAsync(draft.Id))).Content);
        Assert.NotEmpty((await OutputAsync(company, o => o.PreviewAsync(draft.Id))).Content);
        var issued = await app.IssueAsync(company, draft);
        Assert.Equal("TN-0001", issued.Number);
        Assert.Equal(reference, Fact(await PrintAsync(company, issued.Id), "Ihre Referenz"));
    }

    [DatabaseFact]
    public async Task An_intra_eu_invoice_prints_the_vat_id_of_the_buyer()
    {
        var company = await app.CompanyAsync("Papier");
        await MasterAsync(company, c => c with { VatId = "DE318204667" });
        var input = DocumentsFactory.Input((1m, 100m)) with
        {
            Contact = new DocumentPartyDto { Name = "Bistro Lyon", Country = "FR", IsBusiness = true, VatId = "FR40303265045" },
            BillingAddress = new DocumentAddressDto { Name = "Bistro Lyon", Street = "Rue 1", PostalCode = "69001", City = "Lyon", Country = "FR" },
            TaxCase = "intra-eu-supply",
        };
        var issued = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, input)));
        Assert.Contains((await PrintAsync(company, issued.Id)).Document.Facts, f => f.Value == "FR40303265045");

        // the document that takes it back names it too
        var note = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));
        var counter = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateCounterAsync(note.Id, new CounterInput())));
        Assert.Contains((await PrintAsync(company, counter.Id)).Document.Facts, f => f.Value == "FR40303265045");

        // a sale at home does not
        var home = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Bill, DocumentsFactory.Input((1m, 100m)) with
        {
            Contact = new DocumentPartyDto { Name = "Hafenkneipe", Country = "DE", IsBusiness = true, VatId = "DE318204667" },
        })));
        Assert.DoesNotContain((await PrintAsync(company, home.Id)).Document.Facts, f => f.Value == "DE318204667");
    }

    [DatabaseFact]
    public async Task A_cancellation_asks_for_no_payment()
    {
        var company = await app.CompanyAsync("Papier");
        var input = DocumentsFactory.Input((1m, 100m)) with { CashDiscountPercent = 2m, CashDiscountDays = 7, PaymentTermDays = 14, Reference = "Bestellung 9" };
        var original = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input)));
        var invoice = (await PrintAsync(company, original.Id)).Document;
        Assert.Equal(2.38m, invoice.Totals.CashDiscount?.Amount);
        Assert.NotNull(Fact(invoice, "Fällig am"));
        Assert.Equal("Bestellung 9", Fact(invoice, "Ihre Referenz"));

        var counter = await app.DocsAsync(company, d => d.CreateCounterAsync(original.Id, new CounterInput()));
        var issued = await app.IssueAsync(company, counter);
        var print = (await PrintAsync(company, issued.Id)).Document;
        Assert.Null(print.Totals.CashDiscount);
        Assert.Null(print.Terms);
        Assert.Null(Fact(print, "Fällig am"));
        Assert.Null(Fact(print, "Ihre Referenz"));
        Assert.Equal(original.Number, Fact(print, "Zu Beleg"));
    }

    [DatabaseFact]
    public async Task The_terms_follow_an_own_due_date()
    {
        var company = await app.CompanyAsync("Papier");
        foreach (var days in new[] { 0, 14 })
        {
            var input = DocumentsFactory.Input((1m, 100m)) with { DocumentDate = new DateOnly(2026, 12, 22), PaymentTermDays = days };
            var own = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input with { DueDate = new DateOnly(2027, 1, 31) })));
            var terms = (await PrintAsync(company, own.Id)).Document.Terms;
            Assert.Contains("31.01.2027", terms, StringComparison.Ordinal);
            Assert.DoesNotContain("sofort", terms, StringComparison.Ordinal);
            Assert.DoesNotContain("14 Tagen", terms, StringComparison.Ordinal);

            // a due date sent back as it was computed is the term
            var term = await app.IssueAsync(company, await app.DocsAsync(company, d => d.CreateAsync(TestDocumentsModule.Note, input with { DueDate = new DateOnly(2026, 12, 22).AddDays(days) })));
            Assert.Contains(days == 0 ? "sofort" : "14 Tagen", (await PrintAsync(company, term.Id)).Document.Terms, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Two_first_issues_with_a_new_logo_at_once_both_succeed()
    {
        var company = await app.CompanyAsync("Papier");
        await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<CompanyService>().SetLogoAsync(TestImages.Png(120, 40)));

        // two types with a number range of their own: neither waits for the number of the other
        var note = await app.DraftAsync(company, TestDocumentsModule.Note, (1m, 10m));
        var bill = await app.DraftAsync(company, TestDocumentsModule.Bill, (1m, 10m));
        app.Probe.IssueDelay = TimeSpan.FromMilliseconds(400);
        try
        {
            var issued = await Task.WhenAll(app.IssueAsync(company, note), app.IssueAsync(company, bill));
            Assert.All(issued, d => Assert.Equal(DocumentPhase.Issued, d.Phase));
        }
        finally
        {
            app.Probe.IssueDelay = TimeSpan.Zero;
        }

        Assert.Equal(1, await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<KernelDbContext>().Set<PrintAsset>().CountAsync()));
    }

    /// <summary>The print model stored with an issued document.</summary>
    private Task<StoredPrintModel> PrintAsync(long company, Guid document) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var artifact = await sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().AsNoTracking()
            .SingleAsync(a => a.DocumentAppId == document && a.Kind == DocumentArtifactKind.PrintModel);
        return JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json)!;
    });

    private static string? Fact(StoredPrintModel model, string label) => Fact(model.Document, label);

    private static string? Fact(MatBiz.Rendering.PrintDocument document, string label) => document.Facts.SingleOrDefault(f => f.Label == label)?.Value;

    /// <summary>Changes the master data of <paramref name="company"/>.</summary>
    private Task MasterAsync(long company, Func<CompanyInput, CompanyInput> change) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, change(master.ToInput()), master.Revision);
    });

    private Task<T> OutputAsync<T>(long company, Func<IDocumentOutput, Task<T>> action) =>
        app.AsAsync(TestActors.Admin(company), sp => action(sp.GetRequiredService<IDocumentOutput>()));

    private Task<int> ArtifactCountAsync(long company, Guid document) =>
        app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<KernelDbContext>().Set<DocumentArtifact>().CountAsync(a => a.DocumentAppId == document));

    /// <summary>Another design and accent, a logo and another name of the company.</summary>
    private Task ChangePaperAsync(long company) => app.AsAsync(TestActors.Admin(company), async sp =>
    {
        var stationery = sp.GetRequiredService<StationeryService>();
        var current = await stationery.GetAsync();
        await stationery.SaveAsync(new StationeryInput { Design = "accent", AccentColor = "#8b5e3c", Layout = "right", Signature = "Bis bald!" }, current.Revision);
        var companies = sp.GetRequiredService<CompanyService>();
        await companies.SetLogoAsync(await File.ReadAllBytesAsync(Path.Combine(SourceTree.Root, "src", "MatBiz", "wwwroot", "img", "icon-192.png")));
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await companies.SaveAsync(master.Id, master.ToInput() with { Name = master.Name + " neu", Street = "Neuer Weg 2" }, master.Revision);
    });
}
