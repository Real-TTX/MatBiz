using MatBiz.Contracts.Records;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// The source of the kind <c>items.item</c> (K-13): the global search (number, name, GTIN, manufacturer's number), reference fields,
/// <c>/Open/items.item/{id}</c> and the head of tabs other modules add. Without <see cref="ItemsModule.Read"/> it finds nothing.
/// </summary>
internal sealed class ItemSource : IRecordSource
{
    private readonly ItemContext _context;

    public ItemSource(ItemContext context)
    {
        _context = context;
    }

    public string RecordType => ItemsModule.ItemType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        if (!_context.Actor.Has(ItemsModule.Read) || _context.Actor.CompanyId is null)
        {
            return null;
        }

        var item = await _context.Db.Item.AsNoTracking().Where(i => i.AppId == id).Select(i => new { i.AppId, i.Number, i.Name }).FirstOrDefaultAsync(ct);
        return item is null ? null : Summary(item.AppId, item.Number, item.Name);
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!_context.Actor.Has(ItemsModule.Read) || _context.Actor.CompanyId is null || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var term = text.Trim();
        var pattern = SqlLike.Contains(term);
        var items = await _context.Db.Item.AsNoTracking()
            .Where(i => i.Number == term || i.Gtin == term || EF.Functions.ILike(i.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(i.Name, pattern, SqlLike.Escape)
                        || (i.ManufacturerNumber != null && EF.Functions.ILike(i.ManufacturerNumber, pattern, SqlLike.Escape)))
            .OrderBy(i => i.Number == term || i.Gtin == term ? 0 : 1).ThenBy(i => i.Name).ThenBy(i => i.Id)
            .Take(max)
            .Select(i => new { i.AppId, i.Number, i.Name })
            .ToListAsync(ct);
        return [.. items.Select(i => Summary(i.AppId, i.Number, i.Name))];
    }

    private static RecordSummaryDto Summary(Guid id, string number, string name) => new(new RecordRef(ItemsModule.ItemType, id), name, number, "tag");
}

/// <summary>The items for <c>GET changes</c> (K-16): the same DTO as <c>GET items/{id}</c>, without purchase prices when the company keeps none.</summary>
internal sealed class ItemChangeRecords(ItemService items, ItemContext context) : IChangeRecords
{
    public string RecordType => ItemsModule.ItemType;

    public string? ReadPermission => ItemsModule.Read;

    public string? View => context.UsesPurchasePrices ? null : "no-purchase-prices";

    public async Task<IReadOnlyDictionary<Guid, object>> ReadAsync(IReadOnlyList<Guid> ids, CancellationToken ct) =>
        (await items.ManyAsync(ids, ct)).ToDictionary(i => i.Id, i => (object)i);
}

/// <summary>The owner of the attachments of items (K-15): reading with <see cref="ItemsModule.Read"/>, adding and removing with <see cref="ItemsModule.Write"/>.</summary>
internal sealed class ItemAttachments(ItemContext context) : IAttachmentAccess
{
    public string RecordType => ItemsModule.ItemType;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        if (context.Actor.CompanyId is null || !await context.Db.Item.AnyAsync(i => i.AppId == recordId, ct))
        {
            return AttachmentRights.None;
        }

        return new AttachmentRights(context.Actor.Has(ItemsModule.Read), context.Actor.Has(ItemsModule.Write));
    }
}

/// <summary>Whether a number of goods is taken already (typed by hand, deleted items included): the range skips it.</summary>
internal sealed class GoodsNumbers(ItemContext context) : INumberUsage
{
    public string Range => ItemsModule.GoodsRange;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) => NumbersInUse.AnyAsync(context, numbers, ct);
}

/// <summary>Whether a number of services is taken already: the range skips it.</summary>
internal sealed class ServiceNumbers(ItemContext context) : INumberUsage
{
    public string Range => ItemsModule.ServiceRange;

    public Task<bool> AnyInUseAsync(IReadOnlyList<string> numbers, CancellationToken ct) => NumbersInUse.AnyAsync(context, numbers, ct);
}

internal static class NumbersInUse
{
    public static Task<bool> AnyAsync(ItemContext context, IReadOnlyList<string> numbers, CancellationToken ct) =>
        context.Db.Item.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(i => numbers.Contains(i.Number), ct);
}
