using MatBiz.Contracts.Records;
using MatBiz.Documents.Data;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Documents.Business;

/// <summary>
/// The source of the kind <c>documents.document</c> (K-13; port of generation 2's <c>DocumentSearch</c>): the search finds a document by its
/// title, file name, description and tags; a reference field and <c>/Open</c> find it by id. Without <see cref="DocumentsModule.Read"/> it finds
/// nothing.
/// </summary>
internal sealed class DocumentSource(IBizHost host, DocumentsDbContext db, ILookups lookups) : IRecordSource
{
    public string RecordType => DocumentsModule.DocumentType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        if (!host.Actor.Has(DocumentsModule.Read))
        {
            return null;
        }

        var document = await db.Document.AsNoTracking().Where(d => d.AppId == id).Select(d => new Row(d.AppId, d.Title, d.KindKey, d.FileName)).FirstOrDefaultAsync(ct);
        return document is null ? null : Summary(document, await lookups.LabelAsync(DocumentsModule.KindList, document.Kind, ct));
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!host.Actor.Has(DocumentsModule.Read) || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pattern = SqlLike.Contains(text);
        var documents = await db.Document.AsNoTracking()
            .Where(d => EF.Functions.ILike(d.Title, pattern, SqlLike.Escape)
                || EF.Functions.ILike(d.FileName, pattern, SqlLike.Escape)
                || (d.Description != null && EF.Functions.ILike(d.Description, pattern, SqlLike.Escape))
                || d.Tags.Any(t => EF.Functions.ILike(t, pattern, SqlLike.Escape)))
            .OrderByDescending(d => d.UpdateDate).ThenBy(d => d.Id)
            .Take(max)
            .Select(d => new Row(d.AppId, d.Title, d.KindKey, d.FileName))
            .ToListAsync(ct);
        if (documents.Count == 0)
        {
            return [];
        }

        var kinds = (await lookups.ValuesAsync(DocumentsModule.KindList, true, ct)).ToDictionary(k => k.Key, k => k.Label, StringComparer.Ordinal);
        return [.. documents.Select(d => Summary(d, kinds.GetValueOrDefault(d.Kind, d.Kind)))];
    }

    private static RecordSummaryDto Summary(Row row, string? kind) =>
        new(new RecordRef(DocumentsModule.DocumentType, row.Id), row.Title, string.IsNullOrEmpty(kind) ? row.FileName : kind + " \u00b7 " + row.FileName, "file-text");

    private sealed record Row(Guid Id, string Title, string Kind, string FileName);
}

/// <summary>The documents for <c>GET changes</c> (K-16): the same DTO as <c>GET documents/{id}</c>, with the versions; only with <see cref="DocumentsModule.Read"/>.</summary>
internal sealed class DocumentChangeRecords(DocumentService documents) : IChangeRecords
{
    public string RecordType => DocumentsModule.DocumentType;

    public string? ReadPermission => DocumentsModule.Read;

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await documents.GetManyAsync(ids, ct)).ToDictionary(d => d.Id, d => (object)d);
}
