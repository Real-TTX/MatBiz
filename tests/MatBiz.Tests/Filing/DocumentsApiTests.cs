using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Fields;
using MatBiz.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Filing.DocumentsKit;

namespace MatBiz.Tests.Filing;

/// <summary>Every endpoint of <c>/api/apps/v1/documents</c> by the rules of every module (K-16): list, read, create with a client's id, change and delete with the revision.</summary>
[Collection(AppCollection.Name)]
public sealed class DocumentsApiTests(BizFactory app)
{
    [DatabaseFact]
    public async Task The_list_searches_filters_and_sorts()
    {
        var company = await app.CreateCompanyAsync("Dokumente Liste");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        await client.UploadAsync("Mietvertrag Halle.txt", "Halle", ("kind", "contract"), ("tags", "Miete, Lager"));
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await client.UploadAsync("Pruefbericht.txt", "Bericht gross genug", ("kind", "certificate"), ("tags", "Lager"), ("description", "Elektropr\u00fcfung"));
        app.Clock.Advance(TimeSpan.FromMinutes(1));
        await client.UploadAsync("Brief.txt", "Bf");

        var all = await client.GetJsonAsync<JsonElement>(Api);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal(["Brief", "Pruefbericht", "Mietvertrag Halle"], Titles(all));
        Assert.Equal("Sonstiges", all.GetProperty("items")[0].GetProperty("kindLabel").GetString());

        Assert.Equal(["Mietvertrag Halle"], Titles(await client.GetJsonAsync<JsonElement>(Api + "?kind=contract")));
        Assert.Equal(["Pruefbericht", "Mietvertrag Halle"], Titles(await client.GetJsonAsync<JsonElement>(Api + "?tag=Lager")));
        Assert.Equal(["Mietvertrag Halle"], Titles(await client.GetJsonAsync<JsonElement>(Api + "?q=miete")));
        Assert.Equal(["Pruefbericht"], Titles(await client.GetJsonAsync<JsonElement>(Api + "?q=elektro")));
        Assert.Equal(["Pruefbericht", "Mietvertrag Halle", "Brief"], Titles(await client.GetJsonAsync<JsonElement>(Api + "?sort=size&dir=desc")));
        var page = await client.GetJsonAsync<JsonElement>(Api + "?sort=title&dir=asc&page=2&pageSize=1");
        Assert.Equal(["Mietvertrag Halle"], Titles(page));
        Assert.Equal((3, 1), (page.GetProperty("matching").GetInt32(), page.GetProperty("pageSize").GetInt32()));

        // a filter value the list does not offer is dropped
        Assert.Equal(3, (await client.GetJsonAsync<JsonElement>(Api + "?kind=nothing")).GetProperty("matching").GetInt32());
    }

    [DatabaseFact]
    public async Task Creating_again_with_the_same_id_answers_the_document_and_stores_nothing_twice()
    {
        var company = await app.CreateCompanyAsync("Dokumente Id");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var id = Guid.CreateVersion7();

        using (var first = await client.PostAsync(new Uri(Api, UriKind.Relative), Form("Angebot.txt", "Angebot", ("id", id.ToString()), ("kind", "offer"), ("comment", "erste Fassung"))))
        {
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            Assert.EndsWith($"documents/{id}", first.Headers.Location?.ToString(), StringComparison.Ordinal);
            var created = await first.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(id, created.GetProperty("id").GetGuid());
            Assert.Equal("erste Fassung", created.GetProperty("versions")[0].GetProperty("comment").GetString());
        }

        using (var again = await client.PostAsync(new Uri(Api, UriKind.Relative), Form("Angebot.txt", "Angebot anders", ("id", id.ToString()))))
        {
            Assert.Equal(HttpStatusCode.OK, again.StatusCode);
            var same = await again.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((id, 1), (same.GetProperty("id").GetGuid(), same.GetProperty("currentVersion").GetInt32()));
        }

        Assert.Single(await app.AsAsync(TestActors.Admin(company.Id), StoredFilesAsync));
        Assert.Equal(1, (await client.GetJsonAsync<JsonElement>(Api)).GetProperty("total").GetInt32());
    }

