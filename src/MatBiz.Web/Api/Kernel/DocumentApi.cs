using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The client API of the document core (V-04). <see cref="Map"/> mounts the payment terms of the company in <c>/api/apps/v1</c>;
/// <see cref="MapDocumentType"/> is what a module calls in its <c>IModuleApi</c> to mount the endpoints of one of its document types under
/// <c>/api/apps/v1/&lt;module&gt;/&lt;segment&gt;</c>, all over <see cref="IDocuments"/>. Actions run only through
/// <c>POST …/{id}/actions/{action}</c>; which are allowed now says <c>DocumentDto.Actions</c>.
/// </summary>
public static class DocumentApi
{
    /// <summary>
    /// Maps <c>GET payment-terms</c> (every member), <c>PUT payment-terms</c> (body <see cref="PaymentTermInput"/> with its <c>id</c> and
    /// <c>revision</c>; creates when the id is new) and <c>DELETE payment-terms/{id}</c> (both with <c>kernel.company.manage</c>).
    /// </summary>
    public static RouteGroupBuilder Map(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapGet("/payment-terms", (IPaymentTerms terms, CancellationToken ct) => CompanyApi.Run(async () => Results.Ok(await terms.ListAsync(ct))))
            .Produces<List<PaymentTermDto>>();

        api.MapPut("/payment-terms", (PaymentTermInput input, IPaymentTerms terms, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () => Results.Ok(await terms.SaveAsync(input, input.Revision, ct)),
                async () => (await terms.ListAsync(ct)).FirstOrDefault(t => t.Id == input.Id))))
            .Produces<PaymentTermDto>();

