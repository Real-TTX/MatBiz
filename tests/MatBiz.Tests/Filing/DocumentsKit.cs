using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Contracts.Files;
using MatBiz.Documents.Business;
using MatBiz.Documents.Data;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// (the folder is Filing: the namespace MatBiz.Tests.Documents would hide the module's namespace MatBiz.Documents in these tests, and the
// document core of V-04 keeps its tests there)
namespace MatBiz.Tests.Filing;

/// <summary>What the tests of the module "Dokumente" share: multipart bodies, the API's address, the module's outbox.</summary>
internal static class DocumentsKit
{
    /// <summary>The module's API.</summary>
    public const string Api = "/api/apps/v1/documents";

    /// <summary>A multipart body with a file <paramref name="fileName"/> of <paramref name="content"/> and the text fields.</summary>
    /// <remarks>The file claims to be <c>text/html</c>: what a sender says does not count, the bytes do.</remarks>
    public static MultipartFormDataContent Form(string fileName, string content, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        form.Add(file, "file", fileName);
        foreach (var (name, value) in fields)
        {
            form.Add(new StringContent(value), name);
        }

        return form;
    }

    /// <summary>Uploads a document through the API and returns its JSON.</summary>
    public static async Task<JsonElement> UploadAsync(this HttpClient client, string fileName, string content, params (string Name, string Value)[] fields)
    {
        using var form = Form(fileName, content, fields);
        using var response = await client.PostAsync(new Uri(Api, UriKind.Relative), form);
        Assert.True(response.IsSuccessStatusCode, $"POST {Api} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);
    }

    /// <summary>The JSON of a problem answer.</summary>
    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(PageKit.Json);

    /// <summary>The events of the module about document <paramref name="id"/>, oldest first: type and payload.</summary>
    public static Task<List<(string Type, JsonElement Payload)>> EventsAsync(BizFactory app, long company, Guid id) =>
        app.AsAsync(TestActors.System(company), async sp =>
        {
            var key = id.ToString("D");
            var rows = await sp.GetRequiredService<DocumentsDbContext>().OutboxMessage.AsNoTracking()
                .Where(m => m.CompanyId == company)
                .OrderBy(m => m.Id)
                .Select(m => new { m.Type, m.Payload })
                .ToListAsync();
            return rows
                .Select(r => (r.Type, Payload: JsonDocument.Parse(r.Payload).RootElement.Clone()))
                .Where(r => r.Payload.TryGetProperty("id", out var p) && p.GetString() == key)
                .ToList();
        });

    /// <summary>The files the module stored in the kernel's file store for the company of the scope (deleted documents keep theirs).</summary>
    public static async Task<List<FileDto>> StoredFilesAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<KernelDbContext>();
        var ids = await db.Set<StoredFile>().AsNoTracking().Where(f => f.Purpose == DocumentService.FilePurpose).OrderBy(f => f.Id).Select(f => f.AppId).ToListAsync();
        var files = services.GetRequiredService<IFiles>();
        var found = new List<FileDto>();
        foreach (var id in ids)
        {
            found.Add(await files.FindAsync(id) ?? throw new InvalidOperationException("A stored file is gone."));
        }

        return found;
    }

    /// <summary>The body of a <c>PUT</c> or <c>DELETE</c> with JSON.</summary>
    public static JsonContent Json(object body) => JsonContent.Create(body, options: PageKit.Json);

    /// <summary>A request with a JSON body (a <c>DELETE</c> carries the revision).</summary>
    public static async Task<HttpResponseMessage> SendJsonAsync(this HttpClient client, HttpMethod method, string url, object body)
    {
        using var request = new HttpRequestMessage(method, new Uri(url, UriKind.Relative)) { Content = Json(body) };
        return await client.SendAsync(request);
    }

    /// <summary>Who acts: a person of <paramref name="company"/> with <paramref name="rights"/>.</summary>
    public static BizActor Person(long company, params string[] rights) => TestActors.Person(company, rights);
}
