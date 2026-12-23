using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Api.Kernel;

/// <summary>
/// The sending and sharing of a document in the client API (V-11), the same for every type that names a mail template: <see cref="DocumentApi.MapDocumentType"/> mounts
/// it; a module with an API of its own (W-02) calls <see cref="Map"/> itself.
/// </summary>
public static class DispatchApi
{
    /// <summary>
    /// Maps below <c>…/&lt;module&gt;/&lt;segment&gt;/{id}</c>: <c>GET mail</c> (what a mail would be now, <see cref="DispatchProposalDto"/>), <c>POST send</c>
    /// (<see cref="DispatchInput"/>), <c>POST sent</c> (<see cref="MarkSentInput"/>), <c>GET dispatches</c>, <c>GET</c> and <c>POST shares</c> (<see cref="ShareInput"/>) and
    /// <c>DELETE shares/{shareId}</c>. Reading the lists needs the right to read the type, everything else the right to write it; only the latter sees a link, and
    /// only who may see the prices on the paper.
    /// </summary>
    /// <param name="module">The group of the module (<c>…/&lt;module&gt;</c>).</param>
    /// <param name="typeId">The document type.</param>
    public static void Map(RouteGroupBuilder module, string typeId)
    {
        ArgumentNullException.ThrowIfNull(module);
        var types = ((IEndpointRouteBuilder)module).ServiceProvider.GetRequiredService<IDocumentTypes>();
        var type = types.Find(typeId)?.Definition ?? throw new InvalidOperationException($"No installed module declares the document type '{typeId}'.");
        if (type.MailTemplate is null)
        {
            return;
        }

        var group = module.MapGroup("/" + type.ApiSegment + "/{id:guid}");

        group.MapGet("/mail", (Guid id, IDocuments documents, DocumentDispatchService dispatches, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await dispatches.ProposeAsync(id, ct));
        }))
            .RequireRight(type.WritePermission)
            .Produces<DispatchProposalDto>();

        group.MapPost("/send", (Guid id, DispatchInput input, IDocuments documents, DocumentDispatchService dispatches, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await dispatches.SendAsync(id, input, automatic: false, ct));
        }))
            .RequireRight(type.WritePermission)
            .Produces<DispatchDto>();

        group.MapPost("/sent", (Guid id, MarkSentInput input, IDocuments documents, DocumentDispatchService dispatches, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await dispatches.MarkSentAsync(id, input.Channel, input.Note, ct));
        }))
            .RequireRight(type.WritePermission)
            .Produces<DispatchDto>();

        group.MapGet("/dispatches", (Guid id, IDocuments documents, DocumentDispatchService dispatches, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await dispatches.ListAsync(id, ct));
        }))
            .RequireRight(type.ReadPermission)
            .Produces<List<DispatchDto>>();

        group.MapGet("/shares", (Guid id, IDocuments documents, DocumentShareService shares, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await shares.ListAsync(id, ct));
        }))
            .RequireRight(type.ReadPermission)
            .Produces<List<ShareDto>>();

        group.MapPost("/shares", (Guid id, ShareInput input, IDocuments documents, DocumentShareService shares, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Created($"{type.ModuleId}/{type.ApiSegment}/{id}/shares", await shares.CreateAsync(id, input, ct));
        }))
            .RequireRight(type.WritePermission)
            .Produces<ShareDto>(StatusCodes.Status201Created);

        group.MapDelete("/shares/{shareId:guid}", (Guid id, Guid shareId, IDocuments documents, DocumentShareService shares, CancellationToken ct) => CompanyApi.Run(async () =>
        {
            await RequireAsync(documents, id, typeId, ct);
            return Results.Ok(await shares.RevokeAsync(shareId, id, ct));
        }))
            .RequireRight(type.WritePermission)
            .Produces<ShareDto>();
    }

    /// <summary>Stops when <paramref name="id"/> is no document of <paramref name="typeId"/>: one of another type is not found here.</summary>
    private static async Task RequireAsync(IDocuments documents, Guid id, string typeId, CancellationToken ct)
    {
        if (await documents.GetAsync(id, ct) is not { } document || document.TypeId != typeId)
        {
            throw new BizException("not_found", "doc.Error.NotFound");
        }
    }
}