        api.MapDelete("/payment-terms/{id:guid}", (Guid id, IPaymentTerms terms, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await terms.DeleteAsync(id, ct);
            return Results.NoContent();
        }));

        return api;
    }

    /// <summary>
    /// Maps the endpoints of the document type <paramref name="typeId"/> into the group of its module (<paramref name="module"/>, already
    /// <c>…/&lt;module&gt;</c>), below its <c>ApiSegment</c>:
    /// <c>GET</c> (list: <c>q</c>, <c>state</c>, <c>phase</c>, <c>contact</c>, <c>from</c>, <c>to</c>, <c>page</c>, <c>pageSize</c>), <c>POST</c>
    /// (create a draft), <c>POST calculate</c>, <c>GET/PUT/DELETE {id}</c> (<c>PUT</c> and <c>DELETE</c> with the <c>revision</c> in the body),
    /// <c>POST {id}/actions/{action}</c> (body <see cref="DocumentActionInput"/>), <c>POST {id}/counter</c> (<see cref="CounterInput"/>),
    /// <c>POST from</c> (<see cref="SuccessorInput"/>; the type is this one), <c>GET {id}/chain</c> and <c>GET {id}/open-quantities?target=</c>;
    /// and what helps to write one (V-05, nothing is saved): <c>POST prepare</c> (<see cref="PrepareInput"/> → <see cref="DocumentInput"/>, with
    /// <paramref name="defaults"/>, asked for every request: a module reads them from its settings), <c>POST line</c> (<see cref="LineRequest"/> → <see cref="DocumentLineInput"/>) and <c>POST price-mode</c>
    /// (<see cref="PriceModeInput"/> → <see cref="PriceModeResult"/>), all three with the right to write the type. A module with a list of its own
    /// under the same address (V-09: invoices and credit notes in one) says <paramref name="list"/> false; one whose documents mostly lead to one other
    /// type (W-02: an order to its delivery notes) names it as <paramref name="openFor"/>: what <c>open-quantities</c> means without a <c>target</c>.
    /// A type that names a mail template also gets its sending and sharing (V-11, <see cref="DispatchApi"/>).
    /// </summary>
    /// <exception cref="InvalidOperationException">No installed module declares <paramref name="typeId"/>, or it belongs to another module.</exception>
    public static RouteGroupBuilder MapDocumentType(RouteGroupBuilder module, string typeId, Func<IServiceProvider, DocumentDefaults>? defaults = null, bool list = true, string? openFor = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(typeId);
        var types = ((IEndpointRouteBuilder)module).ServiceProvider.GetRequiredService<IDocumentTypes>();
        var type = types.Find(typeId)?.Definition
            ?? throw new InvalidOperationException($"No installed module declares the document type '{typeId}'.");
        var group = module.MapGroup("/" + type.ApiSegment);

        if (list)
        {
            group.MapGet(string.Empty, (string? q, string? state, DocumentPhase? phase, Guid? contact, DateOnly? from, DateOnly? to, int? page, int? pageSize, IDocuments documents, CancellationToken ct) =>
                CompanyApi.Run(async () => Results.Ok(await documents.ListAsync(
                    new DocumentQuery(typeId, q, state, phase, contact, from, to, new PageQuery(page ?? 1, Math.Min(pageSize ?? PageQuery.DefaultPageSize, 200))), ct))))
                .RequireRight(type.ReadPermission)
                .Produces<DocumentPage>();
        }

        group.MapPost(string.Empty, (DocumentInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(input.Id, id => OfTypeAsync(documents, id, typeId, ct), () => documents.CreateAsync(typeId, input, ct), d => $"{type.ModuleId}/{type.ApiSegment}/{d.Id}")))
            .RequireRight(type.WritePermission)
            .Produces<DocumentDto>(StatusCodes.Status201Created);

        group.MapPost("/calculate", (DocumentInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await documents.CalculateAsync(typeId, input, ct))))
            .RequireRight(type.WritePermission)
            .Produces<DocumentDto>();

        group.MapGet("/{id:guid}", (Guid id, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound())))
            .RequireRight(type.ReadPermission)
            .Produces<DocumentDto>();

        group.MapPut("/{id:guid}", (Guid id, DocumentInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
                    return Results.Ok(await documents.UpdateAsync(id, input, input.Revision, ct));
                },
                () => OfTypeAsync(documents, id, typeId, ct))))
            .RequireRight(type.WritePermission)
            .Produces<DocumentDto>();

        group.MapDelete("/{id:guid}", (Guid id, [FromBody] DocumentActionInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
                    await documents.DeleteDraftAsync(id, input.Revision, ct);
                    return Results.NoContent();
                },
                () => OfTypeAsync(documents, id, typeId, ct))))
            .RequireRight(type.DeletePermission);

        group.MapPost("/{id:guid}/actions/{action}", (Guid id, string action, DocumentActionInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.ChangeAsync(
                async () =>
                {
                    _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
                    return Results.Ok(await documents.TransitionAsync(id, action, input.Revision, input.Reason, ct));
                },
                () => OfTypeAsync(documents, id, typeId, ct))))
            .RequireRight(type.ReadPermission)
            .Produces<DocumentDto>();

        // the counter document may be of a type of its own (a credit note to an invoice): it is found and lives there
        var counterType = types.Find(type.CounterTypeId)?.Definition ?? type;
        group.MapPost("/{id:guid}/counter", (Guid id, CounterInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            return await ApiRevision.CreateAsync(
                input.Id,
                async counterId => await OfTypeAsync(documents, counterId, counterType.Id, ct) is { } counter && counter.CounterOfId == id ? counter : null,
                () => documents.CreateCounterAsync(id, input, ct),
                d => $"{counterType.ModuleId}/{counterType.ApiSegment}/{d.Id}");
        }))
            .RequireRight(type.IssuePermission)
            .Produces<DocumentDto>(StatusCodes.Status201Created);

        group.MapPost("/from", (SuccessorInput input, IDocuments documents, CancellationToken ct) => CompanyApi.Run(() =>
            ApiRevision.CreateAsync(
                input.Id,
                id => OfTypeAsync(documents, id, typeId, ct),
                () => documents.CreateSuccessorAsync(input with { TypeId = typeId }, ct),
                d => $"{type.ModuleId}/{type.ApiSegment}/{d.Id}")))
            .RequireRight(type.WritePermission)
            .Produces<DocumentDto>(StatusCodes.Status201Created);

        // V-05: what helps to write a document, without saving anything
        group.MapPost("/prepare", (PrepareInput input, IDocumentEditor editor, IServiceProvider services, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await editor.PrepareAsync(typeId, input, defaults?.Invoke(services), ct))))
            .RequireRight(type.WritePermission)
            .Produces<DocumentInput>();

        group.MapPost("/line", (LineRequest input, IDocumentEditor editor, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await editor.ResolveLineAsync(typeId, input.Input, input.ItemId, input.Quantity, input.UnitPrice, ct))))
            .RequireRight(type.WritePermission)
            .Produces<DocumentLineInput>();

        group.MapPost("/price-mode", (PriceModeInput input, IDocumentEditor editor, CancellationToken ct) => CompanyApi.Run(async () =>
            Results.Ok(await editor.SwitchPriceModeAsync(typeId, input.Input, input.PriceMode, ct))))
            .RequireRight(type.WritePermission)
            .Produces<PriceModeResult>();

        group.MapGet("/{id:guid}/chain", (Guid id, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            return Results.Ok(await documents.ChainAsync(id, ct));
        }))
            .RequireRight(type.ReadPermission)
            .Produces<DocumentChainDto>();

        group.MapGet("/{id:guid}/open-quantities", (Guid id, string? target, IDocuments documents, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            var wanted = string.IsNullOrWhiteSpace(target) ? openFor : target;
            return Results.Ok(await documents.OpenQuantitiesAsync(id, wanted ?? throw new BizException("required", "doc.Error.TargetRequired") { Field = "target" }, ct));
        }))
            .RequireRight(type.ReadPermission)
            .Produces<List<DocumentOpenQuantity>>();

        MapOutput(group, typeId, type.ReadPermission);
        DispatchApi.Map(module, typeId);
        return group;
    }

    /// <summary>
    /// V-07: <c>GET {id}/pdf</c> (a draft drawn fresh with its stamp, an issued document the PDF stored at its issue; a ZUGFeRD e-invoice is a
    /// PDF/A-3 with its XML), V-08: <c>GET {id}/xml</c> (the XML of the e-invoice), <c>GET {id}/preview?page=&amp;dpi=</c>
    /// (a page as PNG, header <c>X-Page-Count</c>) and <c>GET {id}/files</c> (what is stored with it), all over <see cref="IDocumentOutput"/>.
    /// </summary>
    private static void MapOutput(RouteGroupBuilder group, string typeId, string readPermission)
    {
        group.MapGet("/{id:guid}/pdf", (Guid id, IDocuments documents, IDocumentOutput output, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            var file = await output.PdfAsync(id, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }))
            .RequireRight(readPermission)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        group.MapGet("/{id:guid}/preview", (Guid id, int? page, int? dpi, HttpResponse response, IDocuments documents, IDocumentOutput output, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            var preview = await output.PreviewAsync(id, page ?? 1, dpi ?? 110, ct);
            response.Headers["X-Page-Count"] = preview.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Results.File(preview.Content, "image/png");
        }))
            .RequireRight(readPermission)
            .Produces(StatusCodes.Status200OK, contentType: "image/png");

        // V-08: the XML of the e-invoice stored at the issue (no_einvoice for a draft and a document without one)
        group.MapGet("/{id:guid}/xml", (Guid id, IDocuments documents, IDocumentOutput output, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            var file = await output.XmlAsync(id, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        }))
            .RequireRight(readPermission)
            .Produces(StatusCodes.Status200OK, contentType: EInvoiceFormats.ContentType);

        group.MapGet("/{id:guid}/files", (Guid id, IDocuments documents, IDocumentOutput output, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            _ = await OfTypeAsync(documents, id, typeId, ct) ?? throw NotFound();
            return Results.Ok(await output.ArtifactsAsync(id, ct));
        }))
            .RequireRight(readPermission)
            .Produces<List<DocumentArtifactDto>>();
    }

    /// <summary>The document <paramref name="id"/> when it is of <paramref name="typeId"/>; null otherwise.</summary>
    private static async Task<DocumentDto?> OfTypeAsync(IDocuments documents, Guid id, string typeId, CancellationToken ct) =>
        await documents.GetAsync(id, ct) is { } document && document.TypeId == typeId ? document : null;

    private static BizException NotFound() => new("not_found", "doc.Error.NotFound");
}
