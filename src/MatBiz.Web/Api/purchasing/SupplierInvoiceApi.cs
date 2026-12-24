using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Files;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Http.Features;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Api.Purchasing;

/// <summary>
/// The API of the invoices and credit notes of suppliers under <c>/api/apps/v1/purchasing</c> (W-04): the endpoints of every document type for both, and what
/// only they have. An upload is <c>multipart/form-data</c> with the field <c>file</c>; the file leaves as it came in, always as an attachment.
/// </summary>
internal static class SupplierInvoiceApi
{
    /// <summary>
    /// Maps <c>invoices</c> and <c>credit-notes</c> (<see cref="DocumentApi.MapDocumentType"/>; actions <c>approve</c>, <c>reject</c>, <c>cancel</c>),
    /// <c>GET invoices</c> (the list of both), <c>GET invoices/summary</c>, <c>POST invoices/import</c>, <c>POST orders/{id}/invoices</c> (body
    /// <see cref="OrderInvoiceInput"/>), <c>GET invoices/{id}/original</c>, <c>GET invoices/{id}/report</c> (of a connected recogniser), <c>GET invoices/{id}/checks</c>, <c>GET/PUT invoices/{id}/match</c> and
    /// <c>POST invoices/{id}/match/propose</c>, <c>GET/POST invoices/{id}/payments</c> and <c>POST invoices/{id}/offset</c>; those from <c>original</c> on for
    /// credit notes too. <c>GET payables</c> is what is open, <c>GET payments</c> (<c>from</c>, <c>to</c>) what was booked, <c>POST payments/{id}/reverse</c> takes
    /// a booking back.
    /// </summary>
    public static void Map(RouteGroupBuilder module)
    {
        DocumentApi.MapDocumentType(module, PurchasingDocuments.Invoice, list: false);
        DocumentApi.MapDocumentType(module, PurchasingDocuments.CreditNote);

        module.MapGet("/invoices", (HttpRequest request, IncomingInvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await invoices.ListAsync(ListRequests.Read(request, invoices.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<PageResult<PurchaseInvoiceListItem>>();

        module.MapGet("/invoices/summary", (IncomingInvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await invoices.SummaryAsync(ct))))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<PurchaseInvoiceSummaryDto>();

        module.MapPost("/invoices/import", (Guid? id, HttpRequest request, IncomingInvoiceService invoices, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            // the web server's limit of a request lies just above the greatest file that can be allowed
            if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            {
                limit.MaxRequestBodySize = KernelFileOptions.RequestLimitBytes;
            }

            var file = request.HasFormContentType ? (await request.ReadFormAsync(ct)).Files.GetFile("file") : null;
            await using var stream = file?.OpenReadStream() ?? Stream.Null;
            var made = await invoices.ImportAsync(new FileUpload(file?.FileName ?? string.Empty, file?.Length ?? 0, stream), id, ct);
            return made.AlreadyThere ? Results.Ok(made) : Results.Created($"purchasing/{SegmentOf(made.Document.TypeId)}/{made.Document.Id}", made);
        }))
            .WithMetadata(new BodyLimit(KernelFileOptions.RequestLimitBytes))
            .RequireRight(PurchasingRights.InvoicesWrite)
            .Produces<InvoiceImportDto>(StatusCodes.Status201Created);

        module.MapPost("/orders/{id:guid}/invoices", (Guid id, OrderInvoiceInput? input, IncomingInvoiceService invoices, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input?.Id,
                async invoice => await documents.GetAsync(invoice, ct) is { TypeId: PurchasingDocuments.Invoice } made ? made : null,
                () => invoices.CreateFromOrderAsync(id, input, ct),
                invoice => "purchasing/invoices/" + invoice.Id)))
            .RequireRight(PurchasingRights.InvoicesWrite)
            .Produces<DocumentDto>(StatusCodes.Status201Created);

        Both(module, PurchasingDocuments.Invoice);
        Both(module, PurchasingDocuments.CreditNote);

        module.MapGet("/payables", (HttpRequest request, PayablesService payables, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await payables.ListAsync(ListRequests.Read(request, payables.ListDefinition(), pageSize: true), ct))))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<PageResult<PayableDto>>();

        module.MapGet("/payments", (DateOnly from, DateOnly to, PayablesService payables, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await payables.PaymentsAsync(from, to, ct))))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<IReadOnlyList<SupplierPaymentDto>>();

