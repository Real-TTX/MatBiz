using MatBiz.Modules.Documents.Data;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Ui;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Documents.Services;

/// <summary>The tile of the dashboard: how many documents, how much space, how many new in the last 30 days.</summary>
public sealed class DocumentTile(DocumentsDbContext db, TimeProvider clock) : IDashboardTile
{
    public string? Permission => DocumentsModule.Permissions.Read;

    public async Task<DashboardTileValue?> GetAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-30);
        var count = await db.Document.CountAsync(ct);
        var recent = await db.Document.CountAsync(d => d.CreateDate >= since, ct);
        var bytes = await db.DocumentVersion.SumAsync(v => (long?)v.Size, ct) ?? 0;
        return new DashboardTileValue("Dokumente", Fmt.Integer(count), $"{Fmt.FileSize(bytes)} · {Fmt.Integer(recent)} neu in 30 Tagen", "file-text", "/documents", Order: 40);
    }
}

/// <summary>The global search finds documents by title, file name and description.</summary>
public sealed class DocumentSearch(DocumentsDbContext db) : ISearchProvider
{
    public string Title => "Dokumente";

    public string? Permission => DocumentsModule.Permissions.Read;

    public async Task<IReadOnlyList<SearchHit>> SearchAsync(string text, int max, CancellationToken ct)
    {
        var pattern = SqlLike.Contains(text);
        var rows = await db.Document.AsNoTracking()
            .Where(d => EF.Functions.ILike(d.Title, pattern, "\\") || EF.Functions.ILike(d.FileName, pattern, "\\")
                || (d.Description != null && EF.Functions.ILike(d.Description, pattern, "\\")))
            .OrderByDescending(d => d.UpdateDate)
            .Take(max)
            .Select(d => new { d.Id, d.Title, d.Kind, d.FileName })
            .ToListAsync(ct);
        return [.. rows.Select(d => new SearchHit(d.Title, Labels.Of(d.Kind) + " · " + d.FileName, "/documents/Details?id=" + d.Id, "file-text"))];
    }
}
