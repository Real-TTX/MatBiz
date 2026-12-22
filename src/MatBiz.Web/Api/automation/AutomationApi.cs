using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Client;
using MatBiz.Contracts.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Automation;

/// <summary>
/// The API of the module "Automatisierung" under <c>/api/apps/v1/automation</c> (E-14): the same services as the pages. A new webhook's secret
/// is only in the answer of the save that made it (<see cref="RuleSavedDto.Secrets"/>). A change with an old <c>revision</c> is
/// <c>409 conflict</c> with <c>current</c>; a rule that says no answers with its <c>code</c>; while the module is off every path is
/// <c>404 module_off</c>.
/// </summary>
public sealed class AutomationApi : IModuleApi
{
    public string ModuleId => ModuleIds.Automation;

    /// <summary>
    /// Maps <c>GET rules</c> (<c>?q=&amp;active=&amp;page=&amp;pageSize=</c>), <c>POST rules</c> (may carry the client's <c>id</c>),
    /// <c>GET/PUT/DELETE rules/{id}</c> (<c>PUT</c> and <c>DELETE</c> with <c>revision</c> in the body), <c>POST rules/{id}/activate</c>,
    /// <c>POST rules/{id}/deactivate</c>, <c>POST rules/dry-run</c> (<c>?eventId=</c> for a real event, else the sample), <c>GET triggers</c>,
    /// <c>GET actions</c>, <c>GET runs</c> (<c>?rule=&amp;status=&amp;page=&amp;pageSize=</c>), <c>GET runs/{id}</c> and <c>POST runs/{id}/retry</c>.
    /// </summary>
    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);

        module.MapGet("/rules", (string? q, bool? active, int? page, int? pageSize, RuleService rules, CancellationToken ct) =>
            rules.ListAsync(new RuleQuery(q, active, page ?? 1, pageSize ?? 50), ct))
            .RequireRight(AutomationModule.Read);

        module.MapGet("/rules/{id:guid}", async (Guid id, RuleService rules, CancellationToken ct) =>
            await rules.FindAsync(id, ct) is { } rule ? Results.Ok(rule) : NotFound())
            .RequireRight(AutomationModule.Read).Produces<RuleDto>();

        module.MapPost("/rules", (RuleInput input, RuleService rules, CancellationToken ct) =>
            ApiRevision.CreateAsync(
                input.Id,
                async existing => await rules.FindAsync(existing, ct) is { } rule ? new RuleSavedDto(rule, []) : null,
                () => rules.SaveAsync(input, ct),
                saved => $"automation/rules/{saved.Rule.Id}"))
            .RequireRight(AutomationModule.Manage).Produces<RuleSavedDto>(StatusCodes.Status201Created);

        module.MapPut("/rules/{id:guid}", async (Guid id, RuleInput input, RuleService rules, CancellationToken ct) =>
        {
            if (await rules.FindAsync(id, ct) is null)
            {
                return NotFound();
            }

            return await ApiRevision.ChangeAsync(async () => Results.Ok(await rules.SaveAsync(input with { Id = id }, ct)), () => rules.FindAsync(id, ct));
        }).RequireRight(AutomationModule.Manage).Produces<RuleSavedDto>();

        module.MapDelete("/rules/{id:guid}", async (Guid id, [FromBody] RuleInput? input, RuleService rules, CancellationToken ct) =>
        {
            if (await rules.FindAsync(id, ct) is null)
            {
                return NotFound();
            }

            return await ApiRevision.ChangeAsync(
                async () =>
                {
                    await rules.DeleteAsync(id, input?.Revision, ct);
                    return Results.NoContent();
                },
                () => rules.FindAsync(id, ct));
        }).RequireRight(AutomationModule.Manage);

        module.MapPost("/rules/{id:guid}/activate", (Guid id, RuleService rules, CancellationToken ct) => rules.SetActiveAsync(id, true, ct))
            .RequireRight(AutomationModule.Manage);

        module.MapPost("/rules/{id:guid}/deactivate", (Guid id, RuleService rules, CancellationToken ct) => rules.SetActiveAsync(id, false, ct))
            .RequireRight(AutomationModule.Manage);

        module.MapPost("/rules/dry-run", (Guid? eventId, RuleInput input, RuleService rules, CancellationToken ct) => rules.DryRunAsync(input, eventId, ct))
            .RequireRight(AutomationModule.Read);

        module.MapGet("/triggers", (RuleService rules, CancellationToken ct) => rules.TriggersAsync(ct))
            .RequireRight(AutomationModule.Read);

        module.MapGet("/actions", (RuleService rules, CancellationToken ct) => rules.ActionsAsync(ct))
            .RequireRight(AutomationModule.Read);

        module.MapGet("/runs", (Guid? rule, RuleRunStatus? status, int? page, int? pageSize, RuleRunService runs, CancellationToken ct) =>
            runs.ListAsync(new RunQuery(rule, status, page ?? 1, pageSize ?? 50), ct))
            .RequireRight(AutomationModule.Read);

        module.MapGet("/runs/{id:guid}", async (Guid id, RuleRunService runs, CancellationToken ct) =>
            await runs.FindAsync(id, ct) is { } run ? Results.Ok(run) : NotFound())
            .RequireRight(AutomationModule.Read).Produces<RuleRunDto>();

        module.MapPost("/runs/{id:guid}/retry", (Guid id, RuleRunService runs, CancellationToken ct) => runs.RetryAsync(id, ct))
            .RequireRight(AutomationModule.Manage);
    }

    private static IResult NotFound() => ApiProblems.Result(ApiCodes.NotFound, Text.T("automation.Error.NotFound"));
}
