using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Modules;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Api.Documents;

/// <summary>
/// The API of the module "Dokumente" under <c>/api/apps/v1/documents</c> (V-13): the same service as the pages. Uploads are
/// <c>multipart/form-data</c> with the field <c>file</c>; a download is always an attachment with <c>nosniff</c>. A rule that says no answers as
/// problem details with its <c>code</c> (the group's filter); a change with an old <c>revision</c> is <c>409 conflict</c> with <c>current</c>.
/// </summary>
public sealed class DocumentsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Documents;

    /// <summary>
    /// Maps <c>GET /</c> (the list: <c>?q=&amp;sort=&amp;dir=&amp;page=&amp;pageSize=&amp;kind=&amp;tag=</c>), <c>GET {id}</c>, <c>GET {id}/versions</c>,
    /// <c>GET {id}/content?version=</c>, <c>POST /</c> (multipart: <c>file</c>, <c>title</c>, <c>kind</c>, <c>tags</c> with commas,
    /// <c>description</c>, <c>comment</c>, optional <c>id</c>), <c>POST {id}/versions</c> (multipart: <c>file</c>, <c>comment</c>), <c>PUT {id}</c>
    /// (JSON with <c>revision</c>) and <c>DELETE {id}</c> (JSON with <c>revision</c>).
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        module.MapGet("/", async (HttpRequest request, DocumentService documents, CancellationToken ct) =>
        {
            var definition = await documents.ListDefinitionAsync(ct);
            return Results.Ok(await documents.ListAsync(ListRequests.Read(request, definition, pageSize: true), ct));
        }).RequireRight(DocumentsModule.Read);

        module.MapGet("/{id:guid}", async (Guid id, DocumentService documents, CancellationToken ct) =>
            await documents.GetAsync(id, ct) is { } document ? Results.Ok(document) : NotFound())
            .RequireRight(DocumentsModule.Read).Produces<FiledDocumentDto>();

        module.MapGet("/{id:guid}/versions", async (Guid id, DocumentService documents, CancellationToken ct) =>
            await documents.GetAsync(id, ct) is { } document ? Results.Ok(document.Versions) : NotFound())
            .RequireRight(DocumentsModule.Read).Produces<IReadOnlyList<FiledDocumentVersionDto>>();

        module.MapGet("/{id:guid}/content", async (Guid id, int? version, HttpContext context, DocumentService documents, CancellationToken ct) =>
            await documents.OpenAsync(id, version, ct) is { } file ? FileDownload.Result(context, file) : NotFound())
            .RequireRight(DocumentsModule.Read);

        module.MapPost("/", async (HttpRequest request, DocumentService documents, CancellationToken ct) =>
        {
            var form = await FormAsync(request, ct);
            var id = Guid.TryParse(form?["id"].FirstOrDefault(), out var chosen) && chosen != Guid.Empty ? chosen : (Guid?)null;
            var input = new FiledDocumentInput
            {
                Id = id,
                Title = form?["title"].FirstOrDefault(),
                Kind = form?["kind"].FirstOrDefault(),
                Description = form?["description"].FirstOrDefault(),
                Tags = SplitTags(form?["tags"].ToString()),
            };
            return await ApiRevision.CreateAsync(
                id,
                existing => documents.GetAsync(existing, ct),
                async () =>
                {
                    await using var upload = Open(form?.Files.GetFile("file"), out var file);
                    return await documents.CreateAsync(input, file, form?["comment"].FirstOrDefault(), ct: ct);
                },
                d => $"documents/{d.Id}");
        }).RequireRight(DocumentsModule.Write).WithMetadata(new BodyLimit(KernelFileOptions.RequestLimitBytes))
          .Produces<FiledDocumentDto>(StatusCodes.Status201Created);

        module.MapPost("/{id:guid}/versions", async (Guid id, HttpRequest request, DocumentService documents, CancellationToken ct) =>
        {
            var form = await FormAsync(request, ct);
            await using var upload = Open(form?.Files.GetFile("file"), out var file);
            var document = await documents.AddVersionAsync(id, file, form?["comment"].FirstOrDefault(), ct);
            return Results.Created($"documents/{id}/content?version={document.CurrentVersion}", document);
        }).RequireRight(DocumentsModule.Write).WithMetadata(new BodyLimit(KernelFileOptions.RequestLimitBytes))
          .Produces<FiledDocumentDto>(StatusCodes.Status201Created);

        module.MapPut("/{id:guid}", (Guid id, FiledDocumentInput input, DocumentService documents, CancellationToken ct) =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await documents.SaveAsync(id, input, input.Revision, ct: ct)), () => documents.GetAsync(id, ct)))
            .RequireRight(DocumentsModule.Write).Produces<FiledDocumentDto>();

        module.MapDelete("/{id:guid}", (Guid id, [FromBody] FiledDocumentInput input, DocumentService documents, CancellationToken ct) =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await documents.DeleteAsync(id, input.Revision, ct);
                    return Results.NoContent();
                },
                () => documents.GetAsync(id, ct)))
            .RequireRight(DocumentsModule.Delete);
    }

    /// <summary>The form of a multipart request (the server's limit raised to the greatest file that can be allowed); null for another body.</summary>
    private static async Task<IFormCollection?> FormAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = KernelFileOptions.RequestLimitBytes;
        }

        return request.HasFormContentType ? await request.ReadFormAsync(ct) : null;
    }

    /// <summary>The upload of <paramref name="formFile"/>; an empty one without a file (the service says <c>empty</c> at <c>file</c>).</summary>
    private static Stream Open(IFormFile? formFile, out FileUpload upload)
    {
        if (formFile is null)
        {
            upload = new FileUpload(string.Empty, 0, Stream.Null);
            return Stream.Null;
        }

        var stream = formFile.OpenReadStream();
        upload = new FileUpload(formFile.FileName, formFile.Length, stream);
        return stream;
    }

    /// <summary>The tags of a form: separated by commas.</summary>
    internal static string[] SplitTags(string? tags) =>
        (tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("documents.Error.NotFound"));
}
