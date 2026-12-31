using System.Text.Json;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Home;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Home;

/// <summary>
/// The section <c>home</c> of an industry (K-18): the ids of the tiles of "Heute" in their order (<c>["reports.revenue", "kernel.todos", …]</c>).
/// Applying sets them as the layout of the company when it has none, or still exactly the one its industry before made; any other is its own and
/// stays (<c>Keep</c>, with the tiles of the company). A tile no installed module declares is <c>Unavailable</c> and left out. Places go 10, 20, 30 …; tiles the list does not name follow in their own order.
/// A tile says its title only when it is loaded, so the preview names the module it comes from.
/// </summary>
internal sealed class HomeEditionStep(HomeTiles tiles, HomeLayoutService layout, IBizHost host, EditionCatalog catalog, EditionRun run) : IEditionStep
{
    public string Section => EditionRules.Home;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        await PlanAsync(section, ct);

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        if (await KindAsync(section, ct) == EditionChangeKind.Set && LayoutOf(section) is { Count: > 0 } settings)
        {
            await layout.SetAsync(settings, ct);
        }
    }

    private async Task<IReadOnlyList<EditionChangeDto>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        if (section.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var kind = await KindAsync(section, ct);
        var shown = kind == EditionChangeKind.Keep
            ? (await layout.GetAsync(ct)).Where(t => !t.Hidden).Select(t => t.TileId)
            : LayoutOf(section).Select(t => t.TileId);
        var known = tiles.InstalledIds();
        return
        [
            .. shown.Select(id => new EditionChangeDto(Section, kind, id, LabelOf(id))),
            .. IdsOf(section).Where(id => !IsKnown(id, known)).Select(id => new EditionChangeDto(Section, EditionChangeKind.Unavailable, id)),
        ];
    }

    /// <summary>What applying does to the layout as a whole.</summary>
    private async Task<EditionChangeKind> KindAsync(JsonElement section, CancellationToken ct)
    {
        var now = await layout.GetAsync(ct);
        return now.Count == 0 ? EditionChangeKind.Set
            : now.SequenceEqual(LayoutOf(section)) ? EditionChangeKind.Skip
            : catalog.Find(run.Current)?.Section(Section) is { } before && now.SequenceEqual(LayoutOf(before)) ? EditionChangeKind.Set
            : EditionChangeKind.Keep;
    }

    /// <summary>The layout a section makes: its tiles that are installed, in its order.</summary>
    private List<HomeTileSetting> LayoutOf(JsonElement section)
    {
        var known = tiles.InstalledIds();
        return [.. IdsOf(section).Where(id => IsKnown(id, known)).Select((id, i) => new HomeTileSetting(id, (i + 1) * 10))];
    }

    private static IEnumerable<string> IdsOf(JsonElement section) => section.ValueKind != JsonValueKind.Array ? []
        : section.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim()).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal);

    private static bool IsKnown(string id, IReadOnlySet<string> known) => known.Contains(id) && id.Length <= HomeTile.TileIdLength;

    /// <summary>The name of the module of a tile (<c>shop.tile</c>: "Laden"), for the kernel's own card its title; null when there is no such text.</summary>
    private string? LabelOf(string id) =>
        id == TodosTile.TileId ? Text.In(host.Actor.Language, "home.Todos.Title") : TextCatalog.Find(id.Split('.')[0] + ".Module.Name", host.Actor.Language);
}
