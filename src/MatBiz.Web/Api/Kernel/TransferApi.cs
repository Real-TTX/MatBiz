using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Files;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http.Features;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// Import and export in the client API (K-21), relative to the group <c>/api/apps/v1</c>: what can be imported and exported, a whole file imported in
/// one go (<c>multipart/form-data</c> with <c>file</c>; <c>dryRun=true</c> only checks and saves nothing) and a CSV export that takes the names of
/// its list (<c>q</c>, the filters, <c>sort</c>, <c>dir</c>). The same service as the pages; the columns of a file are matched by their headers. A rule
/// that says no answers as problem details with its <c>code</c> (403 <c>forbidden</c>, 404 <c>not_found</c>, 413 <c>too_large</c>, else 422).
/// </summary>
public static class TransferApi
{
    /// <summary>Maps <c>GET transfer/targets</c>, <c>POST transfer/imports/{type}</c>, <c>GET transfer/sources</c> and <c>GET transfer/exports/{type}</c>.</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/transfer/targets", async (ITransfers transfers, IBizHost host, CancellationToken ct) =>
            host.Actor.Has(KernelRights.TransferImport) ? Results.Ok(await transfers.TargetsAsync(ct)) : Forbidden());

        api.MapPost("/transfer/imports/{type}", (string type, bool? dryRun, HttpRequest request, ITransfers transfers, CancellationToken ct) => FilesApi.Run(async () =>
        {
            // the web server's limit of a request lies above the greatest file; the service counts the bytes against its own limit
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = KernelFileOptions.RequestLimitBytes;
            }

            IFormFile? file = null;
            if (request.HasFormContentType)
            {
                file = (await request.ReadFormAsync(ct)).Files.GetFile("file");
            }

            if (file is null)
            {
                return Results.Ok(await transfers.ImportFileAsync(type, new FileUpload(string.Empty, 0, Stream.Null), dryRun ?? false, ct));
            }

            await using var stream = file.OpenReadStream();
            return Results.Ok(await transfers.ImportFileAsync(type, new FileUpload(file.FileName, file.Length, stream), dryRun ?? false, ct));
        })).WithMetadata(new BodyLimit(KernelFileOptions.RequestLimitBytes));

        api.MapGet("/transfer/sources", async (ITransfers transfers, IBizHost host, CancellationToken ct) =>
            host.Actor.Has(KernelRights.TransferExport) ? Results.Ok(await transfers.SourcesAsync(ct)) : Forbidden());

        api.MapGet("/transfer/exports/{type}", (string type, HttpContext context, ITransfers transfers, CancellationToken ct) => FilesApi.Run(async () =>
        {
            ListRequest? query = null;
            if (await transfers.ExportListAsync(type, ct) is { } definition)
            {
                var request = ListRequests.Read(context.Request, definition);
                query = request.Stated ? request : null;
            }

            return FileDownload.Result(context, await transfers.ExportAsync(type, query, ct));
        }));

        return api;
    }

    private static IResult Forbidden() => ApiProblems.Result(BizActor.ForbiddenCode, MatBiz.Kernel.Texts.Text.T("kernel.Error.Forbidden"));
}
