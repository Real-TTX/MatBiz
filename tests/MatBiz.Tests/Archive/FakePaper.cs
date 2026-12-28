using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Archive;

/// <summary>A document of the fake.</summary>
public sealed class FakeDocument
{
    public required long Id { get; init; }

    public string Title { get; set; } = "Rechnung";

    public string? Correspondent { get; set; }

    public string? Type { get; set; }

    public List<string> Tags { get; } = [];

    public bool IsReviewed { get; set; } = true;

    public bool IsCommon { get; set; }

    public long? StorageLocation { get; set; }

    public string FileName { get; set; } = "rechnung.pdf";

    public byte[] Content { get; set; } = [];

    /// <summary>The original XML of an XRechnung; the file is then only a picture of it.</summary>
    public byte[]? Xml { get; set; }

    public DateTime Modified { get; set; } = new(2026, 6, 15, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>MatPaper says there is an XML (<c>hasXml</c>), but its file is lost, or its storage is away: moving it goes wrong silently over there.</summary>
    public bool XmlLost { get; set; }

    /// <summary><c>queued</c>, <c>running</c>, <c>deferred</c>, <c>done</c> or <c>failed</c>.</summary>
    public string Processing { get; set; } = "done";

    /// <summary>A file MatPaper found itself and has not read: it has no hash and no facts, also when somebody confirmed it already.</summary>
    public bool IsUnread { get; set; }

    /// <summary>What MatPaper read of an invoice; null for none.</summary>
    public JsonObject? Invoice { get; set; }

    /// <summary>MatPaper keeps the hash of what was uploaded, also where the file is only drawn of it.</summary>
    public string Hash => Convert.ToHexStringLower(SHA256.HashData(Xml ?? Content));
}

/// <summary>An upload the fake got, field by field.</summary>
public sealed record FakeUpload(string FileName, string Hash, IReadOnlyDictionary<string, string> Fields, string Status);

/// <summary>
/// A MatPaper in this process, field by field like the real one (its docs/API.md and <c>Api/DocumentsApi</c>, state of origin/dev): keys, uploads with the
/// recognition of doubles by hash, the list with its filters and pages, files, types and locations. Nothing here ever leaves the machine.
/// </summary>
public sealed class FakePaper : IAsyncDisposable
{
    /// <summary>The key of the tests.</summary>
    public const string Key = "mp_only-for-this-test-4711";

    private readonly WebApplication _web;
    private readonly Lock _lock = new();
    private long _next = 912;

    private FakePaper(WebApplication web) => _web = web;

    public string Address => _web.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();

    /// <summary>Method, path and header of everything that was asked.</summary>
    public ConcurrentQueue<(string Request, string Authorization)> Asked { get; } = new();

    public ConcurrentQueue<FakeUpload> Uploads { get; } = new();

    public List<FakeDocument> Documents { get; } = [];

    public List<string> Types { get; } = ["Rechnung", "Vertrag"];

    public HashSet<string> TagNames { get; } = ["MatBiz"];

    public bool CanWrite { get; set; } = true;

    public bool IsAdmin { get; set; }

    /// <summary>The most documents a page has here, so that a short list has pages.</summary>
    public int PageSize { get; set; } = 500;

    /// <summary>Answers instead, before anything is done; null for the usual answer.</summary>
    public Func<HttpContext, IResult?>? Answer { get; set; }

    /// <summary>Answers instead, after an upload was taken: the answer that gets lost.</summary>
    public Func<HttpContext, IResult?>? AfterUpload { get; set; }

    public static async Task<FakePaper> StartAsync(string? address = null)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(address ?? "http://127.0.0.1:0");
        var web = builder.Build();
        var paper = new FakePaper(web);
        web.Run(async http => await (await paper.HandleAsync(http)).ExecuteAsync(http));
        await web.StartAsync();
        return paper;
    }

    /// <summary>A document that is marked for MatBiz.</summary>
    /// <param name="id">A number that was given before: MatPaper was restored from a backup, and its database counts on from there.</param>
    public FakeDocument Put(string title = "HiFi-Versand 4711", byte[]? content = null, Action<FakeDocument>? change = null, long? id = null)
    {
        lock (_lock)
        {
            var document = new FakeDocument { Id = id ?? ++_next, Title = title, Content = content ?? Encoding.ASCII.GetBytes($"%PDF-1.4\n% {title}\n%%EOF\n"), Correspondent = "HiFi-Versand", Type = "Rechnung" };
            document.Tags.Add("MatBiz");
            document.Invoice = Facts();
            change?.Invoke(document);
            Documents.Add(document);
            return document;
        }
    }

