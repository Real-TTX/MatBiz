using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;

namespace MatBiz.Web.Api.Payments;

/// <summary>
/// The API of open items, payments and dunning under <c>/api/apps/v1/payments</c>. A booking is never changed or deleted: what is wrong is taken back with
/// <c>POST payments/{id}/reverse</c> and booked anew. The services check the rights; <c>RequireRight</c> only turns a caller away early.
/// </summary>
public sealed class PaymentsApi : IModuleApi
{
    public string ModuleId => ModuleIds.Payments;

    public void Map(RouteGroupBuilder module)
    {
        ArgumentNullException.ThrowIfNull(module);
        Items(module);
        Payments(module);
    }

    private static void Items(RouteGroupBuilder module)
    {
        module.MapGet("/open-items", (HttpRequest request, OpenItemService items, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await items.ListAsync(ListRequests.Read(request, items.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PageResult<OpenItemDto>>();

        module.MapGet("/open-items/summary", (Guid? contact, OpenItemService items, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await items.SummaryAsync(contact, ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<OpenItemSummaryDto>();

        module.MapGet("/open-items/{id:guid}", (Guid id, OpenItemService items, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await items.GetAsync(id, ct) ?? throw new BizException("not_found", "payments.Error.ItemNotFound"))))
            .RequireRight(PaymentsModule.Read)
            .Produces<OpenItemDetailDto>();

        module.MapGet("/open-items/of/{documentId:guid}", (Guid documentId, OpenItemService items, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await items.ForDocumentAsync(documentId, ct) ?? throw new BizException("not_found", "payments.Error.ItemNotFound"))))
            .RequireRight(PaymentsModule.Read)
            .Produces<OpenItemDetailDto>();

        module.MapPut("/open-items/{id:guid}/block", (Guid id, DunningBlockInput input, OpenItemService items, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await items.SetBlockAsync(id, input, ct))))
            .RequireRight(PaymentsModule.Manage)
            .Produces<OpenItemDetailDto>();

        module.MapPost("/open-items/{id:guid}/write-off", (Guid id, WriteOffInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.WriteOffAsync(id, input, ct))))
            .RequireRight(PaymentsModule.Manage)
            .Produces<PaymentDto>();

        module.MapPost("/open-items/offset", (OffsetInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.OffsetAsync(input, ct))))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>();
    }

    private static void Payments(RouteGroupBuilder module)
    {
        module.MapGet("/payments", (HttpRequest request, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.ListAsync(ListRequests.Read(request, payments.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PageResult<PaymentDto>>();

        module.MapPost("/payments", (PaymentInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var payment = await payments.RecordAsync(input, ct);
            return Results.Created($"payments/{payment.Id}", payment);
        }))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        // the items the money is for: ?item=…&item=…; without one every open item of the contact
        module.MapGet("/payments/proposal", (Guid? contact, decimal? amount, DateOnly? date, Guid[]? item, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.ProposeAsync(new PaymentProposalQuery(contact, amount, date, item is { Length: > 0 } ? item : null), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PaymentProposalDto>();

        module.MapPost("/payments/refund", (RefundInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var payment = await payments.RefundAsync(input, ct);
            return Results.Created($"payments/{payment.Id}", payment);
        }))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        module.MapGet("/payments/{id:guid}", (Guid id, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.GetAsync(id, ct) ?? throw new BizException("not_found", "payments.Error.NotFound"))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PaymentDto>();

        module.MapPost("/payments/{id:guid}/allocate", (Guid id, AllocateInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.AllocateAsync(id, input, ct))))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>();

        module.MapPost("/payments/{id:guid}/reverse", (Guid id, ReverseInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.ReverseAsync(id, input, ct))))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>();
    }
}
