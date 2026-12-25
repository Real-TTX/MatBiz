using MatBiz.Contracts.Documents;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// The paper of the documents (V-07) and their e-invoice (V-08): a draft is drawn fresh with the stamp "ENTWURF"; an issued document gives the PDF stored at its issue, and
/// its page images are drawn from the print model stored with it, never from today's stationery. Every method checks the right to read the
/// document type at the one who acts (<c>forbidden</c>) and whether its module is on (<c>module_off</c>). Bytes only: the page or the API sets
/// file name and headers.
/// </summary>
public interface IDocumentOutput
{
    /// <summary>The lowest resolution of a page image.</summary>
    public const int MinDpi = 72;

    /// <summary>The highest resolution of a page image (for printing in the client).</summary>
    public const int MaxDpi = 300;

    /// <summary>The last page there is an image of; the PDF has them all.</summary>
    public const int MaxPreviewPages = 100;

    /// <summary>The PDF of the document.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>forbidden</c>, <c>module_off</c>.</exception>
    Task<DocumentFile> PdfAsync(Guid appId, CancellationToken ct = default);

    /// <summary>Page <paramref name="page"/> (from 1, at most <see cref="MaxPreviewPages"/>) of the document as PNG in <paramref name="dpi"/> (72 to 300).</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>forbidden</c>, <c>module_off</c>, at the field <c>page</c> or <c>dpi</c> <c>invalid</c>.</exception>
    Task<DocumentPreview> PreviewAsync(Guid appId, int page = 1, int dpi = 110, CancellationToken ct = default);

    /// <summary>The XML of the e-invoice stored at the issue (V-08): the record to keep, the same bytes on every call.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>forbidden</c>, <c>module_off</c>; <c>no_einvoice</c> for a draft and a document issued without e-invoice.</exception>
    Task<DocumentFile> XmlAsync(Guid appId, CancellationToken ct = default);

    /// <summary>The files stored with the document (none for a draft): the PDF, the print model and the XML of an e-invoice, each with kind, profile and hash.</summary>
    /// <exception cref="Contracts.BizException"><c>not_found</c>, <c>forbidden</c>, <c>module_off</c>.</exception>
    Task<IReadOnlyList<DocumentArtifactDto>> ArtifactsAsync(Guid appId, CancellationToken ct = default);

    /// <summary>Which of these issued documents have no PDF stored. It says nothing else about them, so it asks for no right.</summary>
    Task<IReadOnlySet<Guid>> WithoutPdfAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default);
}
