using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Files;

/// <summary>Attachments against PostgreSQL through a test owner of <see cref="IAttachmentAccess"/>: services, pages and API.</summary>
public sealed class AttachmentTests(FilesFactory app) : IClassFixture<FilesFactory>
{
    private static readonly byte[] Pdf = "%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF\n"u8.ToArray();

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    [DatabaseFact]
    public async Task A_file_is_attached_listed_downloaded_and_removed_and_the_file_stays()
    {
        var company = FilesFactory.NewCompany();
        var actor = TestActors.Person(company);
        var thing = FilesFactory.NewThing(company);

        // attach
        var added = await app.AsAsync(actor, sp => Attachments(sp).AddAsync(thing, Upload(@"C:\Scans\Lieferschein 17.pdf", Pdf), "  vom Lager  "));
        Assert.Equal(("Lieferschein 17.pdf", "application/pdf", (long)Pdf.Length), (added.File.FileName, added.File.ContentType, added.File.Size));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), added.File.Sha256);
        Assert.Equal(("vom Lager", 1, "Test Person"), (added.Note, added.SortOrder, added.File.CreatedBy));
        Assert.Equal(BizFactory.Start, added.File.CreatedAt);
        var second = await app.AsAsync(actor, sp => Attachments(sp).AddAsync(thing, Upload("bild.png", Png), null));
        Assert.Equal(2, second.SortOrder);

        // list and count
        var list = await app.AsAsync(actor, sp => Attachments(sp).ListAsync(thing));
        Assert.Equal([added.Id, second.Id], list.Select(a => a.Id));
        Assert.Equal(2, await app.AsAsync(actor, sp => Attachments(sp).CountAsync(thing)));

        // download through the service and the page
        var content = await app.AsAsync(actor, async sp =>
        {
            var file = await Attachments(sp).OpenFileAsync(added.File.Id);
            await using var stream = file.Content;
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            return copy.ToArray();
        });
        Assert.Equal(Pdf, content);
        using (var page = await app.ClientAs(actor).GetAsync(new Uri($"/Files/{added.File.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal(Pdf, await page.Content.ReadAsByteArrayAsync());
        }

        // the events name the attachment, the record, the name and the size, never where the file lies
        var events = await EventsAsync(company);
        Assert.Equal([AttachmentEvents.Added, AttachmentEvents.Added], events.Select(e => e.Type));
        var payload = JsonDocument.Parse(events[0].Payload).RootElement;
        Assert.Equal(added.Id, payload.GetProperty("attachment").GetGuid());
        Assert.Equal(thing.Id, payload.GetProperty("record").GetProperty("id").GetGuid());
        Assert.Equal("Lieferschein 17.pdf", payload.GetProperty("fileName").GetString());
        Assert.DoesNotContain("local:", events[0].Payload, StringComparison.Ordinal);

        // the attachment shows in the history of the record
        var history = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<Kernel.Audit.AuditTrail>().HistoryAsync(thing));
        Assert.Contains(history.Items, e => e.Record?.Type == "kernel.attachment" && e.Action == "created");

        // remove: gone for everybody, the row is deleted softly, the file stays in the store
        await app.AsAsync(actor, sp => Attachments(sp).RemoveAsync(added.Id));
        Assert.Equal([second.Id], (await app.AsAsync(actor, sp => Attachments(sp).ListAsync(thing))).Select(a => a.Id));
        await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp => Attachments(sp).OpenFileAsync(added.File.Id)));
        Assert.Equal([AttachmentEvents.Added, AttachmentEvents.Added, AttachmentEvents.Removed], (await EventsAsync(company)).Select(e => e.Type));
        var (state, key) = await app.AsAsync(TestActors.System(company), async sp =>
        {
            var row = await sp.GetRequiredService<KernelDbContext>().Set<Attachment>().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter])
                .Include(a => a.StoredFile).AsNoTracking().SingleAsync(a => a.AppId == added.Id);
            return (row.UpdateState, row.StoredFile.StorageKey);
        });
        Assert.Equal(UpdateState.Deleted, state);
        Assert.True(await app.AsAsync(actor, sp => sp.GetServices<IFileStore>().Single().ExistsAsync(key)));
        Assert.NotNull(await app.AsAsync(actor, sp => sp.GetRequiredService<IFiles>().FindAsync(added.File.Id)));
    }

    [DatabaseFact]
    public async Task Without_an_owner_of_the_record_type_nothing_is_readable()
    {
        var company = FilesFactory.NewCompany();
        var admin = TestActors.Admin(company);
        var unowned = new RecordRef("nobody.thing", Guid.CreateVersion7());

        Assert.Equal(AttachmentRights.None, await app.AsAsync(admin, sp => Attachments(sp).RightsAsync(unowned)));
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(admin, sp => Attachments(sp).ListAsync(unowned)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(admin, sp => Attachments(sp).CountAsync(unowned)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(admin, sp => Attachments(sp).AddAsync(unowned, Upload("a.pdf", Pdf), null)))).Code);

        // the page and the API say the same
        var client = app.ClientAs(admin);
        using (var page = await client.GetAsync(new Uri($"/Files/Attachments?recordType=nobody.thing&recordId={unowned.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        }

        using (var api = await client.GetAsync(new Uri($"/api/apps/v1/attachments?recordType=nobody.thing&recordId={unowned.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, api.StatusCode);
            Assert.Equal("forbidden", (await api.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        // a person who may read but not write sees the list without the forms
        var person = TestActors.Person(company);
        var readOnly = FilesFactory.NewThing(company, read: true, write: false);
        await app.AsAsync(admin, sp => Attachments(sp).AddAsync(readOnly, Upload("a.pdf", Pdf), null));
        Assert.Single(await app.AsAsync(person, sp => Attachments(sp).ListAsync(readOnly)));
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(person, sp => Attachments(sp).AddAsync(readOnly, Upload("b.pdf", Pdf), null)))).Code);
        var html = await app.ClientAs(person).AssertPageAsync($"/Files/Attachments?recordType={FilesFactory.ThingType}&recordId={readOnly.Id}");
        Assert.Contains("a.pdf", html, StringComparison.Ordinal);
        Assert.DoesNotContain("enctype=\"multipart/form-data\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=Remove", html, StringComparison.Ordinal);

        // a record the owner does not know (or of another company) is closed as well
        var hidden = FilesFactory.NewThing(company, read: false);
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(person, sp => Attachments(sp).ListAsync(hidden)))).Code);
    }

    [DatabaseFact]
    public async Task Another_company_never_sees_the_file()
    {
        var a = FilesFactory.NewCompany();
        var b = FilesFactory.NewCompany();
        var thing = FilesFactory.NewThing(a);
        var added = await app.AsAsync(TestActors.Person(a), sp => Attachments(sp).AddAsync(thing, Upload("geheim.pdf", Pdf), null));
        var other = TestActors.Admin(b);

        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(other, sp => Attachments(sp).OpenFileAsync(added.File.Id)))).Code);
        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(other, sp => Attachments(sp).FileAsync(added.File.Id)))).Code);
        Assert.Equal("not_found", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(other, sp => Attachments(sp).RemoveAsync(added.Id)))).Code);
        Assert.Null(await app.AsAsync(other, sp => sp.GetRequiredService<IFiles>().FindAsync(added.File.Id)));
        Assert.Null(await app.AsAsync(other, sp => sp.GetRequiredService<IFiles>().OpenAsync(added.File.Id)));
        Assert.Equal("forbidden", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(other, sp => Attachments(sp).ListAsync(thing)))).Code);

        var client = app.ClientAs(other);
        using (var page = await client.GetAsync(new Uri($"/Files/{added.File.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        using (var api = await client.GetAsync(new Uri($"/api/apps/v1/files/{added.File.Id}/content", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        }

        // without any company nothing at all
        Assert.Equal("no_company", (await Assert.ThrowsAsync<BizException>(() => app.AsAsync(TestActors.Administrator(), sp => Attachments(sp).OpenFileAsync(added.File.Id)))).Code);
    }

    [DatabaseFact]
    public async Task Refused_files_are_named_at_the_field_and_leave_nothing_behind()
    {
        var company = FilesFactory.NewCompany();
        var actor = TestActors.Person(company);
        var thing = FilesFactory.NewThing(company);

        async Task<BizException> Refused(string name, byte[] bytes, string? note = null) =>
            await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp => Attachments(sp).AddAsync(thing, Upload(name, bytes), note)));

        Assert.Equal(("type_mismatch", "file"), Pair(await Refused("rechnung.pdf", Png)));
        Assert.Equal(("type_not_allowed", "file"), Pair(await Refused("setup.exe", [0x4D, 0x5A, 0x90, 0])));
        Assert.Equal(("type_not_allowed", "file"), Pair(await Refused("bild.svg", "<svg/>"u8.ToArray())));
        Assert.Equal(("type_not_allowed", "file"), Pair(await Refused("alt.doc", [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1])));
        Assert.Equal(("empty", "file"), Pair(await Refused("leer.pdf", [])));
        Assert.Equal(("too_large", "file"), Pair(await Refused("gross.pdf", Big())));
        Assert.Equal(("too_long", "note"), Pair(await Refused("a.pdf", Pdf, new string('n', 301))));

        // a stream longer than it said is cut off by the store, not trusted
        var liar = await Assert.ThrowsAsync<BizException>(() => app.AsAsync(actor, sp =>
            Attachments(sp).AddAsync(thing, new FileUpload("a.pdf", 10, new MemoryStream(Big())), null)));
        Assert.Equal("too_large", liar.Code);

        Assert.Empty(await app.AsAsync(actor, sp => Attachments(sp).ListAsync(thing)));
        Assert.DoesNotContain(app.DataFiles(), f => f.StartsWith($"files/{company}/", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task A_file_too_large_is_named_at_the_field_of_the_page_and_answers_413_in_the_api()
    {
        var company = FilesFactory.NewCompany();
        var thing = FilesFactory.NewThing(company);
        var client = app.ClientAs(TestActors.Person(company));
        var url = $"/Files/Attachments?recordType={FilesFactory.ThingType}&recordId={thing.Id}&returnUrl=%2Fsample";

        using (var page = await PostFileAsync(client, url, "gross.pdf", Big()))
        {
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            var html = System.Net.WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
            Assert.Contains("Die Datei ist zu gro\u00df (h\u00f6chstens 1 MB).", html, StringComparison.Ordinal);
            Assert.Contains("aria-invalid=\"true\"", html, StringComparison.Ordinal);
        }

        using (var api = await PostApiFileAsync(client, thing, "gross.pdf", Big()))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, api.StatusCode);
            var problem = await api.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("too_large", "file"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        Assert.DoesNotContain(app.DataFiles(), f => f.EndsWith(".part", StringComparison.Ordinal));
        Assert.DoesNotContain(app.DataFiles(), f => f.StartsWith($"files/{company}/", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task The_download_is_always_an_attachment_with_nosniff_and_a_clean_name()
    {
        var company = FilesFactory.NewCompany();
        var actor = TestActors.Person(company);
        var thing = FilesFactory.NewThing(company);
        var added = await app.AsAsync(actor, sp => Attachments(sp).AddAsync(thing, Upload("../../Notiz \"neu\".txt", "Hallo"u8.ToArray()), null));
        Assert.Equal("Notiz neu.txt", added.File.FileName);
        var client = app.ClientAs(actor);

        foreach (var url in new[] { $"/Files/{added.File.Id}", $"/api/apps/v1/files/{added.File.Id}/content" })
        {
            using var answer = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal("attachment", answer.Content.Headers.ContentDisposition?.DispositionType);
            Assert.Equal("Notiz neu.txt", answer.Content.Headers.ContentDisposition?.FileNameStar);
            Assert.Equal("nosniff", answer.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("text/plain", answer.Content.Headers.ContentType?.MediaType);
            Assert.Equal("Hallo", await answer.Content.ReadAsStringAsync());
        }

        var dto = await client.GetJsonAsync<FileDto>($"/api/apps/v1/files/{added.File.Id}");
        Assert.Equal((added.File.Id, "Notiz neu.txt", 5L), (dto.Id, dto.FileName, dto.Size));
    }

    [DatabaseFact]
    public async Task The_pages_and_the_api_add_and_remove_and_go_back_only_to_local_addresses()
    {
        var company = FilesFactory.NewCompany();
        var thing = FilesFactory.NewThing(company);
        var client = app.ClientAs(TestActors.Person(company));
        var url = $"/Files/Attachments?recordType={FilesFactory.ThingType}&recordId={thing.Id}&returnUrl=%2Fsample";

        // the page draws the partial: an empty list and the upload
        var empty = await client.AssertPageAsync(url, "Anh\u00e4nge");
        Assert.Contains("Noch keine Anh\u00e4nge.", empty, StringComparison.Ordinal);
        Assert.Contains("enctype=\"multipart/form-data\"", empty, StringComparison.Ordinal);
        Assert.Contains("type=\"file\"", empty, StringComparison.Ordinal);
        Assert.Contains("class=\"mat-upload\" data-upload", empty, StringComparison.Ordinal);
        Assert.Contains("data-max-size=\"1 MB\"", empty, StringComparison.Ordinal);
        Assert.Contains("accept=\".pdf,", empty, StringComparison.Ordinal);

        // add through the page: back to the local address
        using (var added = await PostFileAsync(client, url, "angebot.pdf", Pdf, "Entwurf"))
        {
            Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
            Assert.Equal("/sample", added.Headers.Location?.OriginalString);
        }

        // the list: every cell with its label for the card on a phone, the download, the remove with a question
        var html = await client.AssertPageAsync(url);
        Assert.Contains("angebot.pdf", html, StringComparison.Ordinal);
        Assert.Contains("Entwurf", html, StringComparison.Ordinal);
        Assert.Contains("Test Person", html, StringComparison.Ordinal);
        foreach (var label in new[] { "Name", "Gr\u00f6\u00dfe", "Datum", "Person", "Aktionen" })
        {
            Assert.Contains($"data-label=\"{label}\"", html, StringComparison.Ordinal);
        }

        var cells = System.Text.RegularExpressions.Regex.Matches(html, "<td(?<attrs>[^>]*)>").Select(m => m.Groups["attrs"].Value).ToList();
        Assert.NotEmpty(cells);
        Assert.All(cells, attrs => Assert.Contains("data-label=", attrs, StringComparison.Ordinal));
        Assert.Contains("data-confirm=\"Den Anhang angebot.pdf entfernen?", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"angebot.pdf entfernen\"", html, StringComparison.Ordinal);

        // remove through the page; a foreign return address becomes the start page
        var list = await app.AsAsync(TestActors.Person(company), sp => Attachments(sp).ListAsync(thing));
        using (var removed = await client.PostFormAsync(url, new Dictionary<string, string>
               {
                   ["Id"] = list.Single().Id.ToString(),
                   ["RecordType"] = FilesFactory.ThingType,
                   ["RecordId"] = thing.Id.ToString(),
                   ["ReturnUrl"] = "https://example.com/phish",
               }, "/Files/Attachments?handler=Remove"))
        {
            Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
            Assert.Equal("/", removed.Headers.Location?.OriginalString);
        }

        Assert.Empty(await app.AsAsync(TestActors.Person(company), sp => Attachments(sp).ListAsync(thing)));

        // the api: add, list, remove
        AttachmentDto created;
        using (var post = await PostApiFileAsync(client, thing, "liste.csv", "a;b\n1;2\n"u8.ToArray(), "Preise"))
        {
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            created = (await post.Content.ReadFromJsonAsync<AttachmentDto>(PageKit.Json))!;
        }

        Assert.Equal(("liste.csv", "text/csv", "Preise"), (created.File.FileName, created.File.ContentType, created.Note));
        var listed = await client.GetJsonAsync<List<AttachmentDto>>($"/api/apps/v1/attachments?recordType={FilesFactory.ThingType}&recordId={thing.Id}");
        Assert.Equal([created.Id], listed.Select(a => a.Id));
        using (var delete = await client.DeleteAsync(new Uri($"/api/apps/v1/attachments/{created.Id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }

        Assert.Empty(await client.GetJsonAsync<List<AttachmentDto>>($"/api/apps/v1/attachments?recordType={FilesFactory.ThingType}&recordId={thing.Id}"));
    }

    [DatabaseFact]
    public async Task Every_file_of_this_package_lies_below_the_files_folder_of_the_data_folder()
    {
        var before = app.DataFiles();
        var company = FilesFactory.NewCompany();
        var actor = TestActors.Person(company);
        var thing = FilesFactory.NewThing(company);
        var client = app.ClientAs(actor);

        // every way in: the services, the page, the API, refused and removed uploads
        var added = await app.AsAsync(actor, sp => Attachments(sp).AddAsync(thing, Upload("a.pdf", Pdf), null));
        await app.AsAsync(actor, sp => sp.GetRequiredService<IFiles>().SaveAsync(Upload("b.png", Png), "image"));
        (await PostFileAsync(client, $"/Files/Attachments?recordType={FilesFactory.ThingType}&recordId={thing.Id}", "c.pdf", Pdf)).Dispose();
        (await PostApiFileAsync(client, thing, "d.pdf", Pdf)).Dispose();
        (await PostApiFileAsync(client, thing, "e.pdf", Big())).Dispose();
        await app.AsAsync(actor, sp => Attachments(sp).RemoveAsync(added.Id));

        var written = app.DataFiles().Except(before).ToList();
        Assert.Equal(4, written.Count);
        Assert.All(written, f => Assert.Matches($"^files/{company}/2026/[0-9a-f]{{32}}$", f));
    }

    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<IAttachments>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        FilesApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "DELETE /api/apps/v1/attachments/{id:guid}",
                "GET /api/apps/v1/attachments",
                "GET /api/apps/v1/files/{id:guid}",
                "GET /api/apps/v1/files/{id:guid}/content",
                "POST /api/apps/v1/attachments",
            ],
            routes);
    }

    private static IAttachments Attachments(IServiceProvider sp) => sp.GetRequiredService<IAttachments>();

    private static FileUpload Upload(string name, byte[] bytes) => new(name, bytes.Length, new MemoryStream(bytes));

    private static byte[] Big()
    {
        var bytes = new byte[(FilesFactory.MaxSizeMb * 1024 * 1024) + 1];
        "%PDF-1.7\n"u8.CopyTo(bytes);
        return bytes;
    }

    private static (string, string?) Pair(BizException ex) => (ex.Code, ex.Field);

    private Task<List<OutboxMessage>> EventsAsync(long company) =>
        app.AsAsync(TestActors.System(company), sp =>
            sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
                .Where(m => m.CompanyId == company && m.Type.StartsWith("kernel.attachment.")).OrderBy(m => m.Id).ToListAsync());

    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string url, string fileName, byte[] bytes, string? note = null)
    {
        var token = await client.TokenAsync(url);
        using var content = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
        };
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", fileName);
        if (note is not null)
        {
            content.Add(new StringContent(note), "note");
        }

        return await client.PostAsync(new Uri(url, UriKind.Relative), content);
    }

    private static async Task<HttpResponseMessage> PostApiFileAsync(HttpClient client, RecordRef record, string fileName, byte[] bytes, string? note = null)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        content.Add(file, "file", fileName);
        if (note is not null)
        {
            content.Add(new StringContent(note), "note");
        }

        return await client.PostAsync(new Uri($"/api/apps/v1/attachments?recordType={record.Type}&recordId={record.Id}", UriKind.Relative), content);
    }
}
