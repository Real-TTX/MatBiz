using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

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

        // another file: MatPaper never replaces the file of a document, so this is another document under the same number (a MatPaper that was restored gives its numbers out
        // again). It takes the place of the receipt, for a number is there once per MatPaper: always marked as changed, and the old file stays where it is
        var before = receipt.FileId;
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.Postponed);
        (document.Content, document.Modified) = (Encoding.ASCII.GetBytes("%PDF-1.4\n% other\n%%EOF\n"), document.Modified.AddMinutes(1));
        Assert.Equal(1, (await app.PullAsync(admin)).Changed);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal(PaperReceiptStatus.Changed, receipt.Status);
        Assert.NotEqual(before, receipt.FileId);
        Assert.Equal(document.Content, await FileAsync(admin, receipt.Id));
        Assert.True(await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<StoredFile>().AnyAsync(f => f.AppId == before)));

        // also when nobody had decided about the first one: else it would be gone without a word
        await StatusAsync(admin, receipt.Id, PaperReceiptStatus.New);
        document.Content = Encoding.ASCII.GetBytes("%PDF-1.4\n% third\n%%EOF\n");
        Assert.Equal(1, (await app.PullAsync(admin)).Changed);
        Assert.Equal(PaperReceiptStatus.Changed, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task Another_document_under_the_number_of_a_captured_receipt_has_nothing_to_do_with_its_invoice()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var bill = new SupplierPaper();

        // "deferred": MatPaper found the file itself and nobody knows whether it ever reads it, so it is fetched without a hash
        var document = paper.Put(change: d => (d.Content, d.IsUnread, d.Processing, d.FileName) = (bill.Xml(), true, "deferred", "rechnung.xml"));
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        var first = await TakeAsync(admin, receipt.Id);

        // read at last: the hash comes, the document is the same, and so is its invoice
        (document.IsUnread, document.Processing, document.Modified) = (false, "done", document.Modified.AddMinutes(1));
        await app.PullAsync(admin);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Changed, first.TakenRecord), (receipt.Status, receipt.TakenRecord));
        await TakeAsync(admin, receipt.Id);

        // the MatPaper is restored, and another document gets the number
        document.Content = (bill with { Number = "RE-4712" }).Xml();
        document.Modified = document.Modified.AddMinutes(1);
        await app.PullAsync(admin);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Changed, null, null), (receipt.Status, receipt.TakenRecord, receipt.TakenHref));
        Assert.NotEqual(first.TakenRecord, (await TakeAsync(admin, receipt.Id)).TakenRecord);
    }

    [DatabaseFact]
    public async Task A_number_that_MatPaper_gave_out_again_is_not_ours()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var receipt = paper.Put("Von einem Lieferanten");
        await app.PullAsync(admin);
        await app.InvoiceAsync(admin);
        await app.WorkAsync(company);
        var filed = paper.Documents.Single(d => d.Id != receipt.Id);
        filed.IsReviewed = true;

        // restored from the backup of the night before: the two numbers go to other documents
        var copy = filed.Content;
        paper.Documents.Clear();
        paper.Put("Neuer Beleg", id: filed.Id);
        paper.Put("Unsere Kopie", copy, id: receipt.Id);
        var result = await app.PullAsync(admin);
        Assert.Equal((1, 1, 1), (result.Found, result.Added, result.Gone));
        Assert.Equal(
            [("Neuer Beleg", PaperReceiptStatus.New), ("Von einem Lieferanten", PaperReceiptStatus.Gone)],
            (await app.PaperReceiptsAsync(admin)).Select(r => (r.Title, r.Status)).Order());

        // one that has no hash (yet) is ours by its number
        paper.Documents.Clear();
        paper.Put("Unsere", id: filed.Id, change: d => (d.IsUnread, d.Processing) = (true, "deferred"));
        var (_, other) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(other, paper);
        Assert.Equal(0, (await app.PullAsync(other)).Found);
    }

    [DatabaseFact]
    public async Task Companies_that_share_a_MatPaper_never_fetch_the_invoices_of_each_other()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var (_, otherAdmin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.ConnectPaperAsync(otherAdmin, paper);
        await app.InvoiceAsync(admin);
        await app.WorkAsync(company);

        // the second one's answer is lost with its number
        await app.InvoiceAsync(admin);
        paper.AfterUpload = _ => Results.StatusCode(502);
        await app.WorkAsync(company);
        paper.AfterUpload = null;
        paper.Documents.ForEach(d => d.IsReviewed = true);
        Assert.Equal(2, paper.Documents.Count);
        var real = paper.Put("Von einem Lieferanten");
        var result = await app.PullAsync(otherAdmin);
        Assert.Equal((1, 1), (result.Found, result.Added));
        Assert.Equal(real.Id, Assert.Single(await app.PaperReceiptsAsync(otherAdmin)).RemoteId);

        // in a MatPaper of its own the same file is what one company got from the other: a receipt
        await using var own = await FakePaper.StartAsync();
        await app.ConnectPaperAsync(otherAdmin, own);
        own.Put("Rechnung der Schwesterfirma", paper.Documents[0].Content);
        Assert.Equal(1, (await app.PullAsync(otherAdmin)).Added);
    }

    [DatabaseFact]
    public async Task A_shared_MatPaper_with_a_new_address_brings_no_invoice_of_the_other_company()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var (_, otherAdmin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.ConnectPaperAsync(otherAdmin, paper);
        await app.InvoiceAsync(admin);
        await app.InvoiceAsync(admin);
        await app.WorkAsync(company);
        paper.Documents.ForEach(d => d.IsReviewed = true);
        Assert.Equal(2, paper.Documents.Count);

        // both enter the new one; what was filed says the old one
        var moved = paper.Address.Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        await app.ConnectPaperAsync(admin, moved, FakePaper.Key);
        await app.ConnectPaperAsync(otherAdmin, moved, FakePaper.Key);
        Assert.Equal((0, 0), (await app.PullAsync(otherAdmin)) is var r ? (r.Found, r.Added) : default);

        // only number and hash together say so: a number of one with the file of the other is another document
        var (first, second) = (paper.Documents[0], paper.Documents[1]);
        paper.Documents.Clear();
        paper.Put("Unter der Nummer der zweiten", first.Content, id: second.Id);
        Assert.Equal((1, 1), (await app.PullAsync(otherAdmin)) is var swapped ? (swapped.Found, swapped.Added) : default);
    }

    [DatabaseFact]
    public async Task A_document_MatPaper_is_about_to_read_waits_for_the_next_run_and_is_not_gone()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var bill = new SupplierPaper();
        var document = paper.Put(change: d => (d.Xml, d.IsUnread, d.Processing) = (bill.Xml(), true, "queued"));
        foreach (var state in new[] { "queued", "running" })
        {
            document.Processing = state;
            var early = await app.PullAsync(admin);
            Assert.Equal((1, 0, true, 0), (early.Found, early.Added, early.Complete, early.Problems.Count));
        }

        (document.IsUnread, document.Processing) = (false, "done");
        Assert.Equal(1, (await app.PullAsync(admin)).Added);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal("RE-4711", receipt.Facts.Number);
        Assert.Equal(bill.Xml(), await FileAsync(admin, receipt.Id));

        // read once more it keeps its hash and is as good as before; without one it is still marked
        (document.Processing, document.Title, document.Modified) = ("queued", "Neuer Titel", document.Modified.AddMinutes(1));
        await app.PullAsync(admin);
        Assert.Equal("Neuer Titel", Assert.Single(await app.PaperReceiptsAsync(admin)).Title);
        document.IsUnread = true;
        Assert.Equal(0, (await app.PullAsync(admin)).Gone);
        Assert.Equal(PaperReceiptStatus.New, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task An_XRechnung_whose_xml_is_missing_says_so_and_comes_when_it_is_back()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var bill = new SupplierPaper();
        var document = paper.Put(change: d => (d.Xml, d.XmlLost) = (bill.Xml(), true));
        for (var run = 0; run < 2; run++)
        {
            var result = await app.PullAsync(admin);
            Assert.Equal((0, "HiFi-Versand 4711: Das XML dieser E-Rechnung fehlt in MatPaper."), (result.Added, Assert.Single(result.Problems)));
        }

        // the picture of it is never taken instead
        Assert.DoesNotContain(paper.Asked, a => a.Request.EndsWith("/file", StringComparison.Ordinal));
        document.XmlLost = false;
        Assert.Equal(1, (await app.PullAsync(admin)).Added);
        Assert.Equal(bill.Xml(), await FileAsync(admin, Assert.Single(await app.PaperReceiptsAsync(admin)).Id));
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
        paper.Answer = http => http.Request.Path == $"/api/v1/documents/{broken.Id}/file" ? FakePaper.Error(502, "file", "The storage location is not reachable.") : null;
        var result = await app.PullAsync(admin);
        Assert.Equal((3, 1, true), (result.Found, result.Added, result.Complete));
        Assert.Equal(["Programm", "Kaputt"], result.Problems.Select(p => p.Split(':')[0]));
        Assert.EndsWith("MatPaper sagt: \u201eThe storage location is not reachable.\u201c", result.Problems[1], StringComparison.Ordinal);
        Assert.Equal("In Ordnung", Assert.Single(await app.PaperReceiptsAsync(admin)).Title);

        // the page says it and nothing else, and the next run fetches what came right
        using var client = app.ClientAs(admin);
        using (await client.PostFormAsync(PaperKit.Page + "/Receipts", new Dictionary<string, string>(), PaperKit.Page + "/Receipts?handler=Pull"))
        {
            Assert.DoesNotContain("Es gibt keine neuen Belege.", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        }

        Assert.Contains("The storage location is not reachable.", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        paper.Answer = null;
        Assert.Equal(1, (await app.PullAsync(admin)).Added);
        paper.Documents.RemoveAll(d => d.Title == "Programm");
        using (await client.PostFormAsync(PaperKit.Page + "/Receipts", new Dictionary<string, string>(), PaperKit.Page + "/Receipts?handler=Pull"))
        {
            Assert.Contains("Es gibt keine neuen Belege.", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task A_captured_receipt_can_be_opened_and_captured_again()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put(change: d => d.Xml = new SupplierPaper().Xml());
        await app.PullAsync(admin);
        var id = Assert.Single(await app.PaperReceiptsAsync(admin)).Id;
        using var client = app.ClientAs(admin);
        Task<string> PageAsync() => client.AssertPageAsync(PaperKit.Page + "/Receipts");
        var first = await TakeAsync(admin, id);
        var html = await PageAsync();
        Assert.Contains("Eingangsrechnung \u00f6ffnen", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Als Eingangsrechnung erfassen", html, StringComparison.Ordinal);
        Assert.Contains("Wieder \u00f6ffnen", html, StringComparison.Ordinal);

        // opened again the draft that is there is offered, and capturing leads to it once more
        await StatusAsync(admin, id, PaperReceiptStatus.New);
        html = await PageAsync();
        Assert.Contains("Eingangsrechnung \u00f6ffnen", html, StringComparison.Ordinal);
        Assert.Contains("Als Eingangsrechnung erfassen", html, StringComparison.Ordinal);
        Assert.Equal(first.TakenRecord, (await TakeAsync(admin, id)).TakenRecord);

        // refused it is an invoice that stays; captured again there is a new one
        await app.AsAsync(admin, sp => sp.GetRequiredService<IncomingInvoiceService>().RejectAsync(first.TakenRecord!.Id, "Nicht bestellt"));
        await StatusAsync(admin, id, PaperReceiptStatus.New);
        var second = await TakeAsync(admin, id);
        Assert.NotEqual(first.TakenRecord, second.TakenRecord);

        // deleted there is nothing to open: the link is gone and the receipt waits again, also one that is not marked any more
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(second.TakenRecord!.Id, null);
            return true;
        });
        await app.DispatchAsync();
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.New, null, null), (receipt.Status, receipt.TakenRecord, receipt.TakenHref));
        html = await PageAsync();
        Assert.DoesNotContain("Eingangsrechnung \u00f6ffnen", html, StringComparison.Ordinal);
        Assert.Contains("Als Eingangsrechnung erfassen", html, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_receipt_that_is_not_marked_any_more_can_still_be_captured_once()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put(change: d => d.Xml = new SupplierPaper().Xml());
        await app.PullAsync(admin);
        document.Tags.Clear();
        await app.PullAsync(admin);
        var id = Assert.Single(await app.PaperReceiptsAsync(admin)).Id;
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync(PaperKit.Page + "/Receipts");
        Assert.Contains("In MatPaper nicht mehr da", html, StringComparison.Ordinal);
        Assert.Contains("Als Eingangsrechnung erfassen", html, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=Status", html, StringComparison.Ordinal);
        using (var answer = await client.PostFormAsync(PaperKit.Page + "/Receipts", new Dictionary<string, string> { ["receipt"] = id.ToString() }, PaperKit.Page + "/Receipts?handler=Take"))
        {
            Assert.StartsWith("/purchasing/", answer.Headers.Location!.ToString(), StringComparison.Ordinal);
        }

        html = await client.AssertPageAsync(PaperKit.Page + "/Receipts");
        Assert.Contains("Eingangsrechnung \u00f6ffnen", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Als Eingangsrechnung erfassen", html, StringComparison.Ordinal);

        // its draft deleted, it can be captured again
        await app.DocsAsync(admin, async d =>
        {
            await d.DeleteDraftAsync(Assert.Single(await app.PaperReceiptsAsync(admin)).TakenRecord!.Id, null);
            return true;
        });
        await app.DispatchAsync();
        Assert.Contains("Als Eingangsrechnung erfassen", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        document.Tags.Add("MatBiz");
        await app.PullAsync(admin);
        Assert.Equal(PaperReceiptStatus.New, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task What_was_captured_is_stored_also_when_the_module_had_to_start_over()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var document = paper.Put();
        await app.PullAsync(admin);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        var record = new RecordRef(PurchasingDocuments.Invoice, Guid.NewGuid());

        // the same file came in at the same moment: the save of the draft is refused and the context they share is cleared
        await CaptureAsync(admin, receipt.Id, sp =>
        {
            sp.GetRequiredService<KernelDbContext>().ChangeTracker.Clear();
            return Task.CompletedTask;
        }, record);
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Taken, record), (receipt.Status, receipt.TakenRecord));

        // a run that takes over a new title meanwhile is in nobody's way; another file under the receipt is
        await CaptureAsync(admin, receipt.Id, async _ =>
        {
            (document.Title, document.Modified) = ("Neuer Titel", document.Modified.AddMinutes(1));
            await app.PullAsync(admin);
        }, record);
        await Assert.ThrowsAsync<BizConflictException>(() => CaptureAsync(admin, receipt.Id, async _ =>
        {
            (document.Content, document.Modified) = (Encoding.ASCII.GetBytes("%PDF-1.4\n% other\n%%EOF\n"), document.Modified.AddMinutes(1));
            await app.PullAsync(admin);
        }, record));
        receipt = Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Equal((PaperReceiptStatus.Changed, null), (receipt.Status, receipt.TakenRecord));
    }

    [DatabaseFact]
    public async Task Whoever_may_not_open_the_invoice_gets_no_link_and_is_not_asked_to_capture()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        paper.Put(change: d => d.Xml = new SupplierPaper().Xml());
        await app.PullAsync(admin);
        var id = Assert.Single(await app.PaperReceiptsAsync(admin)).Id;
        var writer = TestActors.Person(company, KernelRights.ArchiveRead, KernelRights.ArchiveManage, PurchasingRights.InvoicesWrite);
        using var client = app.ClientAs(writer);

        // a draft needs the right to read as well: without it there is no button that ends in a refusal
        Assert.DoesNotContain("Als Eingangsrechnung erfassen", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        Assert.Equal(ArchiveErrors.NoTaker, await InvoicingFactory.CodeAsync(() => TakeAsync(writer, id)));

        Assert.NotNull((await TakeAsync(admin, id)).TakenHref);
        Assert.DoesNotContain("Eingangsrechnung \u00f6ffnen", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);
        var receipt = Assert.Single(await app.PaperReceiptsAsync(writer));
        Assert.NotNull(receipt.TakenRecord);
        Assert.Null(receipt.TakenHref);
        Assert.NotNull(Assert.Single(await app.PaperReceiptsAsync(admin)).TakenHref);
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

    /// <summary>Captures a receipt with a module that does <paramref name="meanwhile"/> before it answers with <paramref name="record"/>.</summary>
    private Task CaptureAsync(BizActor actor, Guid id, Func<IServiceProvider, Task> meanwhile, RecordRef record) => app.AsAsync(actor, sp => new PaperReceiptService(
        sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PaperConnectionService>(), sp.GetRequiredService<IPaperArchive>(),
        sp.GetRequiredService<FileService>(), sp.GetRequiredService<Kernel.Files.FileOptions>(), new Taker(() => meanwhile(sp), record), sp.GetRequiredService<IRecordLinks>(),
        sp.GetRequiredService<IDocumentTypes>(), new PaperPulls(), NullLogger<PaperReceiptService>.Instance).TakeAsync(id));

    private sealed class Taker(Func<Task> meanwhile, RecordRef record) : IReceiptTaker
    {
        public bool CanTake => true;

        public async Task<TakenReceipt> TakeAsync(Guid fileId, ReceiptFactsDto facts, CancellationToken ct = default)
        {
            await meanwhile();
            return new TakenReceipt(record, true);
        }
    }

    private Task<byte[]> FileAsync(BizActor actor, Guid id) => app.AsAsync(actor, async sp =>
    {
        var file = await sp.GetRequiredService<PaperReceiptService>().OpenFileAsync(id);
        await using var content = file!.Content;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        return buffer.ToArray();
    });
}
