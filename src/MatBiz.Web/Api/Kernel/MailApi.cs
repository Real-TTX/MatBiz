using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Mail;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The mail service in the client API (K-20), relative to the group <c>/api/apps/v1</c> that K-16 mounts with its key check: the same service
/// as the pages.
/// </summary>
public static class MailApi
{
    /// <summary>
    /// Maps <c>GET mail</c> (the state: <c>available</c>, <c>way</c>, <c>fromAddress</c>), <c>GET mail/deliveries</c> (the log, or with
    /// <c>recordType</c> and <c>recordId</c> the mails of one record) and <c>POST mail/deliveries/{id}/retry</c>.
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/mail", (IMail mail, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await mail.StatusAsync(ct))));

        api.MapGet("/mail/deliveries", (string? recordType, Guid? recordId, MailDeliveryState? state, string? q, int? page, int? pageSize, IMail mail, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            if (!string.IsNullOrWhiteSpace(recordType) && recordId is { } id)
            {
                return Results.Ok(await mail.ForRecordAsync(new RecordRef(recordType.Trim(), id), ct));
            }

            return Results.Ok(await mail.ListAsync(new MailLogQuery(state, q, page ?? 1, pageSize ?? 50), ct));
        }));

        api.MapPost("/mail/deliveries/{id:guid}/retry", (Guid id, IMail mail, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await mail.RetryAsync(id, ct))));

        return api;
    }
}
