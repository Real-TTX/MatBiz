using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The documents as the sending and the sharing see them (V-11): the right of the one who acts is checked here, then the document and its files are read as the
/// system, because what the customer gets does not depend on what the sender may see.
/// </summary>
internal sealed class DispatchDocuments(
    IBizHost host, KernelDbContext db, IDocumentTypes types, IDocuments documents, DocumentOutput output, IContactReader contacts, SharedPictures pictures)
{
    /// <summary>The content type of the PDF.</summary>
    public const string Pdf = "application/pdf";

    /// <summary>The company of the one who acts.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long RequireCompany() => host.Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>
    /// The type of the document <paramref name="appId"/> for one who may read it and, with <paramref name="write"/>, write it.
    /// </summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>.</exception>
    public async Task<DocumentTypeDefinition> TypeAsync(Guid appId, bool write, CancellationToken ct)
    {
        var company = RequireCompany();
        var typeId = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == appId).Select(d => d.TypeId).FirstOrDefaultAsync(ct) ?? throw DocumentService.NotFound();
        var type = types.Require(typeId, company).Definition;
        host.Actor.Demand(type.ReadPermission);
        if (write)
        {
            host.Actor.Demand(type.WritePermission);
        }

        return type;
    }

    /// <summary>The document <paramref name="appId"/> and its type when the one who acts may send and share it and there is something to send: it is issued and holds.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>, <c>not_sendable</c>, <c>document_not_issued</c>, <c>document_cancelled</c>.</exception>
    public async Task<(DocumentDto Document, DocumentTypeDefinition Type)> SendableAsync(Guid appId, CancellationToken ct)
    {
        var type = await TypeAsync(appId, write: true, ct);
        if (type.MailTemplate is null)
        {
            throw new BizException("not_sendable", "dispatch.Error.NotSendable");
        }

        var document = await ReadAsync(appId, ct) ?? throw DocumentService.NotFound();
        RequireIssued(document.Phase, document.IssuedAt);
        return (document, type);
    }

    /// <summary>
    /// Whether the paper stored for the document shows prices the one who acts may not see (a delivery note with the prices of its order, W-02): they get no link to it and
    /// send it to nobody but the customer. What counts is the stored paper, not what the setting says today.
    /// </summary>
    public async Task<bool> HidesPricesAsync(Guid appId, DocumentTypeDefinition type, CancellationToken ct) =>
        !type.ReadsPaperPrices(host.Actor) && await output.ShowsPricesAsync(appId, ct);

    /// <summary>Refuses a draft and a document that was cancelled.</summary>
    public static void RequireIssued(DocumentPhase phase, DateTime? issuedAt)
    {
        if (phase == DocumentPhase.Cancelled)
        {
            throw new BizException("document_cancelled", "dispatch.Error.Cancelled");
        }

        if (phase != DocumentPhase.Issued || issuedAt is null)
        {
            throw new BizException("document_not_issued", "dispatch.Error.NotIssued");
        }
    }

    /// <summary>The document as it is stored, read as the system: the caller has checked what the one who acts may do.</summary>
    public async Task<DocumentDto?> ReadAsync(Guid appId, CancellationToken ct)
    {
        using var system = host.RunAs(BizActor.System(RequireCompany()));
        return await documents.GetAsync(appId, ct);
    }

    /// <summary>
    /// Holds the row of the document until the transaction ends: two people (or two clicks) send one after the other, and the news of a mail waits for the one
    /// who sends it.
    /// </summary>
    /// <returns>The document, tracked; null when it is gone.</returns>
    public async Task<Document?> HoldAsync(Guid appId, CancellationToken ct)
    {
#pragma warning disable EF1003 // the schema is no input
        await db.Database.ExecuteSqlRawAsync(
            "SELECT 1 FROM \"" + db.DatabaseSchema + "\".\"Document\" WHERE \"AppId\" = {0} AND \"CompanyId\" = {1} FOR UPDATE",
            [appId, RequireCompany()],
            ct);
#pragma warning restore EF1003
        return await db.Set<Document>().FirstOrDefaultAsync(d => d.AppId == appId, ct);
    }

    /// <summary>
    /// What the customer gets, as it was stored at the issue: the PDF (a ZUGFeRD e-invoice carries its XML); of an XRechnung the XML first, which is the
    /// invoice, and the PDF as the copy to read.
    /// </summary>
    public async Task<IReadOnlyList<DocumentFile>> FilesAsync(DocumentDto document, CancellationToken ct)
    {
        using var system = host.RunAs(BizActor.System(RequireCompany()));
        var pdf = Named(await output.PdfAsync(document.Id, ct));
        return document.EInvoiceFormat == EInvoiceFormat.XRechnung ? [Named(await output.XmlAsync(document.Id, ct)), pdf] : [pdf];
    }

    /// <summary>The PDF or the XML of a document for a reader.</summary>
    public async Task<DocumentFile> FileAsync(Guid appId, bool xml, CancellationToken ct)
    {
        using var system = host.RunAs(BizActor.System(RequireCompany()));
        return Named(xml ? await output.XmlAsync(appId, ct) : await output.PdfAsync(appId, ct));
    }

    /// <summary>
    /// The first pages (<see cref="DocumentShareService.SharedPages"/>) of the paper of an issued document as pictures, and how many it has: drawn once
    /// (<see cref="SharedPictures"/>). The caller has checked the link.
    /// </summary>
    /// <exception cref="BizException"><c>not_found</c>: nothing is stored.</exception>
    public async Task<PageImages> PicturesAsync(Guid appId, int dpi, CancellationToken ct)
    {
        using var system = host.RunAs(BizActor.System(RequireCompany()));
        return await pictures.GetAsync(
            await output.StoredHashAsync(appId, ct),
            dpi,
            async stop =>
            {
                var (document, stationery) = await output.StoredAsync(appId, stop);
                return DocumentPdf.RenderPages(document, stationery, DocumentShareService.SharedPages, dpi, stop);
            },
            ct);
    }

    /// <summary>Names, sizes and hashes of <see cref="FilesAsync"/>, without reading the bytes.</summary>
    public async Task<IReadOnlyList<DispatchAttachmentDto>> AttachmentsAsync(DocumentDto document, CancellationToken ct)
    {
        using var system = host.RunAs(BizActor.System(RequireCompany()));
        var stored = await output.ArtifactsAsync(document.Id, ct);
        DispatchAttachmentDto[] Of(DocumentArtifactKind kind, string contentType) =>
            [.. stored.Where(a => a.Kind == kind).Take(1).Select(a => new DispatchAttachmentDto(FileName(a.FileName), contentType, a.Length, a.Sha256))];

        return document.EInvoiceFormat == EInvoiceFormat.XRechnung
            ? [.. Of(DocumentArtifactKind.Xml, EInvoiceFormats.ContentType), .. Of(DocumentArtifactKind.Pdf, Pdf)]
            : Of(DocumentArtifactKind.Pdf, Pdf);
    }

    /// <summary>
    /// Where the document goes: the address on it (for what is to be paid the one for invoices first), else the one its contact has today; null for none.
    /// </summary>
    public async Task<string?> RecipientAsync(DocumentDto document, DocumentTypeDefinition type, CancellationToken ct)
    {
        string? Of(string? general, string? invoices) => type.SupportsEInvoice || type.HasDueDate ? Clean(invoices) ?? Clean(general) : Clean(general) ?? Clean(invoices);
        if (Of(document.Contact?.Email, document.Contact?.InvoiceEmail) is { } known || document.ContactId is not { } contact)
        {
            return Of(document.Contact?.Email, document.Contact?.InvoiceEmail);
        }

        using var system = host.RunAs(BizActor.System(RequireCompany()));
        return await contacts.SnapshotAsync(contact, null, ct) is { } today ? Of(today.Email, today.InvoiceEmail) : null;
    }

    /// <summary>The name of a file in a mail: no blanks, so no mail program and no portal breaks it.</summary>
    internal static string FileName(string stored) => string.Join('-', stored.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    internal static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DocumentFile Named(DocumentFile file) => file with { FileName = FileName(file.FileName) };
}
