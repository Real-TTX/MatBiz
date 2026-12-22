using System.Text.Json;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Home;
using MatBiz.Kernel.Editions;

namespace MatBiz.Kernel.Home;

/// <summary>
/// The section <c>home</c> of an industry (K-18): the ids of the tiles of "Heute" in their order (<c>["reports.revenue", "kernel.todos", …]</c>).
/// Applying sets them as the layout of the company only when it has none of its own (<c>Skip</c> otherwise); a tile no installed module
/// declares is <c>Unavailable</c> and left out. Places go 10, 20, 30 …; tiles the list does not name follow in their own order.
/// </summary>
internal sealed class HomeEditionStep(HomeTiles tiles, HomeLayoutService layout) : IEditionStep
{
    public string Section => EditionRules.Home;

    public async Task<IReadOnlyList<EditionChangeDto>> PreviewAsync(JsonElement section, CancellationToken ct) =>
        [.. (await PlanAsync(section, ct)).Select(p => p.Change)];

    public async Task ApplyAsync(JsonElement section, CancellationToken ct)
    {
        var settings = (await PlanAsync(section, ct))
            .Where(p => p.Change.Kind == EditionChangeKind.Set)
            .Select((p, i) => new HomeTileSetting(p.Change.Key, (i + 1) * 10))
            .ToList();
        if (settings.Count > 0)
        {
            await layout.SetAsync(settings, ct);
        }
    }

    private async Task<List<(EditionChangeDto Change, bool Known)>> PlanAsync(JsonElement section, CancellationToken ct)
    {
        var plan = new List<(EditionChangeDto, bool)>();
        if (section.ValueKind != JsonValueKind.Array)
        {
            return plan;
        }

        var known = tiles.InstalledIds();
        var own = await layout.HasLayoutAsync(ct);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var place = 0;
        foreach (var id in section.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!.Trim()))
        {
            if (id.Length == 0 || !seen.Add(id))
            {
                continue;
            }

            if (!known.Contains(id) || id.Length > HomeTile.TileIdLength)
            {
                plan.Add((new EditionChangeDto(Section, EditionChangeKind.Unavailable, id), false));
                continue;
            }

            place += 10;
            var value = place.ToString(System.Globalization.CultureInfo.InvariantCulture);
            plan.Add((new EditionChangeDto(Section, own ? EditionChangeKind.Skip : EditionChangeKind.Set, id, null, value), true));
        }

        return plan;
    }
}
