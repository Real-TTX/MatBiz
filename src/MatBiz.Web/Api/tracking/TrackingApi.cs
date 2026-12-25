using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Tracking;
using MatBiz.Tracking.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Tracking;

/// <summary>The API of serial numbers and batches under <c>/api/apps/v1/tracking</c>. The services check the rights; <c>RequireRight</c> only turns a caller away early.</summary>
public sealed class TrackingApi : IModuleApi
{
    public string ModuleId => ModuleIds.Tracking;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Items(module);
        Batches(module);
        Serials(module);
        Assignments(module);
    }

    private static void Items(RouteGroupBuilder module)
    {
        module.MapGet("/items/{itemId:guid}", (Guid itemId, TrackingSetupService setups, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await setups.GetAsync(itemId, ct) ?? throw NotFound())))
            .RequireRight(TrackingRights.Read)
            .Produces<TrackingSetupDto>();

        module.MapPut("/items/{itemId:guid}", (Guid itemId, TrackingSetupInput input, TrackingSetupService setups, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await setups.SetAsync(itemId, input, ct: ct)), () => setups.GetAsync(itemId, ct))))
            .RequireRight(TrackingRights.Write)
            .Produces<TrackingSetupDto>();
    }

    private static void Batches(RouteGroupBuilder module)
    {
        module.MapGet("/batches", (HttpRequest request, BatchService batches, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await batches.ListAsync(ListRequests.Read(request, await batches.ListDefinitionAsync(ct: ct), pageSize: true), ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<PageResult<BatchDto>>();

        module.MapPost("/batches", (BatchInput input, BatchService batches, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => batches.GetAsync(id, ct), () => batches.SaveAsync(input, ct: ct), b => "tracking/batches/" + b.Id)))
            .RequireRight(TrackingRights.Write)
            .Produces<BatchDto>(StatusCodes.Status201Created);

        module.MapGet("/batches/{id:guid}", (Guid id, BatchService batches, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await batches.GetAsync(id, ct) ?? throw NotFound())))
            .RequireRight(TrackingRights.Read)
            .Produces<BatchDto>();

        module.MapPut("/batches/{id:guid}", (Guid id, BatchInput input, BatchService batches, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await batches.SaveAsync(input, id, ct)), () => batches.GetAsync(id, ct))))
            .RequireRight(TrackingRights.Write)
            .Produces<BatchDto>();

        module.MapPost("/batches/{id:guid}/block", (Guid id, BatchBlockInput input, BatchService batches, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await batches.BlockAsync(id, input.Reason, input.Revision, ct)), () => batches.GetAsync(id, ct))))
            .RequireRight(TrackingRights.Block)
            .Produces<BatchDto>();

        module.MapPost("/batches/{id:guid}/unblock", (Guid id, long? revision, BatchService batches, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(async () => Results.Ok(await batches.UnblockAsync(id, revision, ct)), () => batches.GetAsync(id, ct))))
            .RequireRight(TrackingRights.Block)
            .Produces<BatchDto>();

        module.MapGet("/batches/{id:guid}/trace", (Guid id, TraceService traces, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await traces.TraceBatchAsync(id, ct) ?? throw NotFound())))
            .RequireRight(TrackingRights.Read)
            .Produces<TraceDto>();

        // everybody the batch went to, as a CSV file
        module.MapGet("/batches/{id:guid}/recipients", (Guid id, HttpContext context, TraceService traces, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var file = await traces.RecipientsCsvAsync(id, ct) ?? throw NotFound();
            return FileDownload.Result(context, new FileContent(new MemoryStream(file.Content), file.Name, "text/csv; charset=utf-8"));
        }))
            .RequireRight(TrackingRights.Read)
            .Produces(StatusCodes.Status200OK, contentType: "text/csv");

        module.MapGet("/expiring", (int? days, BatchService batches, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await batches.ExpiringAsync(days, ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<IReadOnlyList<BatchDto>>();
    }

    private static void Serials(RouteGroupBuilder module)
    {
        module.MapGet("/serials", (HttpRequest request, SerialService serials, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await serials.ListAsync(ListRequests.Read(request, await serials.ListDefinitionAsync(ct: ct), pageSize: true), ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<PageResult<SerialDto>>();

        // exactly this number, as a scanner reads it: ?number=…&item=…
        module.MapGet("/serials/find", (string number, Guid? item, SerialService serials, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await serials.FindAsync(number, item, ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<IReadOnlyList<SerialDto>>();

        module.MapGet("/serials/{id:guid}", (Guid id, SerialService serials, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await serials.GetAsync(id, ct) ?? throw NotFound())))
            .RequireRight(TrackingRights.Read)
            .Produces<SerialDto>();

        module.MapGet("/serials/{id:guid}/trace", (Guid id, TraceService traces, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await traces.TraceSerialAsync(id, ct) ?? throw NotFound())))
            .RequireRight(TrackingRights.Read)
            .Produces<TraceDto>();
    }

    private static void Assignments(RouteGroupBuilder module)
    {
        module.MapGet("/suggest", (Guid item, Guid? location, decimal quantity, AssignmentService assignments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assignments.SuggestAsync(item, location, quantity, ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<AssignmentSuggestionDto>();

        module.MapGet("/open", (Guid? item, int? page, AssignmentService assignments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await assignments.OpenAsync(item, page ?? 1, ct))))
            .RequireRight(TrackingRights.Read)
            .Produces<PageResult<OpenAssignmentDto>>();

        // what still waits of the movement; 204 when nothing does
        module.MapPost("/movements/{movementId:guid}/assign", (Guid movementId, AssignmentInput input, AssignmentService assignments, CancellationToken ct) => CompanyApi.Run(async () =>
            await assignments.AssignAsync(movementId, input, ct) is { } left ? Results.Ok(left) : Results.NoContent()))
            .RequireRight(TrackingRights.Write)
            .Produces<OpenAssignmentDto>()
            .Produces(StatusCodes.Status204NoContent);
    }

    private static BizException NotFound() => new("not_found", "tracking.Error.NotFound");
}
