using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MatBiz.Tests.Archive;

/// <summary>A MatPaper that hangs, refuses or sends nonsense (C-07): it holds up nobody else, and neither a person nor another connection loses what they asked for.</summary>
[Collection(PaperCollection.Name)]
public sealed class PaperTroubleTests(InvoicingFactory app)
{
    private const string Problem = "archive.Problem.";

    // ------------------------------------------------------------------------------------------------------------- filing

    [DatabaseFact]
    public async Task A_refused_key_ends_the_pass_at_the_first_file_and_the_others_lose_no_attempt()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await InvoicesAsync(admin, 3);
        foreach (var status in new[] { 401, 429 })
        {
            paper.Answer = http => http.Request.Method == "POST" ? Results.StatusCode(status) : null;
            Assert.Equal(1, await app.WorkAsync(company));
        }

        Assert.Equal([0, 1, 1], (await app.JobsAsync(admin)).Select(j => j.Attempts).Order());
    }

    [DatabaseFact]
    public async Task A_MatPaper_that_does_not_answer_is_left_after_three_files_in_a_row_and_single_bad_files_stop_nobody()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await InvoicesAsync(admin, 6);
        paper.Answer = http => http.Request.Method == "POST" ? Results.StatusCode(504) : null;
        Assert.Equal(PaperPatience.FailuresInARow, await app.WorkAsync(company));

        // what failed goes behind the others: nobody is kept out for ever
        Assert.Equal(PaperPatience.FailuresInARow, await app.SendAsync(company));
        Assert.All(await app.JobsAsync(admin), j => Assert.Equal((ArchiveJobStatus.Pending, 1), (j.Status, j.Attempts)));

        // every other one fails: that is not a MatPaper that is away
        var posts = 0;
        paper.Answer = http => http.Request.Method == "POST" && ++posts % 2 == 1 ? Results.StatusCode(500) : null;
        app.Clock.Advance(ArchiveService.PauseAfter(1));
        Assert.Equal(6, await app.SendAsync(company));
        Assert.Equal(3, paper.Uploads.Count);
    }

    [DatabaseFact]
    public async Task A_slow_MatPaper_gets_so_much_time_per_pass_and_the_next_pass_goes_on()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await InvoicesAsync(admin, 3);
        for (var i = 0; i < 4; i++)
        {
            paper.Put($"Beleg {i}");
        }

        await app.DispatchAsync();
        paper.Answer = http =>
        {
            if (http.Request.Method == "POST" || http.Request.Path.Value!.EndsWith("/file", StringComparison.Ordinal))
            {
                app.Clock.Advance(PaperPatience.Budget / 2);
            }

            return null;
        };
        Assert.Equal(2, await app.SendAsync(company));
        Assert.Equal([0, 1, 1], (await app.JobsAsync(admin)).Select(j => j.Attempts).Order());
        Assert.Equal(1, await app.SendAsync(company));

        // the receipts the same way: nothing is gone because a run did not come to its end
        var first = await app.PullAsync(admin);
        Assert.Equal((4, 2, 0, false), (first.Found, first.Added, first.Gone, first.Complete));
        Assert.Equal("Es sind noch nicht alle Belege da. Hole sie sp\u00e4ter noch einmal.", Assert.Single(first.Problems));
        paper.Documents.First(d => d.Tags.Count > 0 && d.IsReviewed).Tags.Clear();
        paper.Put("Beleg 4");
        paper.Put("Beleg 5");
        var second = await app.PullAsync(admin);
        Assert.Equal((2, 0, false), (second.Added, second.Gone, second.Complete));
        var third = await app.PullAsync(admin);
        Assert.Equal((2, 1, true), (third.Added, third.Gone, third.Complete));

        // a list with many slow pages ends too, and then nothing is changed
        paper.PageSize = 1;
        paper.Put("Beleg 6");
        paper.Answer = http =>
        {
            app.Clock.Advance(http.Request.Query.ContainsKey("page") ? PaperPatience.Budget / 2 : TimeSpan.Zero);
            return null;
        };
        paper.Asked.Clear();
        var list = await app.PullAsync(admin);
        Assert.Equal((0, false), (list.Added, list.Complete));
        Assert.StartsWith("MatPaper ist nicht erreichbar.", Assert.Single(list.Problems), StringComparison.Ordinal);
        Assert.Equal(2, paper.Asked.Count);
    }

    [DatabaseFact]
    public async Task A_company_whose_MatPaper_hangs_holds_up_no_other()
    {
        await using var hanging = await FakePaper.StartAsync();
        await using var paper = await FakePaper.StartAsync();
        var (_, firstAdmin) = await app.PaperCompanyAsync();
        var (_, secondAdmin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(firstAdmin, hanging);
        await app.ConnectPaperAsync(secondAdmin, paper);
        await app.InvoiceAsync(firstAdmin);
        await app.InvoiceAsync(secondAdmin);
        await app.DispatchAsync();
        using var served = new SemaphoreSlim(0);
        var inTime = false;
        hanging.Answer = http =>
        {
            // it answers only after the other company was served
            inTime = http.Request.Method != "POST" || served.Wait(TimeSpan.FromSeconds(30));
            return null;
        };
        paper.AfterUpload = _ =>
        {
            served.Release();
            return null;
        };
        await app.Services.GetRequiredService<ArchiveWorker>().RunOnceAsync();
        Assert.True(inTime);
        Assert.Single(hanging.Uploads);
        Assert.Single(paper.Uploads);
    }

    [DatabaseFact]
    public async Task A_company_out_of_use_sends_what_waits_and_fetches_nothing()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { PullHours = 1 });
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        paper.Put();
        var appId = await app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<Company>().Where(c => c.Id == company).Select(c => c.AppId).SingleAsync());
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().SetActiveAsync(appId, false));
        paper.Asked.Clear();
        var worker = app.Services.GetRequiredService<ArchiveWorker>();
        await worker.RunOnceAsync();
        Assert.Single(paper.Uploads);
        Assert.DoesNotContain(paper.Asked, a => a.Request.StartsWith("GET", StringComparison.Ordinal));

        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().SetActiveAsync(appId, true));
        await worker.RunOnceAsync();
        Assert.Single(await app.PaperReceiptsAsync(admin));
    }

    [DatabaseFact]
    public async Task What_the_key_was_not_allowed_goes_on_with_another_key_or_another_type()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { Type = "Ausgang" });
        await InvoicesAsync(admin, 2);
        var posts = 0;
        paper.Answer = http => http.Request.Method == "POST" && ++posts == 1 ? Results.Text("""{"documents":[{"name":"x","status":"blocked","id":null}],"failed":[]}""", "application/json") : null;
        Assert.Equal(2, await app.WorkAsync(company));
        Assert.All(await app.JobsAsync(admin), j => Assert.Equal(ArchiveJobStatus.Failed, j.Status));

        // another choice that has nothing to do with it wakes nobody; another type wakes the refused one, and only that
        await app.ConnectPaperAsync(admin, paper, i => i with { Tag = "Anders" });
        Assert.Equal(0, await app.SendAsync(company));
        await app.ConnectPaperAsync(admin, paper, i => i with { Type = "Rechnung" });
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Equal([ArchiveJobStatus.Done, ArchiveJobStatus.Failed], (await app.JobsAsync(admin)).Select(j => j.Status).Order());

        // the key of an administrator may do it
        await app.ConnectPaperAsync(admin, paper, i => i with { Type = "Ausgang" });
        await app.InvoiceAsync(admin);
        Assert.Equal(1, await app.WorkAsync(company));
        Assert.Single(await app.JobsAsync(admin), j => j.Error?.StartsWith("Der Schl\u00fcssel darf das", StringComparison.Ordinal) == true);
        paper.Answer = http => http.Request.Headers.Authorization == "Bearer mp_admin" ? Forward(http) : null;
        paper.IsAdmin = true;
        await app.ConnectPaperAsync(admin, paper.Address, "mp_admin", check: false);
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Equal(2, (await app.JobsAsync(admin)).Count(j => j.Status == ArchiveJobStatus.Done));

        // the fake knows one key: let it take this one for it
        static IResult? Forward(HttpContext http)
        {
            http.Request.Headers.Authorization = "Bearer " + FakePaper.Key;
            return null;
        }
    }

    [DatabaseFact]
    public async Task A_failure_that_comes_late_takes_nothing_back_from_whoever_woke_the_job()
    {
        await using var paper = await FakePaper.StartAsync();
        await using var other = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        await LastAttemptAsync(admin);

        // the tenth attempt is on its way to the old address when the new one is entered
        paper.Answer = http =>
        {
            if (http.Request.Method != "POST")
            {
                return null;
            }

            app.ConnectPaperAsync(admin, other.Address, FakePaper.Key, check: false).GetAwaiter().GetResult();
            return Results.StatusCode(504);
        };
        Assert.Equal(1, await app.SendAsync(company));
        var job = Assert.Single(await app.JobsAsync(admin));
        Assert.Equal((ArchiveJobStatus.Pending, 0), (job.Status, job.Attempts));
        Assert.Equal(1, await app.SendAsync(company));
        Assert.Single(other.Uploads);

        // the same between taking the job and sending it: the attempts it got back stay
        await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        await LastAttemptAsync(admin);
        other.Answer = http => http.Request.Method == "POST" ? Results.StatusCode(504) : null;
        await app.AsAsync(TestActors.System(company), async sp =>
        {
            var output = new WakingOutput(sp.GetRequiredService<IDocumentOutput>(), async () => await app.AsAsync(admin, async s =>
                await s.GetRequiredService<ArchiveService>().RetryAsync((await s.GetRequiredService<KernelDbContext>().Set<ArchiveJob>().SingleAsync(j => j.Status == ArchiveJobStatus.Pending)).AppId)));
            await Service(sp, output).RunDueAsync(1);
        });
        Assert.Single(await app.JobsAsync(admin), j => j is { Status: ArchiveJobStatus.Pending, Attempts: 0 });
        Assert.DoesNotContain(await app.JobsAsync(admin), j => j.Status == ArchiveJobStatus.Failed);
    }

    [DatabaseFact]
    public async Task A_fault_of_the_database_while_filed_is_stored_leaves_the_job_waiting_and_says_nothing()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var invoice = await app.InvoiceAsync(admin);
        await app.DispatchAsync();
        await LastAttemptAsync(admin);

        // the first time this job is stored as done the database fails, and only then: a sequence counts also what is taken back
        await SqlAsync(admin, $$"""
            CREATE SEQUENCE c07_faults;
            CREATE FUNCTION c07_fault() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN
              IF NEW."DocumentId" = '{{invoice.Id}}' AND (OLD."RemoteId" IS NULL AND NEW."RemoteId" IS NOT NULL) AND nextval('c07_faults') = 1 THEN RAISE EXCEPTION 'fault of the test'; END IF;
              RETURN NEW; END $f$;
            CREATE TRIGGER c07_fault BEFORE UPDATE ON kernel."ArchiveJob" FOR EACH ROW EXECUTE FUNCTION c07_fault();
            """);
        try
        {
            Assert.Equal(1, await app.SendAsync(company));
            var stored = await JobAsync(admin);
            Assert.Null(stored.RemoteId);
            Assert.Equal((ArchiveJobStatus.Failed, Problem + "Unexpected"), (stored.Status, stored.Error));
            Assert.Equal(0, await EventsAsync(admin));

            // MatPaper has the file; the next attempt settles it with event and history
            await app.AsAsync(admin, sp => sp.GetRequiredService<ArchiveService>().RetryAsync(stored.AppId));
            Assert.Equal(1, await app.SendAsync(company));
            stored = await JobAsync(admin);
            Assert.Equal((ArchiveJobStatus.Done, "duplicate", null), (stored.Status, stored.RemoteStatus, stored.Error));
            Assert.Equal(1, await EventsAsync(admin));
            var history = await app.AsAsync(admin, sp => sp.GetRequiredService<AuditTrail>().HistoryAsync(new RecordRef(DocumentRecord.Type, invoice.Id)));
            Assert.Single(history.Items, e => e.Action == ArchiveService.FiledAction);
        }
        finally
        {
            await SqlAsync(admin, "DROP TRIGGER c07_fault ON kernel.\"ArchiveJob\"; DROP FUNCTION c07_fault(); DROP SEQUENCE c07_faults;");
        }
    }

    // ------------------------------------------------------------------------------------------------------------- fetching

    [DatabaseFact]
    public async Task A_refused_key_stops_the_run_and_marks_nothing_as_gone()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var old = paper.Put("Alt");
        await app.PullAsync(admin);
        old.Tags.Clear();
        paper.Put("Eins");
        paper.Put("Zwei");
        paper.Asked.Clear();
        paper.Answer = http => http.Request.Path.Value!.EndsWith("/file", StringComparison.Ordinal) ? Results.StatusCode(401) : null;
        var result = await app.PullAsync(admin);
        Assert.Equal((2, 0, 0, false), (result.Found, result.Added, result.Gone, result.Complete));
        Assert.Equal(["Eins: MatPaper nimmt den Schl\u00fcssel nicht an. Trage einen neuen ein.", "Es sind noch nicht alle Belege da. Hole sie sp\u00e4ter noch einmal."], result.Problems);
        Assert.Single(paper.Asked, a => a.Request.EndsWith("/file", StringComparison.Ordinal));
        Assert.Equal(PaperReceiptStatus.New, Assert.Single(await app.PaperReceiptsAsync(admin)).Status);
    }

    [DatabaseFact]
    public async Task Files_that_always_fail_never_keep_the_newer_ones_out()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var broken = new HashSet<long> { paper.Put("Kaputt 1").Id };
        paper.Put("Gut 1");
        paper.Answer = http => broken.Any(id => http.Request.Path.Value!.EndsWith($"/{id}/file", StringComparison.Ordinal)) ? Results.StatusCode(504) : null;

        // one of them, the oldest, stops nothing at all
        var result = await app.PullAsync(admin);
        Assert.Equal((1, true), (result.Added, result.Complete));

        // three in a row look like a MatPaper that is away; the next run asks for the others first
        broken.UnionWith([paper.Put("Kaputt 2").Id, paper.Put("Kaputt 3").Id]);
        paper.Put("Gut 2");
        paper.Put("Gut 3");
        result = await app.PullAsync(admin);
        Assert.Equal((2, true), (result.Added, result.Complete));

        // also when all of them are new at once
        var (_, other) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(other, paper);
        paper.Documents.RemoveAll(d => d.Title == "Gut 1");
        result = await app.PullAsync(other);
        Assert.Equal((0, false), (result.Added, result.Complete));
        result = await app.PullAsync(other);
        Assert.Equal((2, true), (result.Added, result.Complete));
    }

    [DatabaseFact]
    public async Task Files_that_always_fail_never_keep_out_those_that_failed_once()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        var broken = new HashSet<long> { paper.Put("Kaputt 1").Id, paper.Put("Kaputt 2").Id, paper.Put("Kaputt 3").Id };
        paper.Answer = http => broken.Any(id => http.Request.Path.Value!.EndsWith($"/{id}/file", StringComparison.Ordinal)) ? Results.StatusCode(502) : null;
        Assert.Equal(3, (await app.PullAsync(admin)).Problems.Count);

        long[] once = [paper.Put("Einmal 1").Id, paper.Put("Einmal 2").Id, paper.Put("Einmal 3").Id];
        broken.UnionWith(once);
        Assert.Equal((0, false), (await app.PullAsync(admin)) is var both ? (both.Added, both.Complete) : default);
        broken.ExceptWith(once);

        // all six failed before: those that wait longest are asked for first, and then the others have their turn
        Assert.Equal((0, false), (await app.PullAsync(admin)) is var third ? (third.Added, third.Complete) : default);
        Assert.Equal((3, true), (await app.PullAsync(admin)) is var fourth ? (fourth.Added, fourth.Complete) : default);
        Assert.Equal(once, (await app.PaperReceiptsAsync(admin)).Select(r => r.RemoteId).Order());
    }

    [DatabaseFact]
    public async Task A_page_with_more_than_was_asked_for_is_refused_before_anything_is_kept()
    {
        await using var paper = await FakePaper.StartAsync();
        var (_, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper);
        foreach (var (items, total) in new[] { (501, 501), (1, 100_001), (1, -1) })
        {
            paper.Asked.Clear();
            var list = JsonSerializer.Serialize(new { items = Enumerable.Range(1, items).Select(i => new { id = i, modified = "2026-06-01T00:00:00Z" }), total });
            paper.Answer = http => http.Request.Query.ContainsKey("page") ? Results.Text(list, "application/json") : null;
            var result = await app.PullAsync(admin);
            Assert.False(result.Complete);
            Assert.Equal("Unter der Adresse antwortet kein MatPaper. Pr\u00fcfe die Adresse.", Assert.Single(result.Problems));
            Assert.Single(paper.Asked);
        }
    }

    [DatabaseFact]
    public async Task A_run_that_failed_is_tried_again_after_an_hour_and_is_not_the_last_fetching()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { PullHours = 168 });
        paper.Put();
        paper.Answer = http => http.Request.Query.ContainsKey("page") ? Results.StatusCode(503) : null;
        Assert.True(await DueAsync(company));
        using var client = app.ClientAs(admin);
        var html = await client.AssertPageAsync(PaperKit.Page + "/Receipts");
        Assert.Contains("MatPaper hat gerade ein Problem.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Zuletzt geholt", html, StringComparison.Ordinal);
        paper.Answer = null;
        app.Clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1));
        Assert.False(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await DueAsync(company));
        Assert.Single(await app.PaperReceiptsAsync(admin));
        Assert.Contains("Zuletzt geholt", await client.AssertPageAsync(PaperKit.Page + "/Receipts"), StringComparison.Ordinal);

        // a whole one holds for the week
        app.Clock.Advance(TimeSpan.FromHours(2));
        Assert.False(await DueAsync(company));
    }

    [DatabaseFact]
    public async Task A_file_that_failed_is_asked_for_again_after_an_hour_but_only_once()
    {
        await using var paper = await FakePaper.StartAsync();
        var (company, admin) = await app.PaperCompanyAsync();
        await app.ConnectPaperAsync(admin, paper, i => i with { PullHours = 168 });
        paper.Put();
        paper.Answer = http => http.Request.Path.Value!.EndsWith("/file", StringComparison.Ordinal) ? Results.StatusCode(502) : null;
        Assert.True(await DueAsync(company));
        paper.Answer = null;
        app.Clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1));
        Assert.False(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await DueAsync(company));
        Assert.Single(await app.PaperReceiptsAsync(admin));

        // one that keeps failing costs one more run, then the time the company chose holds
        var broken = paper.Put("Kaputt").Id;
        paper.Answer = http => http.Request.Path.Value!.EndsWith($"/{broken}/file", StringComparison.Ordinal) ? Results.StatusCode(502) : null;
        app.Clock.Advance(TimeSpan.FromHours(168));
        Assert.True(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromHours(167));
        Assert.False(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True(await DueAsync(company));

        // a file MatPaper does not have is no outage
        paper.Answer = http => http.Request.Path.Value!.EndsWith("/file", StringComparison.Ordinal) ? Results.StatusCode(404) : null;
        paper.Put("Fehlt");
        app.Clock.Advance(TimeSpan.FromHours(168));
        Assert.True(await DueAsync(company));
        app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.False(await DueAsync(company));
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private async Task InvoicesAsync(BizActor admin, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await app.InvoiceAsync(admin);
        }

        await app.DispatchAsync();
    }

    /// <summary>The next attempt of what waits is the last one.</summary>
    private Task LastAttemptAsync(BizActor admin) => app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<ArchiveJob>()
        .Where(j => j.Status == ArchiveJobStatus.Pending).ExecuteUpdateAsync(s => s.SetProperty(j => j.Attempts, ArchiveService.MaxAttempts - 1)));

    private Task<bool> DueAsync(long company) => app.AsAsync(TestActors.System(company), sp => sp.GetRequiredService<PaperReceiptService>().PullIfDueAsync());

    private Task<ArchiveJob> JobAsync(BizActor admin) => app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Set<ArchiveJob>().AsNoTracking().SingleAsync());

    private Task<int> EventsAsync(BizActor admin) =>
        app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().OutboxMessage.CountAsync(m => m.CompanyId == admin.CompanyId && m.Type == ArchiveEvents.Filed));

    private Task SqlAsync(BizActor admin, string sql) => app.AsAsync(admin, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync(sql));

    private static ArchiveService Service(IServiceProvider sp, IDocumentOutput output) => new(
        sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetRequiredService<PaperConnectionService>(), sp.GetRequiredService<IPaperArchive>(), output,
        sp.GetRequiredService<IDocumentTypes>(), sp.GetRequiredService<IInvoiceReader>(), sp.GetRequiredService<ICompanyReader>(), sp.GetRequiredService<IRecordLinks>(), sp.GetRequiredService<IAuditLog>(),
        NullLogger<ArchiveService>.Instance);

    /// <summary>The stored files; while one is read, somebody presses "Erneut versuchen".</summary>
    private sealed class WakingOutput(IDocumentOutput inner, Func<Task> wake) : IDocumentOutput
    {
        public async Task<DocumentFile> PdfAsync(Guid appId, CancellationToken ct = default)
        {
            await wake();
            return await inner.PdfAsync(appId, ct);
        }

        public Task<DocumentPreview> PreviewAsync(Guid appId, int page = 1, int dpi = 110, CancellationToken ct = default) => inner.PreviewAsync(appId, page, dpi, ct);

        public Task<DocumentFile> XmlAsync(Guid appId, CancellationToken ct = default) => inner.XmlAsync(appId, ct);

        public Task<IReadOnlyList<DocumentArtifactDto>> ArtifactsAsync(Guid appId, CancellationToken ct = default) => inner.ArtifactsAsync(appId, ct);

        public Task<IReadOnlySet<Guid>> WithoutPdfAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) => inner.WithoutPdfAsync(appIds, ct);
    }
}
