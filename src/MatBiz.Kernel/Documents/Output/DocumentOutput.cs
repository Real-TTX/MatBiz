using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Rendering;
using MatBiz.Rendering.EInvoicing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Output;

/// <summary>
/// What is stored as <see cref="DocumentArtifactKind.PrintModel"/>: the print model and the letterhead of the day of issue, the logo by its hash
/// (its bytes once per content in <c>kernel.PrintAsset</c>).
/// </summary>
/// <param name="Version">The version of this form (1).</param>
/// <param name="Document">The document as it was printed.</param>
/// <param name="Stationery">The letterhead without the bytes of the logo.</param>
/// <param name="LogoSha256">The hash of the logo; null for none.</param>
/// <param name="LogoIsSvg">Whether the logo is an SVG.</param>
internal sealed record StoredPrintModel(int Version, PrintDocument Document, PrintStationery Stationery, string? LogoSha256, bool LogoIsSvg)
{
    public const int CurrentVersion = 1;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.General);
}

/// <summary>Names of the files of a document.</summary>
internal static class DocumentFileNames
{
    /// <summary><c>Rechnung RE-2026-0042.pdf</c>; a draft: <c>Rechnung ENTWURF.pdf</c>. Characters a file system refuses become a dash.</summary>
    public static string Of(PrintDocument document, string extension) => Of(document.Title, document.Number, document.Language, extension);

    /// <summary>The name of a file of the document titled <paramref name="title"/> with <paramref name="number"/> (null: a draft) in <paramref name="language"/>.</summary>
    public static string Of(string title, string? number, string? language, string extension)
    {
        var stem = $"{title} {number ?? PrintLabels.For(language).Draft}".Trim();
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string([.. stem.Select(c => invalid.Contains(c) || char.IsControl(c) ? '-' : c)]);
        clean = clean.Length > DocumentArtifact.FileNameLength - 10 ? clean[..(DocumentArtifact.FileNameLength - 10)] : clean;
        return (clean.Length == 0 ? "document" : clean) + extension;
    }
}

/// <summary><see cref="IDocumentOutput"/> over <see cref="IDocuments"/> (rights, module), <see cref="PrintDocumentBuilder"/> and the stored files.</summary>
internal sealed class DocumentOutput(IBizHost host, IDocuments documents, IDocumentOrigins origins, IDocumentTypes types, PrintDocumentBuilder builder, KernelDbContext db) : IDocumentOutput
{
    public const string PdfType = "application/pdf";

    /// <summary>The code of a document without an e-invoice (a draft, or issued without one).</summary>
    public const string NoEInvoiceCode = "no_einvoice";

    public async Task<DocumentFile> PdfAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await ReadAsync(appId, ct);
        if (TypeOf(document).IsReceived)
        {
            throw NoFile();
        }

        if (NeverIssued(document))
        {
            var model = await DraftAsync(document, ct);
            return Drawn(model.Document, model.Stationery);
        }

        if (!TypeOf(document).ReadsPaperPrices(host.Actor) && await StoredAsync(appId, ct) is { Document.ShowPrices: true } stored)
        {
            // the stored paper shows prices (a setting of the type) this person may not see: the same paper without them, drawn from the stored model
            return Drawn(WithoutPrices(stored.Document), stored.Stationery);
        }

