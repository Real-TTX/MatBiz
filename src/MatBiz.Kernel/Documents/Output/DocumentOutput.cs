using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Rendering;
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
    public static string Of(PrintDocument document, string extension)
    {
        var stem = $"{document.Title} {document.Number ?? PrintLabels.For(document.Language).Draft}".Trim();
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string([.. stem.Select(c => invalid.Contains(c) || char.IsControl(c) ? '-' : c)]);
        clean = clean.Length > DocumentArtifact.FileNameLength - 10 ? clean[..(DocumentArtifact.FileNameLength - 10)] : clean;
        return (clean.Length == 0 ? "document" : clean) + extension;
    }
}

/// <summary><see cref="IDocumentOutput"/> over <see cref="IDocuments"/> (rights, module), <see cref="PrintDocumentBuilder"/> and the stored files.</summary>
internal sealed class DocumentOutput(IDocuments documents, IDocumentTypes types, PrintDocumentBuilder builder, KernelDbContext db) : IDocumentOutput
{
    public const string PdfType = "application/pdf";

    public async Task<DocumentFile> PdfAsync(Guid appId, CancellationToken ct = default)
    {
        var document = await ReadAsync(appId, ct);
        if (document.Phase == DocumentPhase.Draft)
        {
            var model = await builder.BuildAsync(document, TypeOf(document), ct);
            var bytes = DocumentPdf.Render(model.Document, model.Stationery);
            return new DocumentFile(DocumentFileNames.Of(model.Document, ".pdf"), PdfType, bytes, Hash(bytes));
        }

        var pdf = await ArtifactAsync(appId, DocumentArtifactKind.Pdf, ct) ?? throw NoFile();
        return new DocumentFile(pdf.FileName, pdf.ContentType, pdf.Content, pdf.Sha256);
    }

    public async Task<DocumentPreview> PreviewAsync(Guid appId, int page = 1, int dpi = 110, CancellationToken ct = default)
    {
        if (dpi is < IDocumentOutput.MinDpi or > IDocumentOutput.MaxDpi)
        {
            throw new BizException("invalid", "doc.Error.Dpi", IDocumentOutput.MinDpi, IDocumentOutput.MaxDpi) { Field = "dpi" };
        }

        var document = await ReadAsync(appId, ct);
        PrintDocument print;
        PrintStationery stationery;
        if (document.Phase == DocumentPhase.Draft)
        {
            var model = await builder.BuildAsync(document, TypeOf(document), ct);
            (print, stationery) = (model.Document, model.Stationery);
        }
        else
        {
            (print, stationery) = await StoredAsync(appId, ct);
        }

        var pages = DocumentPdf.RenderImages(print, stationery, dpi);
        if (page < 1 || page > pages.Count)
        {
            throw new BizException("invalid", "doc.Error.Page", pages.Count) { Field = "page" };
        }

        return new DocumentPreview(pages[page - 1], page, pages.Count, dpi);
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

    /// <summary>The print model stored at the issue, with the logo of that day.</summary>
    private async Task<(PrintDocument Document, PrintStationery Stationery)> StoredAsync(Guid appId, CancellationToken ct)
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
        var model = await builder.BuildAsync(context.Document, context.Type, ct);
        var pdf = DocumentPdf.Render(model.Document, model.Stationery);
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
