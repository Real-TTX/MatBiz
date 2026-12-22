using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Transfer;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Transfer;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using MatBiz.Web.Lists;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Transfer;

/// <summary>
/// Import and export against a real PostgreSQL (port of generation 2's <c>TransferTests</c>): a file through the rules of the test module, the test
/// run, the rights of target and source, limits, a module that is off, the export of a list, other companies and the clean-up of the files.
/// </summary>
public sealed partial class TransferTests(TransferFactory app) : IClassFixture<TransferFactory>
{
    private const string Api = "/api/apps/v1/transfer/";

    /// <summary>Four rows: two fine, one without a name (line 3), one with an amount that is no number (line 4).</summary>
    private const string Things = "Bezeichnung;Art;Menge\nSchraube;a;5\n;a;1\nMutter;b;zwei\nScheibe;b;3\n";

    private static readonly JsonSerializerOptions Json = PageKit.Json;

    [GeneratedRegex("/transfer/job\\?id=([0-9a-f-]{36})")]
    private static partial Regex JobLink();

    [DatabaseFact]
    public async Task A_file_is_checked_then_imported_through_the_rules_of_the_module()
    {
        var admin = TestActors.Admin(TransferFactory.NewCompany());
        await app.EnsureTablesAsync();
        var client = app.ClientAs(admin);

        using var checkResponse = await client.PostAsync(new Uri(Api + "imports/transfertest.things?dryRun=true", UriKind.Relative), File(Things));
        Assert.Equal(HttpStatusCode.OK, checkResponse.StatusCode);
        var check = (await checkResponse.Content.ReadFromJsonAsync<ImportSummaryDto>(Json))!;
        Assert.Equal((4, 2, 2, 0, 0), (check.Rows, check.Valid, check.Invalid, check.Imported, check.Failed));
        Assert.Equal([(3, "name"), (4, "amount")], check.Errors.Select(e => (e.Line, e.Field)));
        Assert.Equal("Bitte einen Titel eingeben.", check.Errors[0].Message);
        Assert.Empty(await app.ThingsAsync(admin));

        using var runResponse = await client.PostAsync(new Uri(Api + "imports/transfertest.things", UriKind.Relative), File(Things));
        var run = (await runResponse.Content.ReadFromJsonAsync<ImportSummaryDto>(Json))!;
        Assert.Equal((4, 2, 2, 2, 2), (run.Rows, run.Valid, run.Invalid, run.Imported, run.Failed));
        var things = await app.ThingsAsync(admin);
        Assert.Equal(["Scheibe", "Schraube"], things.Select(t => t.Name));
        Assert.Equal(5, things.Single(t => t.Name == "Schraube").Amount);

        // the import of the API is kept as a completed import with its errors, and announced
        var jobs = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().JobsAsync(ListRequest.Default));
        var job = Assert.Single(jobs.Items);
        Assert.Equal((ImportJobStatus.Completed, 2, 2, false), (job.Status, job.Imported, job.Failed, job.HasFile));
        var events = await app.RunAsync(admin, sp => sp.GetRequiredService<Kernel.Data.KernelDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.Type == TransferEvents.ImportCompleted && m.CompanyId == admin.CompanyId).Select(m => m.Payload).ToListAsync());
        Assert.Contains(job.Id.ToString(), Assert.Single(events), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_go_upload_mapping_check_import()
    {
        var company = TransferFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.EnsureTablesAsync();
        var client = app.ClientAs(admin);

        // step 1: the target with its fields, the template, the upload
        var import = await client.AssertPageAsync("/transfer/import?type=transfertest.things");
        Assert.Contains("Bezeichnung", import, StringComparison.Ordinal);
        using var template = await client.GetAsync(new Uri("/transfer/import?type=transfertest.things&handler=Template", UriKind.Relative));
        Assert.Equal("attachment", template.Content.Headers.ContentDisposition?.DispositionType);
        Assert.StartsWith("Titel;Text;Amount", Encoding.UTF8.GetString(await template.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF'), StringComparison.Ordinal);

        using var uploaded = await PostFileAsync(client, "/transfer/import?type=transfertest.things", Things, "dinge.csv");
        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
        var id = Guid.Parse(JobLink().Match(uploaded.Headers.Location!.OriginalString).Groups[1].Value);
        var transfers = (IServiceProvider sp) => sp.GetRequiredService<ITransfers>();
        var job = (await app.RunAsync(admin, sp => transfers(sp).FindAsync(id)))!;
        Assert.Equal(ImportJobStatus.Uploaded, job.Status);
        Assert.Equal(new Dictionary<string, int> { ["name"] = 0, ["kind"] = 1, ["amount"] = 2 }, job.Mapping);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(admin, sp => transfers(sp).RunAsync(id)));
        Assert.Equal("not_checked", refused.Code);

        // step 2: the mapping as a list of field and choice; the amount is not imported, so "zwei" is no longer a problem
        var page = await client.AssertPageAsync("/transfer/job?id=" + id);
        Assert.Contains("name=\"Map[name]\"", page, StringComparison.Ordinal);
        using var checkedResponse = await client.PostFormAsync("/transfer/job?id=" + id, new Dictionary<string, string>
        {
            ["Id"] = id.ToString(),
            ["Map[name]"] = "0",
            ["Map[kind]"] = "1",
            ["Map[amount]"] = "-1",
        }, "/transfer/job?id=" + id + "&handler=Check");
        Assert.Equal(HttpStatusCode.Redirect, checkedResponse.StatusCode);
        job = (await app.RunAsync(admin, sp => transfers(sp).FindAsync(id)))!;
        Assert.Equal((ImportJobStatus.Checked, 3, 1), (job.Status, job.Valid, job.Invalid));
        Assert.Equal(3, Assert.Single(job.Errors).Line);
        Assert.Empty(await app.ThingsAsync(admin));

        // a required field without a column says so at the mapping and keeps the choice
        using var missing = await client.PostFormAsync("/transfer/job?id=" + id, new Dictionary<string, string>
        {
            ["Id"] = id.ToString(),
            ["Map[name]"] = "-1",
        }, "/transfer/job?id=" + id + "&handler=Check");
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        Assert.Contains("Ordne eine Spalte zu", WebUtility.HtmlDecode(await missing.Content.ReadAsStringAsync()), StringComparison.Ordinal);

        // step 3: import; the page shows the result and the row that was left out; a second run makes nothing twice
        var checkedPage = await client.AssertPageAsync("/transfer/job?id=" + id);
        Assert.Contains("id=\"job-run\"", checkedPage, StringComparison.Ordinal);
        using var ran = await client.PostFormAsync("/transfer/job?id=" + id, new Dictionary<string, string> { ["Id"] = id.ToString() }, "/transfer/job?id=" + id + "&handler=Run");
        Assert.Equal(HttpStatusCode.Redirect, ran.StatusCode);
        job = (await app.RunAsync(admin, sp => transfers(sp).FindAsync(id)))!;
        Assert.Equal((ImportJobStatus.Completed, 3, 1, false), (job.Status, job.Imported, job.Failed, job.HasFile));
        Assert.Equal(["Mutter", "Scheibe", "Schraube"], (await app.ThingsAsync(admin)).Select(t => t.Name));
        var again = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(admin, sp => transfers(sp).RunAsync(id)));
        Assert.Equal("not_checked", again.Code);
        Assert.Equal(3, (await app.ThingsAsync(admin)).Count);

        var done = await client.AssertPageAsync("/transfer/job?id=" + id);
        Assert.Contains("id=\"job-done\"", done, StringComparison.Ordinal);
        Assert.Contains("id=\"job-error-report\"", done, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"job-mapping\"", done, StringComparison.Ordinal);
        var overview = await client.AssertPageAsync("/transfer");
        Assert.Contains("dinge.csv", overview, StringComparison.Ordinal);
        Assert.Contains("/transfer/job?id=" + id, overview, StringComparison.Ordinal);

        using var report = await client.GetAsync(new Uri("/transfer/job?id=" + id + "&handler=Errors", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        var csv = Csv.Read(await report.Content.ReadAsByteArrayAsync());
        Assert.Equal(["Zeile", "Spalte", "Meldung"], csv.Headers);
        Assert.Equal(["3", "Bezeichnung", "Bitte einen Titel eingeben."], Assert.Single(csv.Rows).Cells);
    }

    [DatabaseFact]
    public async Task Targets_and_sources_need_their_own_rights()
    {
        var company = TransferFactory.NewCompany();
        await app.EnsureTablesAsync();

        // the right of the kernel alone: no target, no source
        var importer = TestActors.Person(company, KernelRights.TransferImport, KernelRights.TransferExport);
        Assert.Empty(await app.RunAsync(importer, sp => sp.GetRequiredService<ITransfers>().TargetsAsync()));
        Assert.DoesNotContain(await app.RunAsync(importer, sp => sp.GetRequiredService<ITransfers>().SourcesAsync()), s => s.Type == ThingTarget.TypeName);
        var noTarget = await Assert.ThrowsAsync<BizException>(() => UploadAsync(importer, Things));
        Assert.Equal("not_found", noTarget.Code);
        var noSource = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(importer, sp => sp.GetRequiredService<ITransfers>().ExportAsync(ThingTarget.TypeName, null)));
        Assert.Equal("not_found", noSource.Code);
        using (var refused = await app.ClientAs(importer).GetAsync(new Uri(Api + "exports/" + ThingTarget.TypeName, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        // the right of the module alone: no target either, and the API says forbidden
        var writer = TestActors.Person(company, TransferTestModule.Write, TransferTestModule.Export);
        Assert.Empty(await app.RunAsync(writer, sp => sp.GetRequiredService<ITransfers>().TargetsAsync()));
        Assert.Empty(await app.RunAsync(writer, sp => sp.GetRequiredService<ITransfers>().SourcesAsync()));
        var forbidden = await Assert.ThrowsAsync<BizException>(() => UploadAsync(writer, Things));
        Assert.Equal("forbidden", forbidden.Code);
        using (var targets = await app.ClientAs(writer).GetAsync(new Uri(Api + "targets", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, targets.StatusCode);
        }

        using (var page = await app.ClientAs(writer).GetAsync(new Uri("/transfer/import?type=" + ThingTarget.TypeName, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        // both: the target and the source are there
        var both = TestActors.Person(company, KernelRights.TransferImport, KernelRights.TransferExport, TransferTestModule.Write, TransferTestModule.Export);
        var target = Assert.Single(await app.RunAsync(both, sp => sp.GetRequiredService<ITransfers>().TargetsAsync()), t => t.Type == ThingTarget.TypeName);
        Assert.Equal(["name", "kind", "amount"], target.Fields.Select(f => f.Name));
        Assert.True(target.Fields[0].Required);
        Assert.Contains(await app.RunAsync(both, sp => sp.GetRequiredService<ITransfers>().SourcesAsync()), s => s.Type == ThingTarget.TypeName && s.ListId == ThingService.ListId);
        var job = await UploadAsync(both, Things);
        Assert.Equal(4, job.Rows);
        var targetsJson = await app.ClientAs(both).GetJsonAsync<List<ImportTargetDto>>(Api + "targets");
        Assert.Contains(targetsJson, t => t.Type == ThingTarget.TypeName);
    }

    [DatabaseFact]
    public async Task The_test_run_saves_nothing()
    {
        var admin = TestActors.Admin(TransferFactory.NewCompany());
        await app.EnsureTablesAsync();
        var job = await UploadAsync(admin, Things);
        var checkedJob = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(job.Id, job.Mapping));
        Assert.Equal((2, 2), (checkedJob.Valid, checkedJob.Invalid));
        var summary = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().ImportFileAsync(ThingTarget.TypeName, Upload(Things), dryRun: true));
        Assert.Equal(2, summary.Valid);

        // no thing, and the test run of the API keeps no import
        Assert.Empty(await app.ThingsAsync(admin));
        var jobs = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().JobsAsync(ListRequest.Default));
        Assert.Equal(job.Id, Assert.Single(jobs.Items).Id);
        Assert.Equal(ImportJobStatus.Checked, jobs.Items[0].Status);
    }

    [DatabaseFact]
    public async Task The_test_run_through_the_API_and_the_page_give_the_same_numbers()
    {
        var admin = TestActors.Admin(TransferFactory.NewCompany());
        await app.EnsureTablesAsync();
        var client = app.ClientAs(admin);
        using var api = await client.PostAsync(new Uri(Api + "imports/transfertest.things?dryRun=true", UriKind.Relative), File(Things));
        var summary = (await api.Content.ReadFromJsonAsync<ImportSummaryDto>(Json))!;

        using var uploaded = await PostFileAsync(client, "/transfer/import?type=transfertest.things", Things, "dinge.csv");
        var id = Guid.Parse(JobLink().Match(uploaded.Headers.Location!.OriginalString).Groups[1].Value);
        var job = (await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().FindAsync(id)))!;
        var form = new Dictionary<string, string> { ["Id"] = id.ToString() };
        foreach (var (field, column) in job.Mapping)
        {
            form[$"Map[{field}]"] = column.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        using var checkedResponse = await client.PostFormAsync("/transfer/job?id=" + id, form, "/transfer/job?id=" + id + "&handler=Check");
        Assert.Equal(HttpStatusCode.Redirect, checkedResponse.StatusCode);
        job = (await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().FindAsync(id)))!;
        Assert.Equal((summary.Rows, summary.Valid, summary.Invalid), (job.Rows, job.Valid, job.Invalid));
        Assert.Equal(summary.Errors.Select(e => (e.Line, e.Field, e.Message)), job.Errors.Select(e => (e.Line, e.Field, e.Message)));
        var page = await client.AssertPageAsync("/transfer/job?id=" + id);
        Assert.Contains($"id=\"job-valid\">{summary.Valid}<", page, StringComparison.Ordinal);
        Assert.Contains($"id=\"job-invalid\">{summary.Invalid}<", page, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task A_row_that_fails_does_not_stop_the_others()
    {
        var admin = TestActors.Admin(TransferFactory.NewCompany());
        await app.EnsureTablesAsync();

        // line 3 throws something unexpected in the module, line 4 is too long for the database (its save fails and leaves the context spoilt)
        var tooLong = new string('x', Thing.NameLength + 10);
        var file = $"Bezeichnung;Art;Menge\nErstes;a;1\nKnall;boom;2\n{tooLong};a;3\nLetztes;b;4\n";
        var job = await UploadAsync(admin, file);
        job = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(job.Id, job.Mapping));
        Assert.Equal((3, 1), (job.Valid, job.Invalid));
        Assert.Equal("Diese Zeile ließ sich nicht verarbeiten.", Assert.Single(job.Errors, e => e.Line == 3).Message);

        job = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().RunAsync(job.Id));
        Assert.Equal((ImportJobStatus.Completed, 2, 2), (job.Status, job.Imported, job.Failed));
        Assert.Equal([3, 4], job.Errors.Select(e => e.Line));
        Assert.Equal(["Erstes", "Letztes"], (await app.ThingsAsync(admin)).Select(t => t.Name));
    }

    [DatabaseFact]
    public async Task A_file_beyond_the_limits_is_refused_and_leaves_nothing_behind()
    {
        var company = TransferFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.EnsureTablesAsync();
        var limits = await app.RunAsync(admin, sp => Task.FromResult(sp.GetRequiredService<ITransfers>().Limits));

        var rows = new StringBuilder("Bezeichnung\n");
        for (var i = 0; i <= limits.MaxRows; i++)
        {
            rows.Append('n').Append(i).Append('\n');
        }

        var large = new byte[(int)limits.MaxBytes + 1];
        Array.Fill(large, (byte)'a');
        await Refused(admin, "too_many_rows", Encoding.UTF8.GetBytes(rows.ToString()), "viele.csv");
        await Refused(admin, "too_large", large, "gross.csv");
        await Refused(admin, "not_csv", [0x50, 0x4B, 0x03, 0x04, 0x14, 0, 6, 0], "tabelle.csv");
        await Refused(admin, "not_csv", Encoding.UTF8.GetBytes(Things), "dinge.xlsx");
        await Refused(admin, "empty", [], "leer.csv");
        await Refused(admin, "empty", Encoding.UTF8.GetBytes("Bezeichnung;Menge\n;\n"), "kopf.csv");

        // the API says the same with the status of the code; a file too large is 413
        using var api = await app.ClientAs(admin).PostAsync(new Uri(Api + "imports/transfertest.things?dryRun=true", UriKind.Relative), File(Encoding.UTF8.GetString(large)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, api.StatusCode);

        Assert.Equal(0, (await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().JobsAsync(ListRequest.Default))).Total);
        Assert.Empty(FilesOf(company));
        Assert.Empty(await app.ThingsAsync(admin));
    }

    [DatabaseFact]
    public async Task Targets_of_a_module_that_is_off_are_gone()
    {
        var company = TransferFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.EnsureTablesAsync();
        var job = await UploadAsync(admin, Things);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(TransferTestModule.ModuleKey));
        try
        {
            Assert.DoesNotContain(await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().TargetsAsync()), t => t.Type == ThingTarget.TypeName);
            Assert.DoesNotContain(await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().SourcesAsync()), s => s.Type == ThingTarget.TypeName);
            var upload = await Assert.ThrowsAsync<BizException>(() => UploadAsync(admin, Things));
            Assert.Equal("not_found", upload.Code);
            var check = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(job.Id, job.Mapping)));
            Assert.Equal("not_found", check.Code);
            var client = app.ClientAs(admin);
            using (var page = await client.GetAsync(new Uri("/transfer/import?type=" + ThingTarget.TypeName, UriKind.Relative)))
            {
                Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
            }

            using (var export = await client.GetAsync(new Uri("/transfer/export?type=" + ThingTarget.TypeName, UriKind.Relative)))
            {
                Assert.Equal(HttpStatusCode.NotFound, export.StatusCode);
            }

            // the import stays in the overview, its page says the target is gone
            var gone = await client.AssertPageAsync("/transfer/job?id=" + job.Id);
            Assert.Contains("id=\"job-target-gone\"", gone, StringComparison.Ordinal);
        }
        finally
        {
            await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(TransferTestModule.ModuleKey, false));
        }

        Assert.Contains(await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().TargetsAsync()), t => t.Type == ThingTarget.TypeName);
    }

    [DatabaseFact]
    public async Task An_export_from_a_list_follows_its_filter_and_sorting()
    {
        var company = TransferFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.EnsureTablesAsync();
        await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().ImportFileAsync(
            ThingTarget.TypeName,
            Upload("Bezeichnung;Art;Menge\nAnker;a;2\nBolzen;b;9\nDuebel;a;7\nEcke;a;-5\nFeder;b;1\n"),
            dryRun: false));
        var client = app.ClientAs(admin);

        // the list's filter (kind a) and sort (amount, descending), from the address the list builds, without pages
        var href = ListExport.Href(ThingTarget.TypeName, new ListRequest
        {
            Filters = new Dictionary<string, string> { ["kind"] = "a" },
            Sort = "amount",
            Descending = true,
            Page = 2,
        });
        Assert.Equal("/transfer/export?type=transfertest.things&kind=a&sort=amount&dir=desc", href);
        using var response = await client.GetAsync(new Uri(href, UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var csv = Csv.Read(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(["Titel", "Text", "Amount"], csv.Headers);
        Assert.Equal(["Duebel", "Anker", "Ecke"], csv.Rows.Select(r => r[0]));
        Assert.Equal("-5", csv.Rows[2][2]);

        // the search through the API, and without a query every row by the default sort
        var searched = Csv.Read(await client.GetByteArrayAsync(new Uri(Api + "exports/transfertest.things?q=er&sort=name&dir=asc", UriKind.Relative)));
        Assert.Equal(["Anker", "Feder"], searched.Rows.Select(r => r[0]));
        var all = Csv.Read(await client.GetByteArrayAsync(new Uri("/transfer/export?type=transfertest.things", UriKind.Relative)));
        Assert.Equal(["Anker", "Bolzen", "Duebel", "Ecke", "Feder"], all.Rows.Select(r => r[0]));

        // the file goes back in: its headers are recognised
        var again = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().ImportFileAsync(
            ThingTarget.TypeName, new FileUpload("export.csv", 0, new MemoryStream(Csv.Write(csv.Headers, csv.Rows.Select(r => (IReadOnlyList<string?>)[.. r.Cells])))), dryRun: true));
        Assert.Equal((3, 3), (again.Rows, again.Valid));

        // the list of notes of the sample offers "Exportieren" with what it shows
        var notes = await client.AssertPageAsync("/sample?view=all&text=with&sort=title&dir=desc");
        Assert.Contains("data-list-export", notes, StringComparison.Ordinal);
        Assert.Contains("/transfer/export?type=sample.notes&text=with&sort=title&dir=desc", notes, StringComparison.Ordinal);
        var reader = TestActors.Person(company, "sample.notes.read");
        Assert.DoesNotContain("data-list-export", await app.ClientAs(reader).AssertPageAsync("/sample"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_the_job_or_the_file()
    {
        var mine = TransferFactory.NewCompany();
        var theirs = TransferFactory.NewCompany();
        var admin = TestActors.Admin(mine);
        var other = TestActors.Admin(theirs);
        await app.EnsureTablesAsync();
        var job = await UploadAsync(admin, Things);
        Assert.Single(FilesOf(mine));

        Assert.Null(await app.RunAsync(other, sp => sp.GetRequiredService<ITransfers>().FindAsync(job.Id)));
        Assert.Null(await app.RunAsync(other, sp => sp.GetRequiredService<ITransfers>().ErrorReportAsync(job.Id)));
        Assert.Equal(0, (await app.RunAsync(other, sp => sp.GetRequiredService<ITransfers>().JobsAsync(ListRequest.Default))).Total);
        foreach (var attempt in new Func<IServiceProvider, Task>[]
                 {
                     sp => sp.GetRequiredService<ITransfers>().CheckAsync(job.Id, job.Mapping),
                     sp => sp.GetRequiredService<ITransfers>().RunAsync(job.Id),
                 })
        {
            var refused = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(other, async sp =>
            {
                await attempt(sp);
                return true;
            }));
            Assert.Equal("not_found", refused.Code);
        }

        var client = app.ClientAs(other);
        foreach (var url in new[] { "/transfer/job?id=" + job.Id, "/transfer/job?id=" + job.Id + "&handler=Errors" })
        {
            using var page = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        Assert.DoesNotContain("dinge.csv", await client.AssertPageAsync("/transfer"), StringComparison.Ordinal);
        Assert.Empty(FilesOf(theirs));
        Assert.Single(FilesOf(mine));
        Assert.Equal(ImportJobStatus.Uploaded, (await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().FindAsync(job.Id)))!.Status);
    }

    [DatabaseFact]
    public async Task The_error_list_names_line_column_and_message_in_the_language_of_the_person()
    {
        var admin = TestActors.Admin(TransferFactory.NewCompany()) with { Language = "en" };
        await app.EnsureTablesAsync();

        // a cell with a line break: the row after it starts two lines later in the file
        var job = await UploadAsync(admin, "Bezeichnung;Art;Menge\n\"Zwei\nZeilen\";a;1\n;b;2\n");
        job = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(job.Id, job.Mapping));
        Assert.Equal(1, job.Invalid);
        var file = await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().ErrorReportAsync(job.Id));
        using var reader = new MemoryStream();
        await file!.Content.CopyToAsync(reader);
        var csv = Csv.Read(reader.ToArray());
        Assert.Equal(["Line", "Column", "Message"], csv.Headers);
        Assert.Equal(["4", "Bezeichnung", "Please enter a title."], Assert.Single(csv.Rows).Cells);
        Assert.EndsWith("-errors.csv", file.FileName, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task No_uploaded_file_is_left_after_an_import_or_after_seven_days()
    {
        var company = TransferFactory.NewCompany();
        var admin = TestActors.Admin(company);
        await app.EnsureTablesAsync();

        var imported = await UploadAsync(admin, Things);
        await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(imported.Id, imported.Mapping));
        await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().RunAsync(imported.Id));
        Assert.Empty(FilesOf(company));

        var waiting = await UploadAsync(admin, Things);
        Assert.Single(FilesOf(company));
        await CleanAsync(company);
        Assert.Single(FilesOf(company));

        app.Clock.Advance(TransferCleanup.Keep + TimeSpan.FromHours(1));
        await CleanAsync(company);
        Assert.Empty(FilesOf(company));
        var gone = (await app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().FindAsync(waiting.Id)))!;
        Assert.Equal((ImportJobStatus.Failed, false), (gone.Status, gone.HasFile));
        var refused = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(admin, sp => sp.GetRequiredService<ITransfers>().CheckAsync(waiting.Id, waiting.Mapping)));
        Assert.Equal("job_closed", refused.Code);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private Task CleanAsync(long company) =>
        app.RunAsync(TestActors.System(company), async sp =>
        {
            await sp.GetRequiredService<TransferCleanup>().RunAsync(CancellationToken.None);
            return true;
        });

    private Task<ImportJobDto> UploadAsync(BizActor actor, string csv, string name = "dinge.csv") =>
        app.RunAsync(actor, sp => sp.GetRequiredService<ITransfers>().UploadAsync(ThingTarget.TypeName, Upload(csv, name)));

    private async Task Refused(BizActor actor, string code, byte[] bytes, string name)
    {
        var refused = await Assert.ThrowsAsync<BizException>(() => app.RunAsync(actor, sp =>
            sp.GetRequiredService<ITransfers>().UploadAsync(ThingTarget.TypeName, new FileUpload(name, bytes.Length, new MemoryStream(bytes)))));
        Assert.Equal((code, "file"), (refused.Code, refused.Field));
    }

    private string[] FilesOf(long company)
    {
        var folder = Path.Combine(app.DataDirectory, "tmp", "import", company.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
    }

    private static FileUpload Upload(string csv, string name = "dinge.csv")
    {
        var bytes = Encoding.UTF8.GetBytes(csv);
        return new FileUpload(name, bytes.Length, new MemoryStream(bytes));
    }

    private static MultipartFormDataContent File(string csv)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", "dinge.csv");
        return form;
    }

    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string page, string csv, string name)
    {
        var token = await client.TokenAsync(page);
        using var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent(ThingTarget.TypeName), "type" },
        };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        content.Add(file, "file", name);
        return await client.PostAsync(new Uri(page, UriKind.Relative), content);
    }
}
