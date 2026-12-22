using MatBiz.Contracts;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// The guard of issued documents in the kernel's context (V-04): a document whose stored phase is <see cref="DocumentPhase.Issued"/> or
/// <see cref="DocumentPhase.Cancelled"/> changes only in its state fields (state, phase, when and why, the dates of sending), its revision and
/// the audit columns; it is never deleted, not even softly; its lines are never changed, added or removed. A save that tries breaks off with
/// <c>document_issued</c> before anything reaches the database. The services refuse earlier with the same code.
/// </summary>
internal static class DocumentGuard
{
    /// <summary>The code of the refusal.</summary>
    public const string IssuedCode = "document_issued";

    private static readonly HashSet<string> StateFields =
    [
        nameof(Document.State), nameof(Document.Phase), nameof(Document.StateChangedAt), nameof(Document.StateReason),
        nameof(Document.FirstSentDate), nameof(Document.LastSentDate),
        nameof(BizEntity.Revision), nameof(BizEntity.UpdateDate), nameof(BizEntity.UpdateUserId),
    ];

    /// <summary>Checks the pending changes of <paramref name="db"/>.</summary>
    /// <exception cref="BizException"><c>document_issued</c>.</exception>
    public static async Task CheckAsync(DbContext db, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        foreach (var entry in db.ChangeTracker.Entries<Document>())
        {
            if (entry.State is not (EntityState.Modified or EntityState.Deleted) || (DocumentPhase)entry.Property(nameof(Document.Phase)).OriginalValue! == DocumentPhase.Draft)
            {
                continue;
            }

            if (entry.State == EntityState.Deleted || entry.Properties.Any(p => p.IsModified && !StateFields.Contains(p.Metadata.Name)))
            {
                throw Refused();
            }
        }

        var lines = db.ChangeTracker.Entries<DocumentLine>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        // the phase of the document as stored: from the tracker when it is there, else from the database
        var phases = new Dictionary<long, DocumentPhase>();
        foreach (var document in db.ChangeTracker.Entries<Document>().Where(e => e.State != EntityState.Added))
        {
            phases[document.Entity.Id] = (DocumentPhase)document.Property(nameof(Document.Phase)).OriginalValue!;
        }

        var missing = lines.Select(l => (long)l.Property(nameof(DocumentLine.DocumentId)).OriginalValue!)
            .Concat(lines.Select(l => l.Entity.DocumentId))
            .Where(id => id > 0 && !phases.ContainsKey(id))
            .Distinct()
            .ToList();
        if (missing.Count > 0)
        {
            foreach (var row in await db.Set<Document>().AsNoTracking().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter])
                         .Where(d => missing.Contains(d.Id)).Select(d => new { d.Id, d.Phase }).ToListAsync(ct))
            {
                phases[row.Id] = row.Phase;
            }
        }

        foreach (var line in lines)
        {
            var ids = new[] { (long)line.Property(nameof(DocumentLine.DocumentId)).OriginalValue!, line.Entity.DocumentId };
            if (ids.Any(id => phases.TryGetValue(id, out var phase) && phase != DocumentPhase.Draft))
            {
                throw Refused();
            }
        }
    }

    private static BizException Refused() => new(IssuedCode, "doc.Error.Issued");
}