    [DatabaseFact]
    public async Task Changing_and_deleting_with_an_old_revision_is_a_conflict_with_the_current_state()
    {
        var company = await app.CreateCompanyAsync("Dokumente Konflikt");
        var client = app.ClientAs(TestActors.Admin(company.Id));
        var document = await client.UploadAsync("Vertrag.txt", "Vertrag", ("kind", "contract"));
        var id = document.GetProperty("id").GetGuid();
        var old = document.GetProperty("revision").GetInt64();

        JsonElement changed;
        using (var put = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new
        {
            title = "Rahmenvertrag",
            kind = "contract",
            description = "Gilt ab Januar",
            tags = new[] { "Rahmen", " ", "rahmen" },
            revision = old,
        }))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            changed = await put.Content.ReadFromJsonAsync<JsonElement>();
        }

        Assert.Equal(("Rahmenvertrag", "Gilt ab Januar"), (changed.GetProperty("title").GetString(), changed.GetProperty("description").GetString()));
        Assert.Equal(["Rahmen"], changed.GetProperty("tags").EnumerateArray().Select(t => t.GetString()));
        Assert.True(changed.GetProperty("revision").GetInt64() > old);

        using (var stale = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = "Alt", revision = old }))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var problem = await ProblemAsync(stale);
            Assert.Equal("conflict", problem.GetProperty("code").GetString());
            Assert.Equal("Rahmenvertrag", problem.GetProperty("current").GetProperty("title").GetString());
            Assert.Equal(changed.GetProperty("revision").GetInt64(), problem.GetProperty("currentRevision").GetInt64());
        }

        using (var staleDelete = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { revision = old }))
        {
            Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        }

        // the rules of a change: a title, a known kind
        using (var noTitle = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = " ", revision = changed.GetProperty("revision").GetInt64() }))
        {
            var problem = await ProblemAsync(noTitle);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "required", "Title"), (noTitle.StatusCode, problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var unknownKind = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = "X", kind = "nothing", revision = changed.GetProperty("revision").GetInt64() }))
        {
            var problem = await ProblemAsync(unknownKind);
            Assert.Equal(("invalid", "Kind"), (problem.GetProperty("code").GetString(), problem.GetProperty("field").GetString()));
        }

        using (var deleted = await client.SendJsonAsync(HttpMethod.Delete, $"{Api}/{id}", new { revision = changed.GetProperty("revision").GetInt64() }))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        foreach (var url in new[] { $"{Api}/{id}", $"{Api}/{id}/versions", $"{Api}/{id}/content" })
        {
            using var gone = await client.GetAsync(new Uri(url, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
            Assert.Equal("not_found", (await ProblemAsync(gone)).GetProperty("code").GetString());
        }

        using (var missing = await client.PostAsync(new Uri($"{Api}/{id}/versions", UriKind.Relative), Form("Neu.txt", "neu")))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task Custom_fields_of_a_document_are_checked_and_given_out()
    {
        var company = await app.CreateCompanyAsync("Dokumente Felder");
        var admin = TestActors.Admin(company.Id);
        var client = app.ClientAs(admin);
        await app.AsAsync(admin, sp => sp.GetRequiredService<CustomFieldService>()
            .SaveAsync(new CustomFieldInput
            {
                RecordType = DocumentsModule.DocumentType,
                Key = "valid_until",
                Label = "G\u00fcltig bis",
                Type = CustomFieldType.Date,
            }));

        var document = await client.UploadAsync("Zertifikat.txt", "CE");
        var id = document.GetProperty("id").GetGuid();
        var revision = document.GetProperty("revision").GetInt64();

        using (var wrong = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = "Zertifikat", customFields = new { valid_until = "kein Datum" }, revision }))
        {
            var problem = await ProblemAsync(wrong);
            Assert.Equal((HttpStatusCode.UnprocessableEntity, "cf.valid_until"), (wrong.StatusCode, problem.GetProperty("field").GetString()));
        }

        using var right = await client.SendJsonAsync(HttpMethod.Put, $"{Api}/{id}", new { title = "Zertifikat", customFields = new { valid_until = "2027-03-31" }, revision });
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        var read = await client.GetJsonAsync<JsonElement>($"{Api}/{id}");
        Assert.Equal("2027-03-31", read.GetProperty("customFields").GetProperty("valid_until").GetString());
        Assert.Contains("31.03.2027", await client.AssertPageAsync($"/documents/Details?id={id}"), StringComparison.Ordinal);
    }

    private static List<string?> Titles(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString())];
}
