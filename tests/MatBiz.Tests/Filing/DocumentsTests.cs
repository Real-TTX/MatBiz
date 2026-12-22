using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Modules;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Filing.DocumentsKit;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Tests.Filing;

/// <summary>
/// The module "Dokumente" (V-13; port of generation 2's <c>DocumentsTests</c>) against PostgreSQL: upload, versions, download, the kinds of file
/// of the kernel's file store (K-15), rights, companies, switching the module, search, <c>GET changes</c>, the tile and the events.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class DocumentsTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_document_is_uploaded_versioned_and_downloaded()
    {
        var company = await app.CreateCompanyAsync("Dokumente A");
        var client = app.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Write));

        var document = await client.UploadAsync("Rahmenvertrag 2026.txt", "Version eins", ("kind", "contract"), ("tags", "Vertrag, 2026, vertrag"));
        var id = document.GetProperty("id").GetGuid();
        Assert.Equal("Rahmenvertrag 2026", document.GetProperty("title").GetString());
        Assert.Equal("text/plain", document.GetProperty("contentType").GetString());
        Assert.Equal(("contract", "Vertrag"), (document.GetProperty("kind").GetString(), document.GetProperty("kindLabel").GetString()));
        Assert.Equal(["Vertrag", "2026"], document.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(1, document.GetProperty("currentVersion").GetInt32());

        using (var second = await client.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("Rahmenvertrag 2026 v2.txt", "Version zwei", ("comment", "Preise angepasst"))))
        {
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            Assert.Equal(2, (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("currentVersion").GetInt32());
        }

        // the current version, as an attachment that a browser never runs
        using (var current = await client.GetAsync(new Uri($"{Api}/{id}/content", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
            Assert.Equal("Version zwei", await current.Content.ReadAsStringAsync());
            Assert.Equal("attachment", current.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("Rahmenvertrag 2026 v2.txt", current.Content.Headers.ContentDisposition?.FileNameStar);
            Assert.Equal("nosniff", current.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.StartsWith("text/plain", current.Content.Headers.ContentType?.ToString(), StringComparison.Ordinal);
        }

        Assert.Equal("Version eins", await client.GetStringAsync(new Uri($"{Api}/{id}/content?version=1", UriKind.Relative)));
        using (var none = await client.GetAsync(new Uri($"{Api}/{id}/content?version=3", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        var versions = await client.GetJsonAsync<JsonElement>($"{Api}/{id}/versions");
        Assert.Equal([2, 1], versions.EnumerateArray().Select(v => v.GetProperty("number").GetInt32()));
        Assert.Equal("Preise angepasst", versions[0].GetProperty("comment").GetString());
        Assert.Equal("Test Person", versions[0].GetProperty("createdBy").GetString());
        Assert.Equal(64, versions[0].GetProperty("sha256").GetString()!.Length);

        // the page downloads an old version the same way
        using (var page = await client.GetAsync(new Uri($"/documents/Details?id={id}&handler=Download&version=1", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal("Version eins", await page.Content.ReadAsStringAsync());
            Assert.Equal("attachment", page.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.DoesNotContain("html", page.Content.Headers.ContentType?.ToString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
    }

    [DatabaseFact]
    public async Task The_same_content_is_not_a_new_version()
    {
        var company = await app.CreateCompanyAsync("Dokumente gleich");
        var client = app.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Write));
        var id = (await client.UploadAsync("Police.txt", "Police 2026")).GetProperty("id").GetGuid();

        // the same bytes under another name: refused before anything is stored
        using (var same = await client.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("Police kopie.txt", "Police 2026")))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, same.StatusCode);
            var problem = await ProblemAsync(same);
            Assert.Equal(("same_content", "file"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        var files = (await app.AsAsync(TestActors.Admin(company.Id), StoredFilesAsync)).Count;
        Assert.Equal(1, files);
        Assert.Single((await client.GetJsonAsync<JsonElement>($"{Api}/{id}/versions")).EnumerateArray());

        // another content of the same size is a version
        using var other = await client.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("Police.txt", "Police 2027"));
        Assert.Equal(HttpStatusCode.Created, other.StatusCode);
    }

    [DatabaseFact]
    public async Task Two_versions_at_once_end_in_a_conflict()
    {
        var company = await app.CreateCompanyAsync("Dokumente zugleich");
        var actor = Person(company.Id, DocumentsModule.Read, DocumentsModule.Write);
        var id = (await app.ClientAs(actor).UploadAsync("Vertrag.txt", "Version eins")).GetProperty("id").GetGuid();
        Task<FiledDocumentDto> AddAsync(Stream content, string name) => app.AsAsync(actor, sp => sp.GetRequiredService<DocumentService>().AddVersionAsync(
            id, new FileUpload(name, content.Length, content), null));

        // while the first upload is still read, a second one is stored completely
        using var second = new MemoryStream("Version zwei von Ben"u8.ToArray());
        using var first = new InterruptedStream("Version zwei von Anna"u8.ToArray(), () => AddAsync(second, "Ben.txt"));
        var refused = await Assert.ThrowsAsync<BizConflictException>(() => AddAsync(first, "Anna.txt"));

        var stored = await app.AsAsync(actor, sp => sp.GetRequiredService<DocumentService>().GetAsync(id));
        Assert.Equal(stored!.Revision, refused.CurrentRevision);
        Assert.Equal((2, "Ben.txt"), (stored.CurrentVersion, stored.FileName));
        Assert.Equal([2, 1], stored.Versions.Select(v => v.Number));
    }

    [DatabaseFact]
    public async Task The_id_of_a_deleted_document_is_taken()
    {
        var company = await app.CreateCompanyAsync("Dokumente Id");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.NewGuid();
        await client.UploadAsync("Police.txt", "Police 2026", ("id", id.ToString()));
        using (var deleted = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using var again = await client.PostAsync(new Uri(Api, UriKind.Relative), Form("Police.txt", "Police 2027", ("id", id.ToString())));
        Assert.Equal((HttpStatusCode.Conflict, "id_taken"), (again.StatusCode, (await ProblemAsync(again)).GetProperty("code").GetString()));
    }

    /// <summary>A file whose first read lets something else happen first.</summary>
    private sealed class InterruptedStream(byte[] content, Func<Task> before) : MemoryStream(content)
    {
        private Func<Task>? _before = before;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _before, null) is { } run)
            {
                await run();
            }

            return await base.ReadAsync(buffer, cancellationToken);
        }

        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            await ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
    }

    [DatabaseFact]
    public async Task Files_a_browser_could_run_are_refused_whatever_the_settings_say()
    {
        // the settings allow every ending, those a browser runs included: the kernel's file store never takes them
        await using var own = BizFactory.With(services => services.AddScoped(_ => new KernelFileOptions
        {
            Extensions = ["txt", "html", "htm", "svg", "js", "exe"],
        }));
        var company = await own.CreateCompanyAsync("Dokumente Skript");
        var client = own.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Write));
        foreach (var name in new[] { "seite.html", "bild.svg", "skript.js", "programm.exe", "ohne-endung", "getarnt.txt" })
        {
            using var response = await client.PostAsync(new Uri(Api, UriKind.Relative), Form(name, "<script>alert(1)</script>"));
            Assert.True(response.StatusCode == HttpStatusCode.UnprocessableEntity, $"{name}: {(int)response.StatusCode}");
            var problem = await ProblemAsync(response);
            Assert.Equal("file", problem.GetProperty("field").GetString());
            Assert.Contains(problem.GetProperty("code").GetString(), new[] { "type_not_allowed", "type_mismatch" });
        }

        using (var empty = await client.PostAsync(new Uri(Api, UriKind.Relative), new MultipartFormDataContent { { new StringContent("Leer"), "title" } }))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, empty.StatusCode);
            var problem = await ProblemAsync(empty);
            Assert.Equal(("empty", "file"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        Assert.Equal(0, (await client.GetJsonAsync<JsonElement>(Api)).GetProperty("total").GetInt32());
    }

    [DatabaseFact]
    public async Task Reading_is_not_uploading()
    {
        var company = await app.CreateCompanyAsync("Dokumente lesen");
        var reader = app.ClientAs(Person(company.Id, DocumentsModule.Read));
        using (var list = await reader.GetAsync(new Uri(Api, UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        }

        using (var upload = await reader.PostAsync(new Uri(Api, UriKind.Relative), Form("a.txt", "x")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
            Assert.Equal("forbidden", (await ProblemAsync(upload)).GetProperty("code").GetString());
        }

        await reader.AssertPageAsync("/documents");
        using (var page = await reader.GetAsync(new Uri("/documents/Upload", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        // without any right of the module the list is closed as well
        using var nobody = await app.ClientAs(Person(company.Id)).GetAsync(new Uri(Api, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, nobody.StatusCode);
    }

    [DatabaseFact]
    public async Task Deleting_needs_its_own_right_and_keeps_the_files()
    {
        var company = await app.CreateCompanyAsync("Dokumente l\u00f6schen");
        var writer = app.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Write));
        var document = await writer.UploadAsync("Mietvertrag.txt", "Miete");
        var id = document.GetProperty("id").GetGuid();
        var revision = document.GetProperty("revision").GetInt64();

        using (var refused = await writer.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { revision }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var deleter = app.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Delete));
        using (var deleted = await deleter.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { revision }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        using (var gone = await deleter.GetAsync(new Uri($"{Api}/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        using (var page = await deleter.GetAsync(new Uri($"/documents/Details?id={id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        // the file of the version stays in the store: the soft-deleted rows still name it
        var kept = await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var files = await StoredFilesAsync(sp);
            var file = Assert.Single(files);
            var content = await sp.GetRequiredService<IFiles>().OpenAsync(file.Id);
            Assert.NotNull(content);
            await using var stream = content.Content;
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        });
        Assert.Equal("Miete", kept);
        Assert.Equal("documents.document.deleted", (await EventsAsync(app, company.Id, id)).Last().Type);
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_a_document_or_its_file()
    {
        var mine = await app.CreateCompanyAsync("Dokumente eigen");
        var other = await app.CreateCompanyAsync("Dokumente fremd");
        var owner = app.ClientAs(TestActors.Admin(mine.Id));
        var id = (await owner.UploadAsync("Geheimvertrag.txt", "Nur f\u00fcr uns", ("tags", "Geheim"))).GetProperty("id").GetGuid();

        var stranger = app.ClientAs(TestActors.Admin(other.Id));
        foreach (var url in new[] { $"{Api}/{id}", $"{Api}/{id}/versions", $"{Api}/{id}/content", $"{Api}/{id}/content?version=1", $"/documents/Details?id={id}", $"/documents/Details?id={id}&handler=Download", $"/documents/Edit?id={id}" })
        {
            using var response = await stranger.GetAsync(new Uri(url, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{url} answered {(int)response.StatusCode}");
        }

        using (var version = await stranger.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("x.txt", "fremd")))
        {
            Assert.Equal(HttpStatusCode.NotFound, version.StatusCode);
        }

        Assert.Equal(0, (await stranger.GetJsonAsync<JsonElement>(Api)).GetProperty("total").GetInt32());
        var found = await app.AsAsync(TestActors.Admin(other.Id), sp => sp.GetRequiredService<ISearch>().SearchAsync("Geheim"));
        Assert.DoesNotContain(found.Groups, g => g.Type == DocumentsModule.DocumentType);

        // the file itself is out of reach of the other company's file store as well
        var fileId = await app.AsAsync(TestActors.Admin(mine.Id), async sp => Assert.Single(await StoredFilesAsync(sp)).Id);
        Assert.Null(await app.AsAsync(TestActors.Admin(other.Id), sp => sp.GetRequiredService<IFiles>().OpenAsync(fileId)));
    }

    [DatabaseFact]
    public async Task Switched_off_the_module_answers_404_module_off_and_on_again_everything_is_back()
    {
        var company = await app.CreateCompanyAsync("Dokumente schalten");
        var admin = app.ClientAs(TestActors.Admin(company.Id));
        var id = (await admin.UploadAsync("Zertifikat.txt", "CE")).GetProperty("id").GetGuid();

        // no module requires it: it can be switched off
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Documents));
        using (var api = await admin.GetAsync(new Uri($"{Api}/{id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
            var problem = await ProblemAsync(api);
            Assert.Equal(("module_off", "documents"), (problem.GetProperty("code").GetString(), problem.GetProperty("module").GetString()));
        }

        foreach (var url in new[] { "/documents", "/documents/Upload", $"/documents/Details?id={id}", $"/documents/Details?id={id}&handler=Download" })
        {
            using var page = await admin.GetAsync(new Uri(url, UriKind.Relative));
            Assert.True(page.StatusCode == HttpStatusCode.NotFound, $"{url} answered {(int)page.StatusCode}");
        }

        var off = await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ISearch>().SearchAsync("Zertifikat"));
        Assert.DoesNotContain(off.Groups, g => g.Type == DocumentsModule.DocumentType);

        // on again: the document and its file are back
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Documents, withRequirements: false));
        Assert.Equal("Zertifikat", (await admin.GetJsonAsync<JsonElement>($"{Api}/{id}")).GetProperty("title").GetString());
        Assert.Equal("CE", await admin.GetStringAsync(new Uri($"{Api}/{id}/content", UriKind.Relative)));
        await admin.AssertPageAsync($"/documents/Details?id={id}", "Zertifikat");
    }

    [DatabaseFact]
    public async Task Search_changes_and_the_tile_find_a_new_document_and_every_change_has_one_event_without_content()
    {
        var company = await app.CreateCompanyAsync("Dokumente finden");
        var actor = TestActors.Admin(company.Id);
        var client = app.ClientAs(actor);
        var start = await app.AsAsync(actor, sp => sp.GetRequiredService<IChangeFeed>().ReadAsync(null));

        var document = await client.UploadAsync("Wartungsvertrag Kompressor.txt", "Inhalt bleibt geheim", ("tags", "Wartung"), ("description", "J\u00e4hrliche Wartung"));
        var id = document.GetProperty("id").GetGuid();

        // the search over every module, by title, file name, description and tag
        foreach (var text in new[] { "Kompressor", "Wartungsvertrag", "J\u00e4hrliche", "Wartung" })
        {
            var found = await app.AsAsync(actor, sp => sp.GetRequiredService<ISearch>().SearchAsync(text));
            var group = Assert.Single(found.Groups, g => g.Type == DocumentsModule.DocumentType);
            Assert.Contains(group.Items, i => i.Record.Id == id);
        }

        // GET changes: the document as GET answers it
        var changes = await app.AsAsync(actor, sp => sp.GetRequiredService<IChangeFeed>().ReadAsync(start.Cursor));
        var change = Assert.Single(changes.Changes, c => c.Type == DocumentsModule.DocumentType && c.Id == id);
        Assert.Equal("documents", change.Module);
        Assert.Equal("Wartungsvertrag Kompressor", change.Record?.GetProperty("title").GetString());
        Assert.Equal(1, change.Record?.GetProperty("versions").GetArrayLength());
        Assert.DoesNotContain(changes.Changes, c => c.Type == "documents.documentVersion");

        // the tile on "Heute": one document, its size, new in 30 days
        var home = await app.AsAsync(actor, sp => sp.GetRequiredService<IHome>().LoadAsync(HomePeriod.Month));
        var tile = Assert.Single(home.Tiles, t => t.Id == "documents.overview");
        Assert.Equal(1m, tile.Kpi?.RawValue);
        Assert.Contains("20", tile.Kpi?.Note, StringComparison.Ordinal);
        Assert.Contains("1 neu in 30 Tagen", tile.Kpi?.Note, StringComparison.Ordinal);

        // change, version, delete: one event each, never the content or where the file lies
        var revision = document.GetProperty("revision").GetInt64();
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = "Wartungsvertrag", kind = "contract", revision }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            revision = (await put.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
        }

        using (var version = await client.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("Wartung 2.txt", "Neuer Inhalt")))
        {
            revision = (await version.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();
        }

        using (var delete = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { revision }))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        var events = await EventsAsync(app, company.Id, id);
        Assert.Equal(
            ["documents.document.created", "documents.document.changed", "documents.version.added", "documents.document.deleted"],
            events.Select(e => e.Type));
        foreach (var (_, payload) in events)
        {
            Assert.Equal(["contentType", "fileName", "id", "kind", "size", "title", "version"], payload.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.DoesNotContain("geheim", payload.GetRawText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Neuer Inhalt", payload.GetRawText(), StringComparison.Ordinal);
        }

        Assert.Equal(("Wartung 2.txt", 2), (events[2].Payload.GetProperty("fileName").GetString(), events[2].Payload.GetProperty("version").GetInt32()));
    }
}
