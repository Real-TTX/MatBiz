using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// Filing in MatPaper and the receipts fetched from it in the client API (C-07), below <c>/api/apps/v1/archive</c>. Without a connection only <c>status</c> answers;
/// everything else says 409 <c>archive_not_connected</c>. The connection itself is entered in the browser alone: no client sees an address or a key.
/// </summary>
public static class ArchiveApi
{
    /// <summary>
    /// Maps <c>GET status</c>, <c>GET jobs</c>, <c>POST jobs/{id}/retry</c>, <c>GET receipts</c>, <c>GET receipts/{id}/file</c>, <c>POST receipts/pull</c>,
    /// <c>PUT receipts/{id}/status?revision=</c> and <c>POST receipts/{id}/take</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var archive = api.MapGroup("/archive");

        archive.MapGet("/status", (ArchiveStatusReader status, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await status.GetAsync(ct))))
            .RequireRight(KernelRights.ArchiveRead)
            .Produces<ArchiveStatusDto>();

        archive.MapGet("/jobs", (HttpRequest request, ArchiveStatusReader status, ArchiveService jobs, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await status.RequireConnectionAsync(ct);
            return Results.Ok(await jobs.JobsAsync(ListRequests.Read(request, jobs.ListDefinition(), pageSize: true), ct));
        }))
            .RequireRight(KernelRights.ArchiveRead)
            .Produces<PageResult<ArchiveJobDto>>();

        archive.MapPost("/jobs/{id:guid}/retry", (Guid id, ArchiveService jobs, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await jobs.RetryAsync(id, ct))))
            .RequireRight(KernelRights.ArchiveManage)
            .Produces<ArchiveJobDto>();

        archive.MapGet("/receipts", (HttpRequest request, ArchiveStatusReader status, PaperReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await status.RequireConnectionAsync(ct);
            return Results.Ok(await receipts.ListAsync(ListRequests.Read(request, receipts.ListDefinition(), pageSize: true), ct));
        }))
            .RequireRight(KernelRights.ArchiveRead)
            .Produces<PageResult<PaperReceiptDto>>();

        archive.MapGet("/receipts/{id:guid}/file", (Guid id, HttpContext context, ArchiveStatusReader status, PaperReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await status.RequireConnectionAsync(ct);
            return FileDownload.Result(context, await receipts.OpenFileAsync(id, ct) ?? throw new BizException(ApiCodes.NotFound, "archive.Error.FileGone"));
        }))
            .RequireRight(KernelRights.ArchiveRead);

        archive.MapPost("/receipts/pull", (PaperReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await receipts.PullAsync(ct))))
            .RequireRight(KernelRights.ArchiveManage)
            .Produces<PullResultDto>();

        archive.MapPut("/receipts/{id:guid}/status", (Guid id, PaperReceiptStatusInput input, long? revision, ArchiveStatusReader status, PaperReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await status.RequireConnectionAsync(ct);
            return Results.Ok(await receipts.SetStatusAsync(id, input.Status, revision, ct));
        }))
            .RequireRight(KernelRights.ArchiveManage)
            .Produces<PaperReceiptDto>();

        archive.MapPost("/receipts/{id:guid}/take", (Guid id, ArchiveStatusReader status, PaperReceiptService receipts, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await status.RequireConnectionAsync(ct);
            return Results.Ok(await receipts.TakeAsync(id, ct));
        }))
            .RequireRight(KernelRights.ArchiveManage)
            .Produces<PaperReceiptDto>();

        return api;
    }
}