    /// <summary>What MatPaper reads of an invoice.</summary>
    public static JsonObject Facts(string number = "RE-4711", decimal gross = 119m) => new()
    {
        ["number"] = number, ["net"] = Math.Round(gross / 1.19m, 2), ["tax"] = gross - Math.Round(gross / 1.19m, 2), ["gross"] = gross, ["currency"] = "EUR", ["dueDate"] = "2026-06-29", ["fromEInvoice"] = false,
        ["hasXml"] = false, ["sellerVatId"] = "DE814584193", ["sellerIban"] = "DE89370400440532013000", ["buyerName"] = "Klang", ["buyerReference"] = null,
    };

    public async ValueTask DisposeAsync() => await _web.DisposeAsync();

    private async Task<IResult> HandleAsync(HttpContext http)
    {
        var path = http.Request.Path.Value!;
        Asked.Enqueue((http.Request.Method + " " + path + http.Request.QueryString, http.Request.Headers.Authorization.ToString()));
        if (Answer?.Invoke(http) is { } instead)
        {
            return instead;
        }

        if (http.Request.Headers.Authorization != "Bearer " + Key)
        {
            return Error(401, string.Empty, "A personal key is required: Authorization: Bearer mp_\u2026 (made under Account \u2192 API).");
        }

        if (http.Request.Method == "POST" && path == "/api/v1/documents")
        {
            var result = await UploadAsync(http);
            return AfterUpload?.Invoke(http) ?? result;
        }

        if (path == "/api/v1/me")
        {
            return Json(new JsonObject
            {
                ["id"] = 7, ["username"] = "matbiz", ["displayName"] = "MatBiz", ["role"] = IsAdmin ? "admin" : "user", ["isAdmin"] = IsAdmin, ["canWrite"] = CanWrite, ["keyName"] = "ERP",
                ["features"] = new JsonArray("documents", "upload"), ["archiveNumbers"] = new JsonObject(),
            });
        }

        if (path == "/api/v1/storage-locations")
        {
            return Json(new JsonArray(
                new JsonObject { ["id"] = 1, ["name"] = "Lokal", ["isDefault"] = true, ["kind"] = "local" }, new JsonObject { ["id"] = 3, ["name"] = "NAS", ["isDefault"] = false, ["kind"] = "smb" }));
        }

        if (path == "/api/v1/document-types")
        {
            return Json(new JsonArray([.. Types.Select((t, i) => (JsonNode)new JsonObject { ["id"] = i + 1, ["name"] = t, ["matchPattern"] = null, ["documentCount"] = 0 })]));
        }

        if (path == "/api/v1/documents")
        {
            return List(http.Request.Query);
        }

        var parts = path.Split('/');
        if (parts is ["", "api", "v1", "documents", var number, "file" or "xml"] && long.TryParse(number, out var id))
        {
            FakeDocument? found;
            lock (_lock)
            {
                found = Documents.FirstOrDefault(d => d.Id == id);
            }

            return found is null ? Error(404, "id", "There is no such document (or you may not see it).")
                : parts[5] == "xml"
                    ? found is { Xml: { } xml, XmlLost: false } ? Results.File(xml, "application/xml", Path.ChangeExtension(found.FileName, ".xml")) : Error(404, "xml", "The document has no e-invoice XML kept next to it.")
                    : Results.File(found.Content, "application/pdf", found.FileName);
        }

        return Error(404, string.Empty, "There is no such address.");
    }

