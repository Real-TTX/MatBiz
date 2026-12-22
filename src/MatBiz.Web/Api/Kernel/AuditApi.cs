using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The audit log in the client API (K-16 mounts the group <c>/api/apps/v1</c>): <c>GET audit</c> (search, filter, pages) and
/// <c>GET audit/records/{type}/{id}</c> (the history of a record), both with <see cref="KernelRights.AuditRead"/>.
/// </summary>
public static class AuditApi
{
    /// <summary>Maps the endpoints of the audit log on <paramref name="api"/> (the group <c>/api/apps/v1</c>).</summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        // GET audit?q=&source=&kind=&from=&to=&page=&pageSize=
        api.MapGet("/audit", async (
            AuditTrail trail,
            IBizHost host,
            string? q,
            string? source,
            string? kind,
            DateTimeOffset? from,
            DateTimeOffset? to,
            int? page,
            int? pageSize,
            CancellationToken ct) =>
        {
            if (!host.Actor.Has(KernelRights.AuditRead))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var query = new AuditQuery(q, source, kind, from, to, new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize));
            return Results.Ok(await trail.SearchAsync(query, ct));
        });

        api.MapGet("/audit/records/{type}/{id:guid}", async (AuditTrail trail, IBizHost host, string type, Guid id, int? page, int? pageSize, CancellationToken ct) =>
        {
            if (!host.Actor.Has(KernelRights.AuditRead))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            return Results.Ok(await trail.HistoryAsync(new RecordRef(type, id), new PageQuery(page ?? 1, pageSize ?? PageQuery.DefaultPageSize), ct));
        });

        return api;
    }
}