        var pdf = await ArtifactAsync(appId, DocumentArtifactKind.Pdf, ct) ?? throw NoFile();
        return new DocumentFile(pdf.FileName, pdf.ContentType, pdf.Content, pdf.Sha256);
    }

    public async Task<DocumentFile> XmlAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await ReadAsync(appId, ct);
        var xml = document.Phase == DocumentPhase.Draft
            ? null
            : await db.Set<DocumentArtifact>().AsNoTracking().FirstOrDefaultAsync(a => a.DocumentAppId == appId && a.Kind == DocumentArtifactKind.Xml, ct);
        return xml is null
            ? throw new BizException(NoEInvoiceCode, "doc.Error.NoEInvoice")
            : new DocumentFile(xml.FileName, xml.ContentType, xml.Content, xml.Sha256);
    }

    public async Task<DocumentPreview> PreviewAsync(Guid appId, int page = 1, int dpi = 110, CancellationToken ct = default)
    {
        if (dpi is < IDocumentOutput.MinDpi or > IDocumentOutput.MaxDpi)
        {
            throw new BizException("invalid", "doc.Error.Dpi", IDocumentOutput.MinDpi, IDocumentOutput.MaxDpi) { Field = "dpi" };
        }

        if (page > IDocumentOutput.MaxPreviewPages)
        {
            throw new BizException("invalid", "doc.Error.PreviewPages", IDocumentOutput.MaxPreviewPages) { Field = "page" };
        }

        var document = await ReadAsync(appId, ct);
        if (TypeOf(document).IsReceived)
        {
            // the company has no paper of its own of what a partner wrote (W-04): the file that came is the document
            throw NoFile();
        }

        PrintDocument print;
        PrintStationery stationery;
        if (NeverIssued(document))
        {
            var model = await DraftAsync(document, ct);
            (print, stationery) = (model.Document, model.Stationery);
        }
        else
        {
            (print, stationery) = await StoredAsync(appId, ct);
            if (!TypeOf(document).ReadsPaperPrices(host.Actor))
            {
                print = WithoutPrices(print);
            }
        }

        var image = DocumentPdf.RenderPage(print, stationery, page, dpi, ct);
        return image.Png is { } png
            ? new DocumentPreview(png, page, image.Pages, dpi)
            : throw new BizException("invalid", "doc.Error.Page", image.Pages) { Field = "page" };
    }

    public async Task<IReadOnlyList<DocumentArtifactDto>> ArtifactsAsync(Guid appId, CancellationToken ct = default)
    {
        _ = await ReadAsync(appId, ct);
        return await db.Set<DocumentArtifact>().AsNoTracking()
            .Where(a => a.DocumentAppId == appId)
            .OrderBy(a => a.Id)
            .Select(a => new DocumentArtifactDto(a.Kind, a.Profile, a.FileName, a.Length, a.Sha256))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlySet<Guid>> WithoutPdfAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        var without = appIds.ToHashSet();
        if (without.Count > 0)
        {
            without.ExceptWith(await db.Set<DocumentArtifact>().AsNoTracking()
                .Where(a => a.Kind == DocumentArtifactKind.Pdf && a.Profile == string.Empty && appIds.Contains(a.DocumentAppId)).Select(a => a.DocumentAppId).ToListAsync(ct));
        }

        return without;
    }

    /// <summary>The model of a document that was never issued, for the one who acts: with prices only when its paper shows them and they may see them.</summary>
    private async Task<PrintModel> DraftAsync(DocumentDto document, CancellationToken ct)
    {
        var type = TypeOf(document);
        var paper = type.PaperPricesSetting is null ? null : await origins.PaperAsync(document.Id, ct);
        return await builder.BuildAsync(paper ?? document, type with { PaperPrices = paper is not null }, ct);
    }

    /// <summary>A paper as it is drawn now.</summary>
    private static DocumentFile Drawn(PrintDocument print, PrintStationery stationery)
    {
        var bytes = DocumentPdf.Render(print, stationery);
        return new DocumentFile(DocumentFileNames.Of(print, ".pdf"), PdfType, bytes, Hash(bytes));
    }

    /// <summary>A print model without anything that says what the document costs.</summary>
    private static PrintDocument WithoutPrices(PrintDocument print) => print with
    {
        ShowPrices = false,
        Totals = new PrintTotals(),
        TaxNotes = [],
        Lines = [.. print.Lines.Select(l => l with { UnitPrice = 0m, DiscountPercent = 0m, TaxPercent = 0m, Amount = 0m })],
    };

    /// <summary>The hash of the print model stored at the issue: the same hash is the same paper. The caller has checked that the paper may be read.</summary>
    /// <exception cref="BizException"><c>not_found</c>: nothing is stored.</exception>
    internal async Task<string> StoredHashAsync(Guid appId, CancellationToken ct) =>
        await db.Set<DocumentArtifact>().AsNoTracking()
            .Where(a => a.DocumentAppId == appId && a.Kind == DocumentArtifactKind.PrintModel && a.Profile == string.Empty)
            .Select(a => a.Sha256)
            .FirstOrDefaultAsync(ct) ?? throw NoFile();

    /// <summary>Whether the paper stored at the issue shows prices; the caller has checked that the document may be read.</summary>
    internal async Task<bool> ShowsPricesAsync(Guid appId, CancellationToken ct) =>
        await ArtifactAsync(appId, DocumentArtifactKind.PrintModel, ct) is { } artifact
        && JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json) is { Document.ShowPrices: true };

    /// <summary>The print model stored at the issue, with the logo of that day. The caller has checked that the paper may be read.</summary>
    internal async Task<(PrintDocument Document, PrintStationery Stationery)> StoredAsync(Guid appId, CancellationToken ct)
    {
        var artifact = await ArtifactAsync(appId, DocumentArtifactKind.PrintModel, ct) ?? throw NoFile();
        var stored = JsonSerializer.Deserialize<StoredPrintModel>(artifact.Content, StoredPrintModel.Json) ?? throw NoFile();
        var stationery = stored.Stationery;
        if (stored.LogoSha256 is { } sha)
        {
            var asset = await db.Set<PrintAsset>().AsNoTracking().FirstOrDefaultAsync(a => a.Sha256 == sha, ct);
            stationery = stationery with { LogoImage = asset is null ? null : new LogoImage(asset.Content, stored.LogoIsSvg) };
        }

        return (stored.Document, stationery);
    }

    private Task<DocumentArtifact?> ArtifactAsync(Guid appId, DocumentArtifactKind kind, CancellationToken ct) =>
        db.Set<DocumentArtifact>().AsNoTracking().FirstOrDefaultAsync(a => a.DocumentAppId == appId && a.Kind == kind && a.Profile == string.Empty, ct);

    /// <summary>Whether nothing is stored for the document: a draft, or one given up before its issue (V-06). Its paper is drawn fresh, with the stamp of a draft.</summary>
    private static bool NeverIssued(DocumentDto document) =>
        document.Phase == DocumentPhase.Draft || (document.Phase == DocumentPhase.Cancelled && document.IssuedAt is null);

    /// <summary>The document, when it is there, its module on and the one who acts may read its type (<see cref="IDocuments.GetAsync"/> checks).</summary>
    private async Task<DocumentDto> ReadAsync(Guid appId, CancellationToken ct) =>
        await documents.GetAsync(appId, ct) ?? throw DocumentService.NotFound();

    private DocumentTypeDefinition TypeOf(DocumentDto document) =>
        types.Find(document.TypeId)?.Definition ?? throw DocumentService.NotFound();

    private static BizException NoFile() => new("not_found", "doc.Error.NoFile");

    internal static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

