using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Files;
using Microsoft.AspNetCore.Http.Features;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// Files and attachments in the client API (K-15), relative to the group <c>/api/apps/v1</c> that K-16 builds with its key check and mounts
/// every file of <c>Api/Kernel</c> on: the same services as the pages, the rights those of the record (<see cref="IAttachmentAccess"/>). A rule
/// that says no answers as problem details with its <c>code</c>: 403 <c>forbidden</c>, 404 <c>not_found</c> or <c>no_company</c>, 413
/// <c>too_large</c>, else 400.
/// </summary>
public static class FilesApi
{
    /// <summary>
    /// Maps <c>GET/POST attachments?recordType=&amp;recordId=</c> (the POST multipart with the field <c>file</c> and optional <c>note</c>),
    /// <c>DELETE attachments/{id}</c>, <c>GET files/{id}</c> and <c>GET files/{id}/content</c> (always as an attachment with <c>nosniff</c>).
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/attachments", (string? recordType, Guid? recordId, IAttachments attachments, CancellationToken ct) => Run(async () =>
            Record(recordType, recordId) is { } record ? Results.Ok(await attachments.ListAsync(record, ct)) : NoRecord()));

        api.MapPost("/attachments", (string? recordType, Guid? recordId, HttpRequest request, IAttachments attachments, CancellationToken ct) => Run(async () =>
        {
            if (Record(recordType, recordId) is not { } record)
            {
                return NoRecord();
            }

            // the web server's limit of a request lies just above the greatest file that can be allowed
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = KernelFileOptions.RequestLimitBytes;
            }

            IFormFile? file = null;
            string? note = null;
            if (request.HasFormContentType)
            {
                var form = await request.ReadFormAsync(ct);
                file = form.Files.GetFile("file");
                note = form["note"].FirstOrDefault();
            }

            AttachmentDto added;
            if (file is null)
            {
                added = await attachments.AddAsync(record, new FileUpload(string.Empty, 0, Stream.Null), note, ct);
            }
            else
            {
                await using var stream = file.OpenReadStream();
                added = await attachments.AddAsync(record, new FileUpload(file.FileName, file.Length, stream), note, ct);
            }

            return Results.Created($"attachments/{added.Id}", added);
        }));

        api.MapDelete("/attachments/{id:guid}", (Guid id, IAttachments attachments, CancellationToken ct) => Run(async () =>
        {
            await attachments.RemoveAsync(id, ct);
            return Results.NoContent();
        }));

        api.MapGet("/files/{id:guid}", (Guid id, IAttachments attachments, CancellationToken ct) => Run(async () =>
            Results.Ok(await attachments.FileAsync(id, ct))));

        api.MapGet("/files/{id:guid}/content", (Guid id, HttpContext context, IAttachments attachments, CancellationToken ct) => Run(async () =>
            FileDownload.Result(context, await attachments.OpenFileAsync(id, ct))));

        return api;
    }

    /// <summary>What a rule says, as problem details with its <c>code</c> and <c>field</c>.</summary>
    internal static async Task<IResult> Run(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (BizException ex)
        {
            var status = ex.Code switch
            {
                "forbidden" => StatusCodes.Status403Forbidden,
                "not_found" or "no_company" => StatusCodes.Status404NotFound,
                "too_large" => StatusCodes.Status413PayloadTooLarge,
                _ => StatusCodes.Status400BadRequest,
            };
            return Results.Problem(
                statusCode: status,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    }

    private static RecordRef? Record(string? recordType, Guid? recordId) =>
        string.IsNullOrWhiteSpace(recordType) || recordId is not { } id || id == Guid.Empty ? null : new RecordRef(recordType.Trim(), id);

    private static IResult NoRecord() => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "invalid",
        detail: Text.T("files.Error.NoRecord"),
        extensions: new Dictionary<string, object?> { ["code"] = "invalid", ["field"] = "recordId" });
}