        module.MapPost("/payments/{id:guid}/reverse", (Guid id, ReverseInput input, PayablesService payables, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            var made = await payables.ReverseAsync(id, input, ct);
            return Results.Created(PlaceOf(made), made);
        }))
            .RequireRight(PurchasingRights.InvoicesPay)
            .Produces<SupplierPaymentDto>(StatusCodes.Status201Created);
    }

    private static string SegmentOf(string typeId) => typeId == PurchasingDocuments.CreditNote ? "credit-notes" : "invoices";

    private static string PlaceOf(SupplierPaymentDto payment) => $"purchasing/{SegmentOf(payment.TypeId)}/{payment.InvoiceId}/payments";

    /// <summary>What was booked under <paramref name="payment"/> at <paramref name="document"/>; an id that belongs to another one is refused when it is booked.</summary>
    private static async Task<SupplierPaymentDto?> BookedAsync(PayablesService payables, Guid payment, Guid document, CancellationToken ct) =>
        await payables.PaymentAsync(payment, ct) is { } found && found.InvoiceId == document ? found : null;

    /// <summary>What an invoice and a credit note have beside the endpoints of the core.</summary>
    private static void Both(RouteGroupBuilder module, string typeId)
    {
        var group = module.MapGroup("/" + SegmentOf(typeId) + "/{id:guid}");
        async Task<DocumentDto> RequireAsync(IDocuments documents, Guid id, CancellationToken ct) =>
            await documents.GetAsync(id, ct) is { } document && document.TypeId == typeId ? document : throw new BizException("not_found", "purchasing.Error.InvoiceNotFound");

        group.MapGet("/original", (Guid id, HttpContext context, IncomingInvoiceService invoices, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return FileDownload.Result(context, await invoices.OriginalAsync(id, ct) ?? throw new BizException("not_found", "purchasing.Error.NoOriginal"));
        }))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream");

        group.MapGet("/report", (Guid id, HttpContext context, IncomingInvoiceService invoices, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return FileDownload.Result(context, await invoices.ReportAsync(id, ct) ?? throw new BizException("not_found", "purchasing.Error.NoReport"));
        }))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces(StatusCodes.Status200OK, contentType: "application/octet-stream");

        group.MapGet("/checks", (Guid id, IncomingInvoiceService invoices, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return Results.Ok(await invoices.ChecksAsync(id, ct));
        }))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<InvoiceChecksDto>();

        group.MapGet("/payments", (Guid id, PayablesService payables, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return Results.Ok(await payables.GetAsync(id, ct) ?? throw new BizException("not_approved", "purchasing.Error.NotApproved"));
        }))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<SupplierPaymentsDto>();

        group.MapPost("/payments", (Guid id, SupplierPaymentInput input, PayablesService payables, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return await ApiRevision.CreateAsync(input.Id, payment => BookedAsync(payables, payment, id, ct), () => payables.PayAsync(id, input, ct), PlaceOf);
        }))
            .RequireRight(PurchasingRights.InvoicesPay)
            .Produces<SupplierPaymentDto>(StatusCodes.Status201Created);

        group.MapPost("/offset", (Guid id, SupplierOffsetInput input, PayablesService payables, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return await ApiRevision.CreateAsync(input.Id, payment => BookedAsync(payables, payment, id, ct), () => payables.OffsetAsync(id, input, ct), PlaceOf);
        }))
            .RequireRight(PurchasingRights.InvoicesPay)
            .Produces<SupplierPaymentDto>(StatusCodes.Status201Created);

        group.MapGet("/match", (Guid id, InvoiceMatchService matches, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, ct);
            return Results.Ok(await matches.GetAsync(id, ct));
        }))
            .RequireRight(PurchasingRights.InvoicesRead)
            .Produces<InvoiceMatchDto>();

        group.MapPut("/match", (Guid id, InvoiceMatchInput input, InvoiceMatchService matches, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await RequireAsync(documents, id, ct);
                    return Results.Ok(await matches.SetAsync(id, input, ct));
                },
                () => matches.GetAsync(id, ct))))
            .RequireRight(PurchasingRights.InvoicesWrite)
            .Produces<InvoiceMatchDto>();

        group.MapPost("/match/propose", (Guid id, DocumentActionInput? input, InvoiceMatchService matches, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    await RequireAsync(documents, id, ct);
                    return Results.Ok(await matches.ProposeAsync(id, input?.Revision, ct));
                },
                () => matches.GetAsync(id, ct))))
            .RequireRight(PurchasingRights.InvoicesWrite)
            .Produces<InvoiceMatchDto>();
    }
}