/// <summary>
/// A step of every issue (V-07): draws the PDF and stores it with the print model in the transaction of the issue, next to number and hash
/// (<c>kernel.DocumentArtifact</c>), the logo once per content (<c>kernel.PrintAsset</c>). When drawing fails, the issue fails as a whole.
/// </summary>
internal sealed class PdfIssueStep(KernelDbContext db, PrintDocumentBuilder builder) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.IsReceived)
        {
            return;
        }

        var model = await builder.BuildAsync(context.Paper, context.Type, ct);

        // ZUGFeRD (V-08): a PDF/A-3 with the XML the EInvoiceIssueStep stored just before; an XRechnung keeps the PDF as a copy to read
        var zugferd = context.Type.SupportsEInvoice && context.Document.EInvoiceFormat == EInvoiceFormat.Zugferd;
        var pdf = DocumentPdf.Render(model.Document, model.Stationery, pdfA: zugferd);
        if (zugferd)
        {
            var xml = db.ChangeTracker.Entries<DocumentArtifact>()
                .Select(e => e.Entity)
                .FirstOrDefault(a => a.DocumentAppId == context.Document.Id && a.Kind == DocumentArtifactKind.Xml)
                ?? throw new InvalidOperationException("The XML of the e-invoice must be stored before the PDF (EInvoiceIssueStep runs before PdfIssueStep).");
            pdf = EInvoiceWriter.Embed(pdf, xml.Content);
        }

        var stored = new StoredPrintModel(
            StoredPrintModel.CurrentVersion,
            model.Document,
            model.Stationery with { LogoImage = null },
            model.Logo?.Sha256,
            model.Stationery.LogoImage?.IsSvg ?? false);
        var json = JsonSerializer.SerializeToUtf8Bytes(stored, StoredPrintModel.Json);

        db.Add(Artifact(context.Document.Id, DocumentArtifactKind.Pdf, DocumentFileNames.Of(model.Document, ".pdf"), DocumentOutput.PdfType, pdf));
        db.Add(Artifact(context.Document.Id, DocumentArtifactKind.PrintModel, DocumentFileNames.Of(model.Document, ".json"), "application/json", json));
        if (model.Logo is { } logo && !await IsStoredAsync(logo.Sha256, ct))
        {
            // the first document with this logo: another one issued at this moment waits here, then finds it stored
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"kernel.PrintAsset " + logo.Sha256}, 0))", ct);
            if (!await IsStoredAsync(logo.Sha256, ct))
            {
                db.Add(new PrintAsset { Sha256 = logo.Sha256, ContentType = logo.ContentType, Content = logo.Content });
            }
        }
    }

    private async Task<bool> IsStoredAsync(string sha256, CancellationToken ct) =>
        db.ChangeTracker.Entries<PrintAsset>().Any(e => e.Entity.Sha256 == sha256)
        || await db.Set<PrintAsset>().AsNoTracking().AnyAsync(a => a.Sha256 == sha256, ct);

    private static DocumentArtifact Artifact(Guid document, DocumentArtifactKind kind, string fileName, string contentType, byte[] content) => new()
    {
        DocumentAppId = document,
        Kind = kind,
        Profile = string.Empty,
        FileName = fileName,
        ContentType = contentType,
        Content = content,
        Length = content.LongLength,
        Sha256 = DocumentOutput.Hash(content),
    };
}
