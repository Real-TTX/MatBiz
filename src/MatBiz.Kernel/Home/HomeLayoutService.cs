using MatBiz.Contracts;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Home;

/// <summary><see cref="IHomeLayout"/> over <c>kernel.HomeTile</c> (K-18).</summary>
internal sealed class HomeLayoutService(IBizHost host, KernelDbContext db) : IHomeLayout
{
    public async Task<IReadOnlyList<HomeTileSetting>> GetAsync(CancellationToken ct = default)
    {
        _ = host.Actor.CompanyId ?? throw NoCompany();
        return await db.Set<HomeTile>().AsNoTracking()
            .OrderBy(t => t.SortOrder).ThenBy(t => t.TileId)
            .Select(t => new HomeTileSetting(t.TileId, t.SortOrder, t.Hidden))
            .ToListAsync(ct);
    }

    /// <summary>Whether the company has a layout of its own (an industry sets one only where there is none).</summary>
    public async Task<bool> HasLayoutAsync(CancellationToken ct = default)
    {
        _ = host.Actor.CompanyId ?? throw NoCompany();
        return await db.Set<HomeTile>().AnyAsync(ct);
    }

    public async Task SetAsync(IReadOnlyList<HomeTileSetting> tiles, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        _ = host.Actor.CompanyId ?? throw NoCompany();
        host.Actor.Demand(KernelRights.SettingsManage);

        var wanted = new Dictionary<string, HomeTileSetting>(StringComparer.Ordinal);
        foreach (var tile in tiles)
        {
            var id = tile.TileId?.Trim();
            if (string.IsNullOrEmpty(id) || id.Length > HomeTile.TileIdLength)
            {
                throw new BizException("invalid", "home.Error.TileId") { Field = nameof(HomeTileSetting.TileId) };
            }

            if (!wanted.TryAdd(id, tile with { TileId = id }))
            {
                throw new BizException("invalid", "home.Error.Twice", id) { Field = nameof(HomeTileSetting.TileId) };
            }
        }

        var rows = await db.Set<HomeTile>().ToListAsync(ct);
        foreach (var row in rows.Where(r => !wanted.ContainsKey(r.TileId)))
        {
            db.Remove(row);
        }

        foreach (var (id, setting) in wanted)
        {
            var row = rows.FirstOrDefault(r => r.TileId == id);
            if (row is null)
            {
                db.Add(new HomeTile { TileId = id, SortOrder = setting.SortOrder, Hidden = setting.Hidden });
            }
            else if (row.SortOrder != setting.SortOrder || row.Hidden != setting.Hidden)
            {
                row.SortOrder = setting.SortOrder;
                row.Hidden = setting.Hidden;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");
}
