using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Texts;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// Value lists and custom fields in the client API (K-10), relative to the group <c>/api/apps/v1</c> that K-16 builds and mounts every file of
/// <c>Api/Kernel</c> on: the same services as the pages <c>/Settings/Lookups</c> and <c>/Settings/Fields</c>. Every member of the company reads
/// (the client needs definitions and values for its forms); changing needs <c>kernel.lookups.manage</c> or <c>kernel.fields.manage</c>.
/// </summary>
public static class FieldsApi
{
    /// <summary>
    /// Maps <c>GET lookups</c>, <c>GET lookups/{list}</c>, <c>POST lookups/{list}</c> (a new value), <c>PUT lookups/{list}/{key}</c>,
    /// <c>GET fields</c> (the kinds of record), <c>GET fields/{recordType}</c>, <c>POST fields/{recordType}</c> and
    /// <c>PUT fields/{recordType}/{key}</c> (<c>?revision=</c>). Problems: 403 <c>forbidden</c>, 404 <c>not_found</c>/<c>no_company</c>,
    /// 409 <c>type_fixed</c>, <c>key_taken</c>, <c>conflict</c>, else 422 with <c>code</c> and <c>field</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/lookups", (LookupService lookups, CancellationToken ct) => Run(async () => Results.Ok(await lookups.ListsAsync(ct))));

        api.MapGet("/lookups/{list}", (string list, LookupService lookups, CancellationToken ct) => Run(async () =>
            await lookups.GetListAsync(list, ct) is { } found ? Results.Ok(found) : NotFound()));

        api.MapPost("/lookups/{list}", (string list, LookupValueInput input, LookupService lookups, CancellationToken ct) => Run(async () =>
        {
            var value = await lookups.SaveValueAsync(list, input with { Key = null }, ct);
            return Results.Created($"lookups/{Uri.EscapeDataString(list)}/{value.Key}", value);
        }));

        api.MapPut("/lookups/{list}/{key}", (string list, string key, LookupValueInput input, LookupService lookups, CancellationToken ct) => Run(async () =>
            Results.Ok(await lookups.SaveValueAsync(list, input with { Key = key }, ct))));

        api.MapGet("/fields", (CustomFieldService fields, CancellationToken ct) => Run(async () => Results.Ok(await fields.TargetsAsync(ct))));

        api.MapGet("/fields/{recordType}", (string recordType, CustomFieldService fields, CancellationToken ct) => Run(async () =>
            (await fields.TargetsAsync(ct)).Any(t => t.Type == recordType) ? Results.Ok(await fields.ListAsync(recordType, ct)) : NotFound()));

        api.MapPost("/fields/{recordType}", (string recordType, CustomFieldInput input, CustomFieldService fields, CancellationToken ct) => Run(async () =>
        {
            var field = await fields.SaveAsync(input with { Id = null, RecordType = recordType }, revision: null, ct);
            return Results.Created($"fields/{Uri.EscapeDataString(recordType)}/{field.Key}", field);
        }));

        api.MapPut("/fields/{recordType}/{key}", (string recordType, string key, CustomFieldInput input, long? revision, CustomFieldService fields, CancellationToken ct) => Run(async () =>
        {
            var current = await fields.FindAsync(recordType, key, ct);
            return current is null
                ? NotFound()
                : Results.Ok(await fields.SaveAsync(input with { Id = current.Id, RecordType = recordType, Key = current.Key }, revision, ct));
        }));

        return api;
    }

    private static IResult NotFound() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "not_found",
        detail: Text.T("fields.Error.NotFound"),
        extensions: new Dictionary<string, object?> { ["code"] = "not_found" });

    // a fixed type and a taken key are conflicts with what is stored; every other rule answers as in the rest of the kernel's API
    private static Task<IResult> Run(Func<Task<IResult>> action) => CompanyApi.Run(async () =>
    {
        try
        {
            return await action();
        }
        catch (BizException ex) when (ex.Code is "type_fixed" or "key_taken")
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: ex.Code,
                detail: Text.T(ex.TextKey, [.. ex.Args]),
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code, ["field"] = ex.Field });
        }
    });
}
