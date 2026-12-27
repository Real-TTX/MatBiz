using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Rights;

using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Archive;

/// <summary>Receipts that are marked for MatBiz in MatPaper (C-07, five of them after MatBill's <c>PaperSyncTests</c>): fetched once with their file, never deleted.</summary>
[Collection(PaperCollection.Name)]
public sealed class PaperReceiptTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task A_new_document_becomes_a_receipt_with_its_file_once()
    {
        await using var paper = await FakePaper.StartAsync();
        paper.PageSize = 2;
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put();
        paper.Put("Zweiter");
        paper.Put("Dritter");
        paper.Put("Ungepr\u00fcft", change: d => d.IsReviewed = false);
        paper.Put("Nicht f\u00fcr uns", change: d => d.Tags.Clear());

        var result = await app.PullAsync(admin);
        Assert.Equal((3, 3, 0, 0, true), (result.Found, result.Added, result.Changed, result.Gone, result.Complete));
        Assert.Empty(result.Problems);
        var receipt = (await app.PaperReceiptsAsync(admin)).Single(r => r.RemoteId == document.Id);
        Assert.Equal((PaperReceiptStatus.New, "HiFi-Versand 4711", "HiFi-Versand", new DateOnly(2026, 6, 10)), (receipt.Status, receipt.Title, receipt.Correspondent, receipt.DocumentDate));
        Assert.Equal(
            ("RE-4711", 100m, 19m, 119m, "EUR", new DateOnly(2026, 6, 29), "DE814584193", "DE89370400440532013000"),
            (receipt.Facts.Number, receipt.Facts.Net, receipt.Facts.Tax, receipt.Facts.Gross, receipt.Facts.Currency, receipt.Facts.DueDate, receipt.Facts.SellerVatId, receipt.Facts.SellerIban));
        Assert.Equal(document.Content, await FileAsync(admin, receipt.Id));

        // once more: nothing is asked for a second time, nothing is there twice
        var asked = paper.Asked.Count(a => a.Request.EndsWith("/file", StringComparison.Ordinal));
        result = await app.PullAsync(admin);
        Assert.Equal((3, 0, 0, 0), (result.Found, result.Added, result.Changed, result.Gone));
        Assert.Equal(asked, paper.Asked.Count(a => a.Request.EndsWith("/file", StringComparison.Ordinal)));
        Assert.Equal(3, (await app.PaperReceiptsAsync(admin)).Count);
        Assert.Equal(3, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().OutboxMessage.CountAsync(m => m.CompanyId == company && m.Type == ArchiveEvents.ReceiptReceived)));

        // the file is a download that runs nothing; nobody of another company gets it
        using var client = app.ClientAs(admin);
        using var download = await client.GetAsync(new Uri($"{PaperKit.Page}/Receipts?handler=File&id={receipt.Id}", UriKind.Relative));
        Assert.Equal("nosniff", string.Join(',', download.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition!.DispositionType);
        var (_, stranger) = await app.PaperCompanyAsync();
        Assert.Equal("not_found", await InvoicingFactory.CodeAsync(() => FileAsync(stranger, receipt.Id)));
    }

    [DatabaseFact]
    public async Task A_change_marks_the_receipt_again()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put();
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Done);

        // only the title: it is taken over, the decision stays
        (document.Title, document.Modified) = ("HiFi-Versand Juni", document.Modified.AddMinutes(1));
        Assert.Equal(0, (await app.PullAsync(admin)).Changed);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Done, "HiFi-Versand Juni"), (receipt.Status, receipt.Title));

        // another amount: a person looks again; the file is the same and is not asked for
        (document.Invoice, document.Modified) = (FakePaper.Facts(gross: 238m), document.Modified.AddMinutes(1));
        Assert.Equal(1, (await app.PullAsync(admin)).Changed);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Changed, 238m), (receipt.Status, receipt.Facts.Gross));
        Assert.Single(paper.Asked, a => a.Request.EndsWith("/file", StringComparison.Ordinal));

        // another file: it is fetched, the old one stays where it is
        var before = receipt.FileId;
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Postponed);
        (document.Content, document.Modified) = (Encoding.ASCII.GetBytes("%PDF-1.4\n% other\n%%EOF\n"), document.Modified.AddMinutes(1));
        Assert.Equal(1, (await app.PullAsync(admin)).Changed);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal(PaperReceiptStatus.Changed, receipt.Status);
        Assert.NotEqual(before, receipt.FileId);
        Assert.Equal(document.Content, await FileAsync(admin, receipt.Id));
        Assert.True(await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<StoredFile>().AnyAsync(f => f.AppId == before)));
    }

    [DatabaseFact]
    public async Task A_document_that_loses_its_tag_is_marked_gone_and_nothing_is_deleted()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put();
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Done);

        document.Tags.Clear();
        Assert.Equal(1, (await app.PullAsync(admin)).Gone);
        Assert.Equal(0, (await app.PullAsync(admin)).Gone);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal(PaperReceiptStatus.Gone, receipt.Status);
        Assert.Equal(document.Content, await FileAsync(admin, receipt.Id));

        // marked again it is what it was
        document.Tags.Add("MatBiz");
        await app.PullAsync(admin);
        Assert.Equal(PaperReceiptStatus.Done, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task A_run_that_cannot_read_the_list_changes_nothing()
    {
        await using var paper = await FakePaper.StartAsync();
        paper.PageSize = 1;
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put();
        paper.Put("Zweiter");
        await app.PullAsync(admin);
        paper.Documents[0].Tags.Clear();
        paper.Put("Dritter");
        paper.Put("Vierter");

        // the second page fails; the list changes under the reader; it is something else altogether
        foreach (var (answer, words) in new (Func<HttpContext, IResult?>, string)[]
        {
            (http => http.Request.Query["page"] == "2" ? Results.StatusCode(503) : null, "MatPaper hat gerade ein Problem."),
            (http => http.Request.Query["page"] == "2" ? Results.Text("""{"items":[],"total":3,"page":2,"pageSize":1}""", "application/json") : null, "Die Liste in MatPaper hat sich gerade ge\u00e4ndert."),
            (http => http.Request.Query.ContainsKey("page") ? Results.Text("<html>hello</html>", "text/html") : null, "Unter der Adresse antwortet kein MatPaper."),
            (http => http.Request.Query.ContainsKey("page") ? FakePaper.Error(400, "tag", "There is no tag \"MatBiz\".") : null, "Das Schlagwort \u201eMatBiz\u201c gibt es in MatPaper noch nicht."),
        })
        {
            paper.Answer = answer;
            var result = await app.PullAsync(admin);
            Assert.Equal((false, 0, 0, 0), (result.Complete, result.Added, result.Changed, result.Gone));
            Assert.StartsWith(words, Assert.Single(result.Problems), StringComparison.Ordinal);
            Assert.All(await app.PaperReceiptsAsync(admin), r => Assert.Equal(PaperReceiptStatus.New, r.Status));
            Assert.Equal(2, (await app.PaperReceiptsAsync(admin)).Count);
        }

        paper.Answer = null;
        var whole = await app.PullAsync(admin);
        Assert.Equal((2, 1), (whole.Added, whole.Gone));
    }

    [DatabaseFact]
    public async Task What_MatBiz_filed_itself_never_comes_back_as_a_receipt()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);
        await app.WorkAsync(company);

        // both sides use the tag "MatBiz", and the person confirmed the copy over there
        paper.Documents.Single().IsReviewed = true;
        Assert.Equal((0, 0), (await app.PullAsync(admin)) is var r ? (r.Found, r.Added) : default);

        // also when the number was lost with the answer
        await app.InvoiceAsAsync(admin, EInvoiceFormat.XRechnung);
        paper.AfterUpload = _ => Results.StatusCode(502);
        await app.WorkAsync(company);
        paper.AfterUpload = null;
        paper.Documents.ForEach(d => d.IsReviewed = true);
        Assert.Equal(3, paper.Documents.Count);
        Assert.Equal(0, (await app.PullAsync(admin)).Added);
        Assert.Empty(await app.PaperReceiptsAsync(admin));
    }

    [DatabaseFact]
    public async Task A_file_MatBiz_does_not_take_stops_nobody_else()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put("Programm", Encoding.ASCII.GetBytes("MZ this is no paper"), d => d.FileName = "rechnung.exe");
        var broken = paper.Put("Kaputt");
        paper.Put("In Ordnung");
        paper.Answer = http => http.Request.Path == $"/api/v1/documents/{broken.Id}/file" ? FakePaper.Error(502, string.Empty, "The storage does not answer.") : null;
        var result = await app.PullAsync(admin);
        Assert.Equal((3, 1, true), (result.Found, result.Added, result.Complete));
        Assert.Equal(["Programm", "Kaputt"], result.Problems.Select(p => p.Split(':')[0]));
        Assert.EndsWith("MatPaper sagt: \u201eThe storage does not answer.\u201c", result.Problems[1], StringComparison.Ordinal);
        Assert.Equal("In Ordnung", Assert.Single(await app.PaperReceiptsAsync(admin)).Title);

        // the page says it, and the next run fetches what came right
        using var client = app.ClientAs(admin);
        Assert.Contains("The storage does not answer.", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        paper.Answer = null;
        Assert.Equal(1, (await app.PullAsync(admin)).Added);
    }

    [DatabaseFact]
    public async Task A_receipt_becomes_an_incoming_invoice_once()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var bill = new SupplierPaper();
        paper.Put(change: d => d.Xml = bill.Xml());
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.EndsWith(".xml", receipt.FileName, StringComparison.Ordinal);
        using var client = app.ClientAs(admin);
        Assert.Contains("Als Eingangsrechnung erfassen", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);

        var taken = await TakeAsync(admin, receipt.Id);
        Assert.Equal((PaperReceiptStatus.Taken, PurchasingDocuments.Invoice), (taken.Status, taken.TakenRecord!.Type));
        Assert.Contains(taken.TakenRecord.Id.ToString(), taken.TakenHref, StringComparison.Ordinal);
        var draft = await app.GetAsync(admin, taken.TakenRecord.Id);
        Assert.Equal(PurchasingDocuments.Invoice, draft.TypeId);
        Assert.NotEmpty(draft.Lines);

        // once more, and the same file under another number: the draft that is there
        Assert.Equal(taken.TakenRecord, (await TakeAsync(admin, receipt.Id)).TakenRecord);
        paper.Put("Dieselbe Rechnung", change: d => d.Xml = bill.Xml());
        await app.PullAsync(admin);
        var twin = (await app.PaperReceiptsAsync(admin)).Single(r => r.Id != receipt.Id);
        Assert.Equal(taken.TakenRecord, (await TakeAsync(admin, twin.Id)).TakenRecord);
        Assert.Equal(1, await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<Kernel.Documents.Document>().CountAsync(d => d.TypeId == PurchasingDocuments.Invoice)));

        // without the right to capture, and with the module off, nobody is offered it
        var reader = TestActors.Person(company, KernelRights.ArchiveRead, KernelRights.ArchiveManage);
        Assert.Equal(ArchiveErrors.NoTaker, await InvoicingFactory.CodeAsync(() => TakeAsync(reader, receipt.Id)));
        await app.WhileOffAsync(company, ModuleIds.Purchasing, async () =>
        {
            Assert.Equal(ArchiveErrors.NoTaker, await InvoicingFactory.CodeAsync(() => TakeAsync(admin, receipt.Id)));
            Assert.DoesNotContain("Als Eingangsrechnung erfassen", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        });
    }

    [DatabaseFact]
    public async Task Only_a_person_with_the_right_decides_and_only_what_a_person_can()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put();
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        var reader = TestActors.Person(company, KernelRights.ArchiveRead);
        Assert.Single(await app.PaperReceiptsAsync(reader));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => StatusAsync(reader, receipt.Id, PaperReceiptStatus.Done)));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => app.PullAsync(reader)));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => TakeAsync(reader, receipt.Id)));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => app.PaperReceiptsAsync(TestActors.Person(company))));
        foreach (var status in new[] { PaperReceiptStatus.Taken, PaperReceiptStatus.Changed, PaperReceiptStatus.Gone, (PaperReceiptStatus)99 })
        {
            Assert.Equal("invalid", await InvoicingFactory.CodeAsync(() => StatusAsync(admin, receipt.Id, status)));
        }

        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Postponed);
        await Assert.ThrowsAsync<BizConflictException>(() => StatusAsync(admin, receipt.Id, PaperReceiptStatus.Done, receipt.Revision));
        Assert.Equal(PaperReceiptStatus.Postponed, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task Another_address_of_the_same_MatPaper_keeps_the_receipts_and_another_MatPaper_touches_none()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put();
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Done);

        await app.ConnectPaperAsync(admin, paper.Address.Replace("127.0.0.1", "localhost", StringComparison.Ordinal), FakePaper.Key);
        Assert.Equal((1, 0, 0), (await app.PullAsync(admin)) is var r ? (r.Found, r.Added, r.Gone) : default);
        Assert.Equal((receipt.Id, PaperReceiptStatus.Done), Assert.Single(await app.PaperReceiptsAsync(admin)) is var same ? (same.Id, same.Status) : default);

        // another MatPaper counts from the start: the same number is another document, and the receipts of the first are not gone
        await using var other = await FakePaper.StartAsync();
        Assert.Equal(document.Id, other.Put("Ganz anderer").Id);
        await app.ConnectPaperAsync(admin, other);
        Assert.Equal((1, 1, 0), (await app.PullAsync(admin)) is var next ? (next.Found, next.Added, next.Gone) : default);
        Assert.Equal([PaperReceiptStatus.Done, PaperReceiptStatus.New], (await app.PaperReceiptsAsync(admin)).Select(x => x.Status).Order().Reverse());
    }

    [DatabaseFact]
    public async Task A_connection_that_ends_in_the_middle_stops_the_run()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var old = paper.Put("Alt");
        await app.PullAsync(admin);
        old.Tags.Clear();
        paper.Put("Eins");
        paper.Put("Zwei");
        var ended = false;
        paper.Answer = http =>
        {
            if (!ended && http.Request.Path.Value!.EndsWith("/file", StringComparison.Ordinal))
            {
                ended = true;
                app.AsAsync(admin, sp => sp.GetRequiredService<PaperConnectionService>().DisconnectAsync()).GetAwaiter().GetResult();
            }

            return null;
        };
        var result = await app.PullAsync(admin);
        Assert.False(result.Complete);
        Assert.Single(paper.Asked, a => a.Request.EndsWith("/file", StringComparison.Ordinal) && !a.Request.Contains($"/{old.Id}/", StringComparison.Ordinal));
        Assert.DoesNotContain(await app.PaperReceiptsAsync(admin), r => r.Status == PaperReceiptStatus.Gone);
    }

    private Task<PaperReceiptDto> StatusAsync(BizActor actor, Guid id, PaperReceiptStatus status, long? revision = null) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<PaperReceiptService>().SetStatusAsync(id, status, revision));

    private Task<PaperReceiptDto> TakeAsync(BizActor actor, Guid id) => app.AsAsync(actor, sp => sp.GetRequiredService<PaperReceiptService>().TakeAsync(id));

    private Task<byte[]> FileAsync(BizActor actor, Guid id) => app.AsAsync(actor, async sp =>
    {
        var file = await sp.GetRequiredService<PaperReceiptService>().OpenFileAsync(id);
        await using var content = file!.Content;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        return buffer.ToArray();
    });
}
