using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// Rights, roles and the persons of the company in the client API (K-04), relative to the group <c>/api/apps/v1</c> that K-16 builds with its key
/// check and mounts every file of <c>Api/Kernel</c> on: the same services as the pages. Keys of other programs never come from the API.
/// </summary>
public static class RightsApi
{
    /// <summary>
    /// Maps <c>GET rights</c> (the catalogue of the company, for every member), and with <c>kernel.roles.manage</c>: <c>GET/POST roles</c>,
    /// <c>GET/PUT/DELETE roles/{id}</c>, <c>PUT roles/{id}/rights</c>, <c>GET people</c> and <c>PUT people/{personId}/roles</c>. A change takes the
    /// revision the client saw as <c>?revision=</c>. Problems: 403 <c>forbidden</c>, 404 <c>not_found</c> or <c>no_company</c>, 409 <c>conflict</c>,
    /// <c>role_standard</c> or <c>role_has_members</c>, else 422.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/rights", (IBizHost host, IRightCatalog catalog) => Results.Ok(catalog.For(host.Actor.CompanyId)));

        // everything below needs the right to manage roles: one group without a prefix of its own
        var manage = api.MapGroup(string.Empty).RequireRight(KernelRights.RolesManage);
        manage.MapGet("/roles", (RoleService service, CancellationToken ct) => Run(async () => Results.Ok(await service.ListAsync(ct))));

        manage.MapPost("/roles", (RoleInput input, RoleService service, CancellationToken ct) => Run(async () =>
        {
            var role = await service.SaveAsync(input with { Id = null }, revision: null, ct);
            return Results.Created($"roles/{role.Id}", role);
        }));

        manage.MapGet("/roles/{id:guid}", (Guid id, RoleService service, CancellationToken ct) => Run(async () =>
            await service.GetAsync(id, ct) is { } role ? Results.Ok(role) : NotFound()));

        manage.MapPut("/roles/{id:guid}", (Guid id, RoleInput input, long? revision, RoleService service, CancellationToken ct) => Run(async () =>
            Results.Ok(await service.SaveAsync(input with { Id = id }, revision, ct))));

        manage.MapDelete("/roles/{id:guid}", (Guid id, long? revision, RoleService service, CancellationToken ct) => Run(async () =>
        {
            await service.DeleteAsync(id, revision, ct);
            return Results.NoContent();
        }));

        manage.MapPut("/roles/{id:guid}/rights", (Guid id, RoleRightsInput input, long? revision, RoleService service, CancellationToken ct) => Run(async () =>
            Results.Ok(await service.SetRightsAsync(id, input?.Rights ?? [], revision, ct))));

        manage.MapGet("/people", (string? q, int? page, int? pageSize, PeopleService service, CancellationToken ct) => Run(async () =>
            Results.Ok(await service.ListAsync(new PeopleQuery(q, new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize)), ct))));

        manage.MapPut("/people/{personId:long}/roles", (long personId, PersonRolesInput input, PeopleService service, CancellationToken ct) => Run(async () =>
            Results.Ok(await service.SetRolesAsync(personId, input?.RoleIds ?? [], ct))));

        return api;
    }

    private static IResult NotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "not_found",
        detail: Text.T("rights.Error.RoleNotFound"),
        extensions: new Dictionary<string, object?> { ["code"] = "not_found" });

    // the codes of roles that are a conflict get 409; every other rule answers as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code is "role_standard" or "role_has_members")
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    });
}
