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
        Dunning(module);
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

        module.MapPost("/open-items/{id:guid}/write-off", (Guid id, WriteOffInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.WriteOffAsync(id, input, ct), ct)))
            .RequireRight(PaymentsModule.Manage)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        module.MapPost("/open-items/offset", (OffsetInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.OffsetAsync(input, ct), ct)))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);
    }

    private static void Payments(RouteGroupBuilder module)
    {
        module.MapGet("/payments", (HttpRequest request, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.ListAsync(ListRequests.Read(request, payments.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PageResult<PaymentDto>>();

        module.MapPost("/payments", (PaymentInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.RecordAsync(input, ct), ct)))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        // the items the money is for: ?item=…&item=…; without one every open item of the contact
        module.MapGet("/payments/proposal", (Guid? contact, decimal? amount, DateOnly? date, Guid[]? item, string? currency, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.ProposeAsync(new PaymentProposalQuery(contact, amount, date, item is { Length: > 0 } ? item : null, currency), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PaymentProposalDto>();

        module.MapPost("/payments/refund", (RefundInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.RefundAsync(input, ct), ct)))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        module.MapGet("/payments/{id:guid}", (Guid id, PaymentService payments, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payments.GetAsync(id, ct) ?? throw new BizException("not_found", "payments.Error.NotFound"))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PaymentDto>();

        module.MapPost("/payments/{id:guid}/allocate", (Guid id, AllocateInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.AllocateAsync(id, input, ct), ct)))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        module.MapPost("/payments/{id:guid}/fee", (Guid id, FeeInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, input.Id, () => payments.BookFeeAsync(id, input, ct), ct)))
            .RequireRight(PaymentsModule.Record)
            .Produces<PaymentDto>(StatusCodes.Status201Created);

        // no right here: a write-off is taken back with payments.manage, everything else with payments.record; the service asks for the one of the booking
        module.MapPost("/payments/{id:guid}/reverse", (Guid id, ReverseInput input, PaymentService payments, CancellationToken ct) => CompanyApi.Run(() =>
            BookAsync(payments, null, () => payments.ReverseAsync(id, input, ct), ct)))
            .Produces<PaymentDto>(StatusCodes.Status201Created);
    }

    /// <summary>
    /// Levels, the proposal, the run over what a person confirmed, and its letters. A run sent twice writes nothing the second time: what is dunned is named under <c>leftOut</c>.
    /// </summary>
    private static void Dunning(RouteGroupBuilder module)
    {
        module.MapGet("/dunning/levels", (DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.LevelsAsync(ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<DunningLevelsDto>();

        module.MapPut("/dunning/levels", (DunningLevelsDto input, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.SaveLevelsAsync(input.Levels ?? [], input.Revision, ct))))
            .RequireRight(PaymentsModule.Manage)
            .Produces<DunningLevelsDto>();

        module.MapGet("/dunning/proposal", (DateOnly? asOf, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.ProposeAsync(asOf, ct))))
            .RequireRight(PaymentsModule.Dunning)
            .Produces<DunningProposalDto>();

        module.MapPost("/dunning/runs", (DunningSelection input, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.RunAsync(input, ct))))
            .RequireRight(PaymentsModule.Dunning)
            .Produces<DunningRunDto>();

        module.MapGet("/dunning/notices", (HttpRequest request, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.NoticesAsync(ListRequests.Read(request, dunning.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PaymentsModule.Read)
            .Produces<PageResult<DunningNoticeDto>>();

        module.MapGet("/dunning/notices/{id:guid}", (Guid id, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.NoticeAsync(id, ct) ?? throw NoNotice())))
            .RequireRight(PaymentsModule.Read)
            .Produces<DunningNoticeDetailDto>();

        module.MapGet("/dunning/notices/{id:guid}/pdf", (Guid id, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            await dunning.NoticePdfAsync(id, ct) is { } file ? Results.File(file.Content, file.ContentType, file.FileName) : throw NoNotice()))
            .RequireRight(PaymentsModule.Read)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        module.MapPost("/dunning/notices/{id:guid}/send", (Guid id, DunningMailInput input, DunningService dunning, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await dunning.SendAsync(id, input, ct))))
            .RequireRight(PaymentsModule.Dunning)
            .Produces<DunningNoticeDetailDto>();
    }

    private static BizException NoNotice() => new("not_found", "payments.Error.NoticeNotFound");

    /// <summary>Answers a booking with 201 and its address; one whose id is there already (a call that came twice) with 200 and what was booked then.</summary>
    private static async Task<IResult> BookAsync(PaymentService payments, Guid? id, Func<Task<PaymentDto>> book, CancellationToken ct)
    {
        try
        {
            var payment = await book();
            return Results.Created("/api/apps/v1/payments/payments/" + payment.Id.ToString("D"), payment);
        }
        catch (BizException ex) when (ex.Code == "id_taken")
        {
            if (await payments.GetAsync(id!.Value, ct) is { } known)
            {
                return Results.Ok(known);
            }

            throw;
        }
    }
}
