using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MatBiz.Documents;
using MatBiz.Tests.Support;
using static MatBiz.Tests.Filing.DocumentsKit;

namespace MatBiz.Tests.Filing;

/// <summary>The pages of the module "Dokumente": upload, the page of a document with its versions, a new version, change, delete.</summary>
[Collection(AppCollection.Name)]
public sealed class DocumentPagesTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_document_goes_through_its_pages_from_upload_to_delete()
    {
        var company = await app.CreateCompanyAsync("Dokumente Seiten");
        var client = app.ClientAs(TestActors.Admin(company.Id));

        // the empty list offers the upload
        var empty = await client.AssertPageAsync("/documents", "Dokumente");
        Assert.Contains("Noch keine Dokumente", empty, StringComparison.Ordinal);
        Assert.Contains("href=\"/documents/Upload\"", empty, StringComparison.Ordinal);
        var form = await client.AssertPageAsync("/documents/Upload", "Dokument hochladen");
        Assert.Contains("enctype=\"multipart/form-data\"", form, StringComparison.Ordinal);
        Assert.Contains("Nachweis", form, StringComparison.Ordinal);

        // a file of a kind that is not allowed comes back at the field
        using (var refused = await PostFileAsync(client, "/documents/Upload", "/documents/Upload", "seite.html", "<html></html>", ("Title", "Seite")))
        {
            Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
            Assert.Contains("is-invalid", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // upload: the page of the document follows
        string details;
        using (var uploaded = await PostFileAsync(client, "/documents/Upload", "/documents/Upload", "Kaufvertrag Lager.txt", "Erste Fassung", ("Kind", "contract"), ("Tags", "Lager, Kauf")))
        {
            Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
            details = uploaded.Headers.Location!.ToString();
            Assert.StartsWith("/documents/Details?id=", details, StringComparison.Ordinal);
        }

        var id = Guid.Parse(details["/documents/Details?id=".Length..]);
        var page = await client.AssertPageAsync(details, "Kaufvertrag Lager");
        Assert.Contains("data-version=\"1\"", page, StringComparison.Ordinal);
        Assert.Contains("Vertrag", page, StringComparison.Ordinal);
        Assert.Contains($"href=\"/documents/Details?id={id}&handler=Download&version=1\"", page, StringComparison.Ordinal);
        Assert.Contains("id=\"history\"", page, StringComparison.Ordinal);

        // every cell of the versions says what it is on a phone
        foreach (var row in page.Split("<tr data-version=", StringSplitOptions.None).Skip(1))
        {
            var cells = row[..row.IndexOf("</tr>", StringComparison.Ordinal)].Split("<td", StringSplitOptions.None).Skip(1).ToList();
            Assert.All(cells, cell => Assert.Contains("data-label=", cell, StringComparison.Ordinal));
        }

        // a new version; the same content again is refused at the field
        var versionUrl = $"/documents/Details?id={id}&handler=Version";
        using (var version = await PostFileAsync(client, details, versionUrl, "Kaufvertrag Lager.txt", "Zweite Fassung", ("Id", id.ToString()), ("Comment", "Preis ge\u00e4ndert")))
        {
            Assert.Equal(HttpStatusCode.Redirect, version.StatusCode);
        }

        using (var same = await PostFileAsync(client, details, versionUrl, "Kopie.txt", "Zweite Fassung", ("Id", id.ToString())))
        {
            Assert.Equal(HttpStatusCode.OK, same.StatusCode);
            Assert.Contains("schon die aktuelle Version", WebUtility.HtmlDecode(await same.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        }

        page = await client.AssertPageAsync(details);
        Assert.Contains("data-version=\"2\"", page, StringComparison.Ordinal);
        Assert.Contains("Preis ge\u00e4ndert", page, StringComparison.Ordinal);

        // change what describes it
        var revision = (await client.GetJsonAsync<JsonElement>($"{Api}/{id}")).GetProperty("revision").GetInt64();
        using (var saved = await client.PostFormAsync($"/documents/Edit?id={id}", new Dictionary<string, string>
        {
            ["Id"] = id.ToString(),
            ["Title"] = "Kaufvertrag Au\u00dfenlager",
            ["Kind"] = "contract",
            ["Tags"] = "Lager",
            ["Description"] = "Unterschrieben",
            ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }))
        {
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        }

        var list = await client.AssertPageAsync("/documents");
        Assert.Contains("Kaufvertrag Au\u00dfenlager", list, StringComparison.Ordinal);

        // an old revision is refused with a message, nothing is saved
        using (var stale = await client.PostFormAsync($"/documents/Edit?id={id}", new Dictionary<string, string>
        {
            ["Id"] = id.ToString(),
            ["Title"] = "Alt",
            ["Revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }))
        {
            Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        }

        // delete after the question
        var current = (await client.GetJsonAsync<JsonElement>($"{Api}/{id}")).GetProperty("revision").GetInt64();
        using (var deleted = await client.PostFormAsync($"/documents/Edit?id={id}", new Dictionary<string, string>
        {
            ["Id"] = id.ToString(),
            ["Revision"] = current.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }, $"/documents/Edit?id={id}&handler=Delete"))
        {
            Assert.Equal(HttpStatusCode.Redirect, deleted.StatusCode);
            Assert.Equal("/documents", deleted.Headers.Location?.ToString());
        }

        Assert.Contains("Noch keine Dokumente", await client.AssertPageAsync("/documents"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Who_may_only_read_sees_no_upload_no_edit_and_no_delete()
    {
        var company = await app.CreateCompanyAsync("Dokumente Leser");
        var id = (await app.ClientAs(TestActors.Admin(company.Id)).UploadAsync("Plan.txt", "Plan")).GetProperty("id").GetGuid();
        var reader = app.ClientAs(Person(company.Id, DocumentsModule.Read));

        var list = await reader.AssertPageAsync("/documents");
        Assert.DoesNotContain("id=\"documents-upload\"", list, StringComparison.Ordinal);
        var page = await reader.AssertPageAsync($"/documents/Details?id={id}");
        Assert.DoesNotContain("id=\"document-version\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"document-edit\"", page, StringComparison.Ordinal);
        using (var edit = await reader.GetAsync(new Uri($"/documents/Edit?id={id}", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
        }

        // a writer edits, but the delete button needs its own right
        var writer = app.ClientAs(Person(company.Id, DocumentsModule.Read, DocumentsModule.Write));
        Assert.DoesNotContain("handler=Delete", await writer.AssertPageAsync($"/documents/Edit?id={id}"), StringComparison.Ordinal);
    }

    /// <summary>Loads <paramref name="pageUrl"/> for its antiforgery value and posts a file with fields as <c>multipart/form-data</c> to <paramref name="postUrl"/>.</summary>
    private static async Task<HttpResponseMessage> PostFileAsync(HttpClient client, string pageUrl, string postUrl, string fileName, string content, params (string Name, string Value)[] fields)
    {
        var token = await client.TokenAsync(pageUrl);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        form.Add(new StringContent(token), "__RequestVerificationToken");
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return await client.PostAsync(new Uri(postUrl, UriKind.Relative), form);
    }
}
