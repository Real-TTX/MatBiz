using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents;

/// <summary>What a document was made from, for the rules of the modules (<see cref="DocumentValidationContext.SourcesAsync"/>), and the dates its type has (V-06).</summary>
internal sealed partial class DocumentService
{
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
