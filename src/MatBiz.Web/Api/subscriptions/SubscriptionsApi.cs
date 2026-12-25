using MatBiz.Contracts;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Subscriptions;

/// <summary>
/// The API of the module "Abos" under <c>/api/apps/v1/subscriptions</c> (E-04): the same services as the pages. A change with an old <c>revision</c> is
/// <c>409 conflict</c> with <c>current</c>. <c>POST …/run</c> answers <c>200</c> also when the date made no invoice: <c>error</c> says why.
/// </summary>
public sealed class SubscriptionsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Subscriptions;

    /// <summary>
    /// Maps <c>GET</c>/<c>POST subscriptions</c>, <c>GET</c>/<c>PUT</c>/<c>DELETE subscriptions/{id}</c>, <c>POST subscriptions/{id}/pause|resume|end|cancel|run</c>,
    /// <c>GET subscriptions/{id}/runs|upcoming</c> and <c>POST subscriptions/from-invoice/{documentId}</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        var group = module.MapGroup("/subscriptions");
        group.MapGet("/", async (HttpRequest request, SubscriptionService subscriptions, CancellationToken ct) =>
            Results.Ok(await subscriptions.ListAsync(ListRequests.Read(request, subscriptions.ListDefinition(), pageSize: true), ct)))
            .RequireRight(SubscriptionsModule.Read).Produces<PageResult<SubscriptionDto>>();

        group.MapGet("/{id:guid}", async (Guid id, SubscriptionService subscriptions, CancellationToken ct) =>
            await subscriptions.GetAsync(id, ct) is { } found
                ? Results.Ok(found)
                : ApiProblems.Result(ApiCodes.NotFound, Text.T("subscriptions.Error.NotFound")))
            .RequireRight(SubscriptionsModule.Read).Produces<SubscriptionDto>();

        group.MapPost("/", (SubscriptionInput input, SubscriptionService subscriptions, CancellationToken ct) => ApiRevision.CreateAsync(
                input.Id,
                existing => subscriptions.GetAsync(existing, ct),
                () => subscriptions.SaveAsync(input, null, ct),
                Location))
            .RequireRight(SubscriptionsModule.Write).Produces<SubscriptionDto>(StatusCodes.Status201Created);

        group.MapPost("/from-invoice/{documentId:guid}", async (Guid documentId, [FromBody] FromInvoiceInput? input, SubscriptionService subscriptions, CancellationToken ct) =>
        {
            var made = await subscriptions.FromInvoiceAsync(documentId, input ?? new FromInvoiceInput(), ct);
            return Results.Created(Location(made), made);
        }).RequireRight(SubscriptionsModule.Write).Produces<SubscriptionDto>(StatusCodes.Status201Created);

        group.MapPut("/{id:guid}", (Guid id, SubscriptionInput input, SubscriptionService subscriptions, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => await subscriptions.GetAsync(id, ct) is null
                    ? throw new BizException("not_found", "subscriptions.Error.NotFound")
                    : Results.Ok(await subscriptions.SaveAsync(input with { Id = id }, input.Revision, ct)),
                () => subscriptions.GetAsync(id, ct)))
            .RequireRight(SubscriptionsModule.Write).Produces<SubscriptionDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] SubscriptionRevisionInput? input, SubscriptionService subscriptions, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () =>
                {
                    await subscriptions.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => subscriptions.GetAsync(id, ct)))
            .RequireRight(SubscriptionsModule.Write);

        Step(group, "pause", (service, id, revision, ct) => service.PauseAsync(id, revision, ct));
        Step(group, "resume", (service, id, revision, ct) => service.ResumeAsync(id, revision, ct));
        Step(group, "end", (service, id, revision, ct) => service.EndAsync(id, revision, ct));

        group.MapPost("/{id:guid}/cancel", async (Guid id, [FromBody] CancelContractInput? input, SubscriptionService subscriptions, CancellationToken ct) =>
            Results.Ok(await subscriptions.CancelContractAsync(id, input?.CancelledOn, null, ct)))
            .RequireRight(SubscriptionsModule.Write).Produces<SubscriptionDto>();

        group.MapPost("/{id:guid}/run", async (Guid id, [FromBody] RunInput? input, SubscriptionRunner runner, CancellationToken ct) =>
            Results.Ok(await runner.RunAsync(id, manual: true, input?.Date, ct)))
            .RequireRight(SubscriptionsModule.Run).Produces<RunResultDto>();

        group.MapGet("/{id:guid}/runs", async (Guid id, SubscriptionRunner runner, CancellationToken ct) => Results.Ok(await runner.RunsAsync(id, ct)))
            .RequireRight(SubscriptionsModule.Read).Produces<IReadOnlyList<SubscriptionRunDto>>();

        group.MapGet("/{id:guid}/upcoming", async (Guid id, int? count, SubscriptionService subscriptions, CancellationToken ct) =>
            Results.Ok(await subscriptions.UpcomingAsync(id, count ?? 6, ct)))
            .RequireRight(SubscriptionsModule.Read).Produces<IReadOnlyList<DateOnly>>();
    }

    private static string Location(SubscriptionDto subscription) => $"subscriptions/subscriptions/{subscription.Id}";

    private static void Step(RouteGroupBuilder group, string name, Func<SubscriptionService, Guid, long?, CancellationToken, Task<SubscriptionDto>> step) =>
        group.MapPost("/{id:guid}/" + name, (Guid id, [FromBody] SubscriptionRevisionInput? input, SubscriptionService subscriptions, CancellationToken ct) => ApiRevision.ChangeAsync(
                async () => Results.Ok(await step(subscriptions, id, input?.Revision, ct)),
                () => subscriptions.GetAsync(id, ct)))
            .RequireRight(SubscriptionsModule.Write).Produces<SubscriptionDto>();
}
