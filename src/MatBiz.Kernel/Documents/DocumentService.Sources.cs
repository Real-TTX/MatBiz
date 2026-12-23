using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// What the kernel itself needs to know about the documents before one, of every type, also one the person who acts may not read or whose module
/// is off. It stays in the kernel: no page, client or module learns from it that there is something they may not see.
/// </summary>
internal interface IDocumentOrigins
{
    /// <summary>The lines of the documents before <paramref name="appId"/>, by the id of the line; empty for a document that is not stored.</summary>
    Task<IReadOnlyDictionary<Guid, LineOrigin>> LinesBeforeAsync(Guid appId, CancellationToken ct);
}

/// <summary>A line of a document before the one at hand.</summary>
/// <param name="ItemId">Its item; null for none.</param>
/// <param name="Readable">Whether the person may read its document, as the chain shows it; only then a page says that there is one.</param>
internal sealed record LineOrigin(Guid? ItemId, bool Readable);

/// <summary>What a document was made from, for the rules of the modules (<see cref="DocumentValidationContext.SourcesAsync"/>), and the dates its type has (V-06).</summary>
internal sealed partial class DocumentService : IDocumentOrigins
{
    async Task<IReadOnlyDictionary<Guid, LineOrigin>> IDocumentOrigins.LinesBeforeAsync(Guid appId, CancellationToken ct)
    {
        var document = await db.Set<Document>().AsNoTracking().Where(d => d.AppId == appId).Select(d => new { d.Id, d.TypeId }).FirstOrDefaultAsync(ct);
        if (document is null)
        {
            return new Dictionary<Guid, LineOrigin>();
        }

        Read(document.TypeId);
        var before = await WalkAsync(document.Id, back: true, ct);
        var readable = types.On(Actor.CompanyId).Where(t => Actor.Has(t.Definition.ReadPermission)).Select(t => t.Definition.Id).ToHashSet(StringComparer.Ordinal);
        return await db.Set<DocumentLine>().AsNoTracking().Where(l => before.Contains(l.DocumentId))
            .Select(l => new { l.AppId, l.ItemAppId, l.Document!.TypeId })
            .ToDictionaryAsync(l => l.AppId, l => new LineOrigin(l.ItemAppId, readable.Contains(l.TypeId)), ct);
    }

    /// <summary>
    /// The documents <paramref name="document"/> was made from, one level back, by its links and by the lines of its lines (a successor that is
    /// being made has no links yet).
    /// </summary>
    private async Task<IReadOnlyList<DocumentSource>> SourcesAsync(Document document, CancellationToken ct)
    {
        var lines = document.Lines.Select(l => l.SourceLineAppId).OfType<Guid>().Distinct().ToList();
        if (document.Kind != DocumentKind.Regular || (document.Id == 0 && lines.Count == 0))
        {
            return [];
        }

        var links = db.Set<DocumentLink>().Where(l => l.ToDocumentId == document.Id && l.Kind == DocumentLinkKind.Successor);
        return await db.Set<Document>().AsNoTracking()
            .Where(d => links.Any(l => l.FromDocumentId == d.Id) || d.Lines.Any(l => lines.Contains(l.AppId)))
            .OrderBy(d => d.Id)
            .Select(d => new DocumentSource(d.AppId, d.TypeId, d.State, d.Phase))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DocumentOrigin>> OriginsAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(appIds);
        RequireCompany();
        var ids = appIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var documents = db.Set<Document>().AsNoTracking();
        var before = await (
            from link in db.Set<DocumentLink>().AsNoTracking()
            join document in documents on link.ToDocumentId equals document.Id
            join source in documents on link.FromDocumentId equals source.Id
            where link.Kind == DocumentLinkKind.Successor && ids.Contains(document.AppId)
            orderby source.Id
            select new { Document = document.AppId, source.AppId, source.TypeId, source.Number }).ToListAsync(ct);
        var countered = await (
            from document in documents
            join original in documents on document.CounterOfAppId equals original.AppId
            where ids.Contains(document.AppId)
            select new { Document = document.AppId, original.AppId, original.TypeId, original.Number }).ToListAsync(ct);
        return
        [
            .. before.Select(b => new DocumentOrigin(b.Document, b.AppId, b.TypeId, b.Number, false)),
            .. countered.Select(c => new DocumentOrigin(c.Document, c.AppId, c.TypeId, c.Number, true)),
        ];
    }

    /// <summary>A type without a date of supply, a validity or a due date stores none, whoever sends one (<see cref="DocumentTypeDefinition.HasDueDate"/>).</summary>
    private static void WithoutForeignDates(Document document, DocumentTypeDefinition type)
    {
        if (!type.HasSupplyDate)
        {
            (document.SupplyDate, document.SupplyDateTo) = (null, null);
        }

        if (!type.HasValidUntil)
        {
            document.ValidUntil = null;
        }

        if (!type.HasDueDate)
        {
            document.DueDate = null;
        }
    }
}
