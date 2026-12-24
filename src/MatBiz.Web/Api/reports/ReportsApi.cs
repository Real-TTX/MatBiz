using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Reports;
using MatBiz.Reports;
using MatBiz.Reports.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Areas.Reports;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Reports;

/// <summary>
/// The API of the reports under <c>/api/apps/v1/reports</c>. A period is <c>period=week|month|quarter|year</c> with a <c>day</c> in it (today without one), or
/// <c>period=custom</c> with <c>from</c> and <c>to</c>. The services check the rights, also those of the modules a figure comes from; <c>RequireRight</c> only turns a
/// caller away early.
/// </summary>
public sealed class ReportsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Reports;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Figures(module);
        Views(module);
    }

    private static void Figures(RouteGroupBuilder module)
    {
        module.MapGet("/summary", (string? period, DateOnly? day, DateOnly? from, DateOnly? to, ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.SummaryAsync(ReportAddress.Read(period, day, from, to), ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<SummaryDto>();

        module.MapGet("/series", (string? measure, string? period, DateOnly? day, DateOnly? from, DateOnly? to, string? grain, ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.SeriesAsync(measure ?? ReportMeasures.Revenue, ReportAddress.Read(period, day, from, to), ReportAddress.Grain(grain), ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<SeriesDto>();

        module.MapGet("/top/contacts", (string? period, DateOnly? day, DateOnly? from, DateOnly? to, int? take, ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.TopContactsAsync(ReportAddress.Read(period, day, from, to), take, ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<IReadOnlyList<RankingRowDto>>();

        module.MapGet("/top/items", (string? period, DateOnly? day, DateOnly? from, DateOnly? to, int? take, ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.TopItemsAsync(ReportAddress.Read(period, day, from, to), take, ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<IReadOnlyList<RankingRowDto>>();

        module.MapGet("/facts", (HttpRequest request, ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.FactsAsync(ListRequests.Read(request, await reports.FactsDefinitionAsync(null, ct), pageSize: true), ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<PageResult<FactDto>>();

        module.MapPost("/rebuild", (ReportService reports, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await reports.RebuildAsync(ct))))
            .RequireRight(ReportsModule.Manage)
            .Produces<RebuildDto>();
    }

    private static void Views(RouteGroupBuilder module)
    {
        module.MapGet("/views", (ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await views.ListAsync(ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<IReadOnlyList<ViewDto>>();

        module.MapPost("/views", (ViewInput input, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var view = await views.SaveAsync(input, null, ct);
                return Results.Created("/api/apps/v1/reports/views/" + view.Id.ToString("D"), view);
            }))
            .RequireRight(ReportsModule.Read)
            .Produces<ViewDto>(StatusCodes.Status201Created);

        module.MapGet("/views/{id:guid}", (Guid id, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await views.GetAsync(id, ct) ?? throw NotFound())))
            .RequireRight(ReportsModule.Read)
            .Produces<ViewDto>();

        module.MapPut("/views/{id:guid}", (Guid id, ViewInput input, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await views.SaveAsync(input, id, ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<ViewDto>();

        module.MapDelete("/views/{id:guid}", (Guid id, long? revision, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                await views.DeleteAsync(id, revision, ct);
                return Results.NoContent();
            }))
            .RequireRight(ReportsModule.Read)
            .Produces(StatusCodes.Status204NoContent);

        module.MapGet("/views/{id:guid}/result", (Guid id, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await views.RunAsync(id, ct))))
            .RequireRight(ReportsModule.Read)
            .Produces<ReportResultDto>();

        module.MapGet("/views/{id:guid}/csv", (Guid id, HttpContext http, ReportViewService views, CancellationToken ct) => CompanyApi.Run(async () =>
            {
                var (name, content) = await views.CsvAsync(id, ct);
                return FileDownload.Result(http, new FileContent(new MemoryStream(content), name, "text/csv; charset=utf-8"));
            }))
            .RequireRight(ReportsModule.Export)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");
    }

    private static BizException NotFound() => new("not_found", "reports.Error.NotFound");
}
