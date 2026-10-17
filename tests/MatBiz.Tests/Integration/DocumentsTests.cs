using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Modules.Documents;

namespace MatBiz.Tests.Integration;

/// <summary>The document module against a real PostgreSQL and the data folder of the test: upload, versions, download, kinds of file, tenants.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class DocumentsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static MultipartFormDataContent Form(string fileName, string content, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html"); // what the client claims does not count
        form.Add(file, "file", fileName);
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return form;
    }

    [DatabaseFact]
    public async Task A_document_is_uploaded_versioned_and_downloaded()
    {
        var tenant = await app.CreateTenantAsync("Dokumente A");
        var key = await app.CreateKeyAsync(tenant, DocumentsModule.Permissions.Read, DocumentsModule.Permissions.Write);
        var client = app.ApiClient(key);

        var created = await client.PostAsync("/api/v1/documents/documents", Form("Rahmenvertrag 2026.txt", "Version eins", ("kind", "Contract"), ("tags", "Vertrag, 2026")));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var document = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = document.GetProperty("id").GetInt64();
        Assert.Equal("Rahmenvertrag 2026", document.GetProperty("title").GetString());
        Assert.Equal("text/plain", document.GetProperty("contentType").GetString());
        Assert.Equal(1, document.GetProperty("currentVersion").GetInt32());

        var same = await client.PostAsync($"/api/v1/documents/documents/{id}/versions", Form("Rahmenvertrag 2026.txt", "Version eins"));
        Assert.Equal(HttpStatusCode.BadRequest, same.StatusCode);
        var second = await client.PostAsync($"/api/v1/documents/documents/{id}/versions", Form("Rahmenvertrag 2026 v2.txt", "Version zwei", ("comment", "Preise angepasst")));
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        var current = await client.GetAsync($"/api/v1/documents/documents/{id}/content");
        Assert.Equal("Version zwei", await current.Content.ReadAsStringAsync());
        Assert.Equal("attachment", current.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("Version eins", await client.GetStringAsync($"/api/v1/documents/documents/{id}/content?version=1"));

        var versions = await client.GetFromJsonAsync<JsonElement>($"/api/v1/documents/documents/{id}/versions", Json);
        Assert.Equal(2, versions.GetArrayLength());
        Assert.Equal("Preise angepasst", versions[0].GetProperty("comment").GetString());

        var other = await app.CreateTenantAsync("Dokumente B");
        var otherKey = await app.CreateKeyAsync(other, DocumentsModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(otherKey).GetAsync($"/api/v1/documents/documents/{id}/content")).StatusCode);
    }

    [DatabaseFact]
    public async Task Files_a_browser_could_run_are_refused_whatever_the_settings_say()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, DocumentsModule.Permissions.Read, DocumentsModule.Permissions.Write);
        foreach (var name in new[] { "seite.html", "bild.svg", "skript.js", "programm.exe", "ohne-endung" })
        {
            var response = await app.ApiClient(key).PostAsync("/api/v1/documents/documents", Form(name, "<script>alert(1)</script>"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("errors").TryGetProperty("file", out _), name);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await app.ApiClient(key).PostAsync("/api/v1/documents/documents", new MultipartFormDataContent())).StatusCode);
    }

    [DatabaseFact]
    public async Task Reading_is_not_uploading()
    {
        var tenant = await app.EnsureSetupAsync();
        var reader = await app.CreateKeyAsync(tenant, DocumentsModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(reader).GetAsync("/api/v1/documents/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ApiClient(reader).PostAsync("/api/v1/documents/documents", Form("a.txt", "x"))).StatusCode);
    }
}
