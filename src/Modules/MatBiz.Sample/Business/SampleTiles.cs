using MatBiz.Contracts.Home;
using MatBiz.Kernel.Home;
using MatBiz.Sample.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Sample.Business;

/// <summary>
/// The key figure of the sample module on "Heute" (K-18): how many notes were written in the period, with one query. What every module's tile
/// looks like: an id with the module's prefix, its right, its size and place, the figure computed for <see cref="TileContext.StartUtc"/> to
/// <see cref="TileContext.EndUtc"/> and formatted in the company's language.
/// </summary>
internal sealed class SampleNotesTile(SampleDbContext db) : ITile
{
    public string Id => "sample.notes";

    public string? Permission => SampleModule.NotesRead;

    public TileSize Size => TileSize.Small;

    public int Order => 100;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var start = context.StartUtc.UtcDateTime;
        var end = context.EndUtc.UtcDateTime;
        var count = await db.Note.CountAsync(n => n.CreateDate >= start && n.CreateDate < end, ct);
        return new TileDto(Id, TileKind.Kpi, context.Text("sample.Tile.Notes"))
        {
            Icon = "file-text",
            Href = "/sample",
            Kpi = new KpiTile(context.Number(count), Note: context.Text("sample.Tile.Notes.Note")) { RawValue = count },
        };
    }
}

/// <summary>The latest notes of the sample module on "Heute" (K-18): a short list, newest change first, with a link to all.</summary>
internal sealed class SampleLatestTile(SampleDbContext db) : ITile
{
    public string Id => "sample.latest";

    public string? Permission => SampleModule.NotesRead;

    public TileSize Size => TileSize.Wide;

    public int Order => 300;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var notes = await db.Note.AsNoTracking()
            .OrderByDescending(n => n.UpdateDate).ThenByDescending(n => n.Id)
            .Take(5)
            .Select(n => new { n.AppId, n.Title, n.UpdateDate })
            .ToListAsync(ct);
        var rows = notes.Select(n => new ListRow(
            [n.Title, DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(n.UpdateDate, TimeSpan.Zero), context.TimeZone)).ToString("d", context.Culture)],
            "/sample/Edit?id=" + n.AppId)).ToList();
        return new TileDto(Id, TileKind.List, context.Text("sample.Tile.Latest"))
        {
            Icon = "file-text",
            Href = "/sample",
            MoreText = context.Text("sample.Tile.Latest.All"),
            List = new ListTile([new ListColumn(context.Text("sample.Column.Title")), new ListColumn(context.Text("sample.Column.Updated"))], rows),
        };
    }
}
