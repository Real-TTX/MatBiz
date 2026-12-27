using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Archive;

/// <summary>Filing issued invoices and credit notes in MatPaper (C-07): once each, the stored bytes, and never in the way of an issue.</summary>
[Collection(PaperCollection.Name)]
public sealed class ArchiveTests(InvoicingFactory app)
{
    [DatabaseFact]
    public async Task An_issued_invoice_is_filed_once_with_title_correspondent_type_and_tag()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { StorageLocation = null, Common = true });
        await app.ConnectPaperAsync(admin, paper, i => i with { StorageLocation = 3 });
        var invoice = await app.InvoiceAsync(admin);
        Assert.Empty(paper.Uploads);

        Assert.Equal(1, await app.WorkAsync(company));
        var upload = Assert.Single(paper.Uploads);
        Assert.Equal($"Rechnung {invoice.Number} \u00b7 Caf\u00e9 Elbblick", upload.Fields["title"]);
        Assert.Equal(("Caf\u00e9 Elbblick", "Rechnung", "MatBiz", "3", "true", "true"), (
            upload.Fields["correspondent"], upload.Fields["type"], upload.Fields["tag"], upload.Fields["storageLocation"], upload.Fields["isCommon"], upload.Fields["createNames"]));
        Assert.EndsWith(".pdf", upload.FileName, StringComparison.Ordinal);
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Done, paper.Documents.Single().Id, "created", 1, invoice.Number), (job.Status, job.RemoteId!.Value, job.RemoteStatus!, job.Attempts, job.Number));
        Assert.Contains(invoice.Id.ToString(), job.Href, StringComparison.Ordinal);

        // the same event once more, and a worker that comes back later
        await app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<ArchiveService>().OnIssuedAsync(invoice.Id, CancellationToken.None));
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(0, await app.WorkAsync(company));
        Assert.Single(paper.Uploads);

        // the history of the invoice says it, and whoever listens hears it
        var history = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, invoice.Id)));
        var entry = Assert.Single(history.Items, e => e.Action == ArchiveService.FiledAction);
        Assert.Equal($"PDF \u00b7 Nummer {job.RemoteId}", entry.Summary);
        Assert.Equal("In MatPaper abgelegt", Kernel.Texts.Text.In("de", "audit.Action." + ArchiveService.FiledAction));
        Assert.Equal(1, await EventsAsync(admin, ArchiveEvents.Filed));

        // MatPaper has the file already: the job is done with the number it has
        var second = await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        var bytes = await app.AsAsync(admin, sp => sp.GetRequiredService<IDocumentOutput>().PdfAsync(second.Id));
        var there = paper.Put("Schon da", bytes.Content);
        await app.SendAsync(company);
        job = (await app.JobsAsync(admin)).Single(j => j.DocumentId == second.Id);
        Assert.Equal((ArchiveJobStatus.Done, there.Id, "duplicate"), (job.Status, job.RemoteId!.Value, job.RemoteStatus!));

        // a credit note goes the same way
        var credit = await app.IssueAsync(admin, await app.CreditAsync(admin, invoice, 1m));
        await app.WorkAsync(company);
        Assert.Equal($"Gutschrift {credit.Number} \u00b7 Caf\u00e9 Elbblick", paper.Uploads.Last().Fields["title"]);
    }

    [DatabaseFact]
    public async Task A_zugferd_invoice_files_the_pdf_and_an_xrechnung_files_xml_and_pdf()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var zugferd = await app.InvoiceAsAsync(admin, EInvoiceFormat.Zugferd);
        await app.WorkAsync(company);
        var stored = await ArtifactsAsync(admin, zugferd.Id);
        Assert.Contains(stored, a => a.Kind == DocumentArtifactKind.Xml);
        Assert.Equal(stored.Single(a => a.Kind == DocumentArtifactKind.Pdf).Sha256, Assert.Single(paper.Uploads).Hash);

        var xrechnung = await app.InvoiceAsAsync(admin, EInvoiceFormat.XRechnung);
        Assert.Equal(2, await app.WorkAsync(company));
        stored = await ArtifactsAsync(admin, xrechnung.Id);
        var uploads = paper.Uploads.Skip(1).ToList();
        Assert.Equal(
            stored.Where(a => a.Kind != DocumentArtifactKind.PrintModel).Select(a => (Path.GetExtension(a.FileName), a.Sha256)).Order(),
            uploads.Select(u => (Path.GetExtension(u.FileName), u.Hash)).Order());
        Assert.All(await app.JobsAsync(admin), j => Assert.Equal(ArchiveJobStatus.Done, j.Status));
        Assert.Equal(3, paper.Documents.Count);
    }

    [DatabaseFact]
    public async Task MatPaper_down_keeps_the_job_and_tries_again_and_the_invoice_is_issued_anyway()
    {
        var paper = await FakePaper.StartAsync();
        var address = paper.Address;
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await paper.DisposeAsync();

        var invoice = await app.InvoiceAsync(admin);
        Assert.NotNull(invoice.Number);
        Assert.Equal(1, await app.WorkAsync(company));
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Pending, 1), (job.Status, job.Attempts));
        Assert.StartsWith("MatPaper ist nicht erreichbar.", job.Error, StringComparison.Ordinal);

        // not before its time, then with growing pauses, and at last it gives up and says so
        Assert.Equal(0, await app.SendAsync(company));
        for (var attempt = 2; attempt <= ArchiveService.MaxAttempts; attempt++)
        {
            app.Clock.Advance(ArchiveService.PauseAfter(attempt - 1) - TimeSpan.FromSeconds(1));
            Assert.Equal(0, await app.SendAsync(company));
            app.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(1, await app.SendAsync(company));
        }

        job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Failed, ArchiveService.MaxAttempts), (job.Status, job.Attempts));
        app.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(0, await app.SendAsync(company));

        // "Erneut versuchen" once it is back
        await using var back = await FakePaper.StartAsync(address);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ArchiveService>().RetryAsync(job.Id));
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Equal(ArchiveJobStatus.Done, Assert.Single(await app.JobsAsync(admin)).Status);
        Assert.Single(back.Uploads);

        // what is done stays done
        await app.AsAsync(admin, sp => sp.GetRequiredService<ArchiveService>().RetryAsync(job.Id));
        Assert.Equal(0, await app.SendAsync(company));
    }

    [DatabaseFact]
    public async Task A_lost_answer_and_a_dead_worker_file_nothing_twice()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);

        // MatPaper has it, the answer is lost: the next attempt finds the same bytes there
        paper.AfterUpload = _ => Results.StatusCode(502);
        await app.WorkAsync(company);
        Assert.Equal(ArchiveJobStatus.Pending, Assert.Single(await app.JobsAsync(admin)).Status);
        paper.AfterUpload = null;
        app.Clock.Advance(ArchiveService.PauseAfter(1));
        await app.SendAsync(company);
        Assert.Single(paper.Documents);
        Assert.Equal(["created", "duplicate"], paper.Uploads.Select(u => u.Status));
        Assert.Equal(paper.Documents.Single().Id, Assert.Single(await app.JobsAsync(admin)).RemoteId);

        // a worker dies with the file in its hands: nobody touches the job until its time is over, then it goes on
        var second = await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        var until = app.Clock.GetUtcNow().UtcDateTime + ArchiveService.Lease;
        await JobsDbAsync(admin, db => db.Set<ArchiveJob>().Where(j => j.DocumentId == second.Id).ExecuteUpdateAsync(s => s.SetProperty(j => j.LeaseUntil, until).SetProperty(j => j.Attempts, 1)));
        Assert.Equal(0, await app.SendAsync(company));
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<ArchiveService>().RetryAsync((await JobOfAsync(sp, second.Id)).AppId));
        Assert.Equal(0, await app.SendAsync(company));
        app.Clock.Advance(ArchiveService.Lease);
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Equal(2, paper.Documents.Count);
        Assert.True(PaperClient.FileTime < ArchiveService.Lease);
    }

    [DatabaseFact]
    public async Task Two_workers_send_a_file_once()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();

        // the second one comes while the first has the file on its way
        using var arrived = new SemaphoreSlim(0);
        using var goOn = new SemaphoreSlim(0);
        paper.Answer = http =>
        {
            if (http.Request.Method == "POST")
            {
                arrived.Release();
                goOn.Wait(TimeSpan.FromSeconds(30));
            }

            return null;
        };
        var first = app.SendAsync(company);
        Assert.True(await arrived.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, await app.SendAsync(company));

        // even "Erneut versuchen" and a new event do not start it again
        await app.AsAsync(admin, async sp => await sp.GetRequiredService<ArchiveService>().RetryAsync((await sp.GetRequiredService<KernelDbContext>().Set<ArchiveJob>().SingleAsync()).AppId));
        Assert.Equal(0, await app.SendAsync(company));
        goOn.Release();
        Assert.Equal(1, await first);
        Assert.Single(paper.Uploads);
        Assert.Equal(ArchiveJobStatus.Done, Assert.Single(await app.JobsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task What_MatPaper_refuses_ends_with_its_words()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { Type = "Ausgang" });
        Assert.True((await app.PaperStatusAsync(admin)).TypeMissing);
        await app.InvoiceAsync(admin);
        await app.WorkAsync(company);
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Failed, 1), (job.Status, job.Attempts));
        Assert.Equal("Der Schl\u00fcssel darf das in MatPaper nicht. MatPaper sagt: \u201eThere is no document type \"Ausgang\", and only an administrator may add one.\u201c", job.Error);

        // the two states of an upload that end it, and a file it could not take
        foreach (var (body, words) in new[]
        {
            ("""{"documents":[{"name":"x","status":"blocked","id":null}],"failed":[]}""", "MatPaper hat die Datei gesperrt."),
            ("""{"documents":[{"name":"x","status":"nostorage","id":null}],"failed":[]}""", "MatPaper hat keinen Speicherplatz"),
            ("""{"documents":[],"failed":["x.pdf: broken"]}""", "MatPaper konnte die Datei nicht aufnehmen. MatPaper sagt: \u201ex.pdf: broken\u201c"),
        })
        {
            paper.Answer = http => http.Request.Method == "POST" ? Results.Text(body, "application/json") : null;
            await app.AsAsync(admin, sp => sp.GetRequiredService<ArchiveService>().RetryAsync(job.Id));
            Assert.Equal(1, await app.SendAsync(company));
            job = Assert.Single(await app.JobsAsync(admin));
            Assert.Equal(ArchiveJobStatus.Failed, job.Status);
            Assert.StartsWith(words, job.Error, StringComparison.Ordinal);
        }

        // a refusal without words comes from something on the way and may pass
        paper.Answer = http => http.Request.Method == "POST" ? Results.Text("<html>proxy</html>", "text/html", statusCode: 403) : null;
        await app.AsAsync(admin, sp => sp.GetRequiredService<ArchiveService>().RetryAsync(job.Id));
        await app.SendAsync(company);
        Assert.Equal(ArchiveJobStatus.Pending, Assert.Single(await app.JobsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task A_read_only_key_connects_but_files_nothing_and_says_so()
    {
        await using var paper = await FakePaper.StartAsync();
        paper.CanWrite = false;
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var status = await app.PaperStatusAsync(admin);
        Assert.Equal((true, false, false, "MatBiz", "ERP"), (status.Connected, status.CanWrite, status.IsFiling, status.Person, status.KeyName));
        using var client = app.ClientAs(admin);
        Assert.Contains("Dieser Schl\u00fcssel darf in MatPaper nur lesen.", await client.AssertPageAsync(PaperKit.Page), StringComparison.Ordinal);

        var invoice = await app.InvoiceAsync(admin);
        Assert.Equal(0, await app.WorkAsync(company));
        Assert.Empty(await app.JobsAsync(admin));
        Assert.Empty(paper.Uploads);
        Assert.Equal("archive_off", await InvoicingFactory.CodeAsync(() => BackfillAsync(admin)));

        // with a key that writes the same connection files, and what was issued before comes afterwards
        paper.CanWrite = true;
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaperConnectionService>().CheckAsync());
        Assert.Equal(1, await BackfillAsync(admin));
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Equal(invoice.Id, Assert.Single(await app.JobsAsync(admin)).DocumentId);
    }

    [DatabaseFact]
    public async Task What_waits_stays_when_the_connection_or_the_module_goes_and_goes_on_when_it_is_back()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();

        // disconnected and filing off: nothing leaves, no attempt is counted
        await app.AsAsync(admin, sp => sp.GetRequiredService<PaperConnectionService>().DisconnectAsync());
        Assert.Equal(0, await app.SendAsync(company));
        await app.ConnectPaperAsync(admin, paper, i => i with { Files = false });
        Assert.Equal(0, await app.SendAsync(company));
        Assert.Empty(paper.Uploads);

        // the module off: its documents cannot be read; that is no attempt either
        await app.ConnectPaperAsync(admin, paper, i => i with { Files = true });
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () => await app.SendAsync(company));
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Pending, 0), (job.Status, job.Attempts));
        Assert.Empty(paper.Uploads);
        app.Clock.Advance(ArchiveService.Rest);
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Single(paper.Uploads);
        Assert.Equal(ArchiveJobStatus.Done, Assert.Single(await app.JobsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task Earlier_documents_are_filed_afterwards_and_only_the_missing_ones()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var first = await app.InvoiceAsync(admin);
        var second = await app.InvoiceAsync(admin);
        await app.DraftAsync(admin);
        await app.WorkAsync(company);
        await app.ConnectPaperAsync(admin, paper);
        Assert.Equal(0, await app.WorkAsync(company));

        // outside the period nothing, inside both; a second time nothing more
        Assert.Equal(0, await BackfillAsync(admin, InvoicingFactory.Today.AddDays(-9), InvoicingFactory.Today.AddDays(-1)));
        Assert.Equal(2, await BackfillAsync(admin));
        Assert.Equal(2, await app.SendAsync(company));
        Assert.Equal(new[] { first.Number, second.Number }.Order(), (await app.JobsAsync(admin)).Select(j => j.Number).Order());
        Assert.Equal(0, await BackfillAsync(admin));
        Assert.Equal(2, paper.Uploads.Count);

        // another MatPaper has none of them
        await using var other = await FakePaper.StartAsync();
        await app.ConnectPaperAsync(admin, other);
        Assert.Equal(0, await app.SendAsync(company));
        Assert.Equal(2, await BackfillAsync(admin));
        await app.SendAsync(company);
        Assert.Equal((2, 2), (paper.Uploads.Count, other.Uploads.Count));

        // the bounds
        Assert.Equal("invalid", await InvoicingFactory.CodeAsync(() => BackfillAsync(admin, InvoicingFactory.Today, InvoicingFactory.Today.AddDays(-1))));
        Assert.Equal("invalid", await InvoicingFactory.CodeAsync(() => BackfillAsync(admin, InvoicingFactory.Today.AddDays(-ArchiveService.MaxBackfillDays), InvoicingFactory.Today)));
        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () => Assert.Equal("module_off", await InvoicingFactory.CodeAsync(() => BackfillAsync(admin))));
        Assert.Equal("forbidden", await InvoicingFactory.CodeAsync(() => BackfillAsync(TestActors.Person(company, KernelRights.ArchiveRead))));

        // over the page
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync(PaperKit.Page);
        Assert.Contains("Bisherige Belege ablegen", html, StringComparison.Ordinal);
        using var answer = await client.PostFormAsync(PaperKit.Page + "/Backfill", new Dictionary<string, string> { ["From"] = "2026-01-01", ["To"] = "2026-06-30" });
        Assert.Contains("In diesem Zeitraum liegt schon alles in MatPaper.", await client.AssertPageAsync(PaperKit.Page + "/Jobs"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_stored_file_that_was_changed_is_never_sent()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var invoice = await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        await JobsDbAsync(admin, db => db.Set<DocumentArtifact>().Where(a => a.DocumentAppId == invoice.Id).ExecuteUpdateAsync(s => s.SetProperty(a => a.Sha256, new string('0', 64))));
        await app.SendAsync(company);
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Failed, "Die gespeicherte Datei ist besch\u00e4digt. Hol sie aus einer Sicherung zur\u00fcck."), (job.Status, job.Error));
        Assert.Empty(paper.Uploads);
    }

    [DatabaseFact]
    public async Task The_worker_files_and_fetches_company_by_company()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        var (other, otherAdmin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { PullHours = 4 });
        await app.InvoiceAsync(admin);
        await app.InvoiceAsync(otherAdmin);
        paper.Put();
        await app.DispatchAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var worker = scope.ServiceProvider.GetRequiredService<ArchiveWorker>();
        await worker.RunOnceAsync();
        Assert.Single(paper.Uploads);
        Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Empty(await app.JobsAsync(otherAdmin));
        Assert.Empty(await app.PaperReceiptsAsync(otherAdmin));
        Assert.NotEqual(company, other);

        // fetching again only when the hours are over
        paper.Put("Noch einer");
        app.Clock.Advance(TimeSpan.FromHours(4) - TimeSpan.FromSeconds(1));
        await worker.RunOnceAsync();
        Assert.Single(await app.PaperReceiptsAsync(admin));
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        await worker.RunOnceAsync();
        Assert.Equal(2, (await app.PaperReceiptsAsync(admin)).Count);
    }

    private Task<int> BackfillAsync(BizActor actor, DateOnly? from = null, DateOnly? to = null) =>
        app.AsAsync(actor, sp => sp.GetRequiredService<ArchiveService>().BackfillAsync(from ?? InvoicingFactory.Today.AddDays(-30), to ?? InvoicingFactory.Today.AddDays(30)));

    private Task<IReadOnlyList<DocumentArtifactDto>> ArtifactsAsync(BizActor actor, Guid id) => app.AsAsync(actor, sp => sp.GetRequiredService<IDocumentOutput>().ArtifactsAsync(id));

    private Task<int> EventsAsync(BizActor actor, string type) => JobsDbAsync(actor, db => db.OutboxMessage.CountAsync(m => m.CompanyId == actor.CompanyId && m.Type == type));

    private Task<T> JobsDbAsync<T>(BizActor actor, Func<KernelDbContext, Task<T>> read) => app.AsAsync(actor, sp => read(sp.GetRequiredService<KernelDbContext>()));

    private static Task<ArchiveJob> JobOfAsync(IServiceProvider services, Guid document) => services.GetRequiredService<KernelDbContext>().Set<ArchiveJob>().SingleAsync(j => j.DocumentId == document);
}