    private async Task<IResult> UploadAsync(HttpContext http)
    {
        if (!CanWrite)
        {
            return Error(403, string.Empty, "This key may only read. Make a key that may write.");
        }

        var form = await http.Request.ReadFormAsync();
        var file = form.Files.GetFile("file");
        if (file is null || file.Length == 0)
        {
            return Error(400, "file", "Send one or more files in the field \"file\".");
        }

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer);
        var fields = form.ToDictionary(f => f.Key, f => f.Value.ToString());
        lock (_lock)
        {
            if (fields.GetValueOrDefault("type") is { Length: > 0 } type && !Types.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                if (!IsAdmin)
                {
                    return Error(403, "type", "Document types are managed by administrators.");
                }

                Types.Add(type);
            }

            if (fields.GetValueOrDefault("storageLocation") is { Length: > 0 } location && location is not ("1" or "3"))
            {
                return Error(400, "storageLocation", "There is no such storage location.");
            }

            var document = new FakeDocument
            {
                Id = _next + 1, Title = fields.GetValueOrDefault("title") ?? file.FileName, Correspondent = fields.GetValueOrDefault("correspondent"), Type = fields.GetValueOrDefault("type"), FileName = file.FileName,
                Content = buffer.ToArray(), IsReviewed = false, IsCommon = fields.GetValueOrDefault("isCommon") == "true", StorageLocation = long.TryParse(fields.GetValueOrDefault("storageLocation"), out var place) ? place : null,
            };
            if (Path.GetExtension(file.FileName).Equals(".xml", StringComparison.OrdinalIgnoreCase))
            {
                // MatPaper draws a PDF of it and keeps the XML beside it
                document.Xml = document.Content;
                document.Content = Encoding.ASCII.GetBytes("%PDF-1.4\n% drawn\n%%EOF\n");
                document.Invoice = Facts();
                document.Invoice["fromEInvoice"] = true;
            }

            if (Documents.FirstOrDefault(d => d.Hash == document.Hash) is { } twin)
            {
                Uploads.Enqueue(new FakeUpload(file.FileName, document.Hash, fields, "duplicate"));
                return Json(new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["name"] = file.FileName, ["status"] = "duplicate", ["id"] = twin.Id }), ["failed"] = new JsonArray() });
            }

            if (fields.GetValueOrDefault("tag") is { Length: > 0 } tag)
            {
                TagNames.Add(tag);
                document.Tags.Add(tag);
            }

            _next++;
            Documents.Add(document);
            Uploads.Enqueue(new FakeUpload(file.FileName, document.Hash, fields, "created"));
            return Json(new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["name"] = file.FileName, ["status"] = "created", ["id"] = document.Id }), ["failed"] = new JsonArray() }, 201);
        }
    }

    private IResult List(IQueryCollection query)
    {
        var tag = query["tag"].ToString();
        var type = query["type"].ToString();
        lock (_lock)
        {
            if (tag.Length > 0 && !TagNames.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                return Error(400, "tag", $"There is no tag \"{tag}\".");
            }

            if (type.Length > 0 && !Types.Contains(type, StringComparer.OrdinalIgnoreCase))
            {
                return Error(400, "type", $"There is no document type \"{type}\".");
            }

            var found = Documents.Where(d => (tag.Length == 0 || d.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) && (type.Length == 0 || string.Equals(d.Type, type, StringComparison.OrdinalIgnoreCase)) && (query["review"] != "reviewed" || d.IsReviewed)).OrderBy(d => d.Id).ToList();
            var size = Math.Min(PageSize, int.Parse(query["pageSize"].ToString(), CultureInfo.InvariantCulture));
            var page = int.Parse(query["page"].ToString(), CultureInfo.InvariantCulture);
            return Json(new JsonObject { ["items"] = new JsonArray([.. found.Skip((page - 1) * size).Take(size).Select(Item)]), ["total"] = found.Count, ["page"] = page, ["pageSize"] = size });
        }
    }

    private static JsonNode Item(FakeDocument d)
    {
        // without a hash there are no facts either, and so nobody learns of the XML
        var invoice = d.IsUnread ? null : d.Invoice?.DeepClone().AsObject();
        if (invoice is not null)
        {
            invoice["hasXml"] = d.Xml is not null;
        }

        return new JsonObject
        {
            ["id"] = d.Id, ["title"] = d.Title, ["date"] = "2026-06-10", ["added"] = "2026-06-12T09:00:00Z", ["modified"] = d.Modified.ToString("O", CultureInfo.InvariantCulture),
            ["correspondent"] = d.Correspondent is null ? null : new JsonObject { ["id"] = 4, ["name"] = d.Correspondent }, ["recipient"] = null, ["documentType"] = d.Type is null ? null : new JsonObject { ["id"] = 1, ["name"] = d.Type },
            ["project"] = null, ["tags"] = new JsonArray([.. d.Tags.Select(t => (JsonNode)new JsonObject { ["id"] = 1, ["name"] = t, ["color"] = "#888888" })]), ["review"] = d.IsReviewed ? "reviewed" : "pending",
            ["archiveSerialNumber"] = null, ["archiveNumberPrefix"] = null, ["archiveNumberText"] = null, ["fileName"] = d.FileName, ["contentType"] = "application/pdf", ["fileSize"] = d.Content.Length, ["pageCount"] = 1,
            ["contentHash"] = d.IsUnread ? null : d.Hash, ["invoice"] = invoice, ["processing"] = d.Processing, ["storageLocation"] = new JsonObject { ["id"] = d.StorageLocation ?? 1, ["name"] = "Lokal" }, ["owner"] = "matbiz", ["isCommon"] = d.IsCommon,
            ["isStaged"] = false, ["canEdit"] = true, ["isOwner"] = true, ["deleted"] = false,
        };
    }

    public static IResult Error(int status, string field, string words) => Json(new JsonObject { ["errors"] = new JsonObject { [field] = words } }, status);

    private static IResult Json(JsonNode body, int status = 200) => Results.Text(body.ToJsonString(), "application/json", Encoding.UTF8, status);
}
