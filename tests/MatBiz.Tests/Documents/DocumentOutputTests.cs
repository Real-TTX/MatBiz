using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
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
        Assert.Equal("page", (await Assert.ThrowsAsync<Contracts.BizException>(() => OutputAsync(company, o => o.PreviewAsync(issued.Id, 2)))).Field);
    }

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
