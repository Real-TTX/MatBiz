using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Items;
using MatBiz.Domain.Files;
using MatBiz.Items.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Items.Business;

/// <summary>
/// The pictures of an item (port of generation 2's pictures): PNG, JPEG, WebP or GIF, recognised by their first bytes (never by the name or a
/// type the browser claims; no SVG, it can carry scripts), at most <see cref="MaxBytes"/> and <see cref="MaxCount"/> per item. The bytes go
/// to the kernel's files (<c>IFiles</c>, purpose <see cref="Purpose"/>); the order follows the list, the first is the main picture.
/// </summary>
public sealed class ItemImageService
{
    /// <summary>The largest picture.</summary>
    public const long MaxBytes = 5 * 1024 * 1024;

    /// <summary>The most pictures of one item.</summary>
    public const int MaxCount = 20;

    /// <summary>What the files of pictures are for (K-15).</summary>
    public const string Purpose = "image";

    /// <summary>The field of the file in errors.</summary>
    public const string FileField = "file";

    private readonly ItemContext _context;

    internal ItemImageService(ItemContext context)
    {
        _context = context;
    }

    /// <summary>The type and the extension of a picture from its first bytes; null when it is none of the four.</summary>
    public static (string ContentType, string Extension)? Sniff(ReadOnlySpan<byte> head) => head switch
    {
        [0xFF, 0xD8, 0xFF, ..] => ("image/jpeg", "jpg"),
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => ("image/png", "png"),
        [0x47, 0x49, 0x46, 0x38, ..] => ("image/gif", "gif"),
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => ("image/webp", "webp"),
        _ => null,
    };

    /// <summary>The pictures of an item in their order; empty when there is no such item.</summary>
    public async Task<IReadOnlyList<ItemImageDto>> ListAsync(Guid itemId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return [];
        }

        _context.Demand(ItemsModule.Read);
        return await ReadAsync(itemId, ct);
    }

    /// <summary>The pictures of an item in their order, without asking for a right (the read contract).</summary>
    internal async Task<IReadOnlyList<ItemImageDto>> ReadAsync(Guid itemId, CancellationToken ct) =>
        [.. (await _context.Db.ItemImage.AsNoTracking().Where(i => i.ItemAppId == itemId).OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync(ct)).Select(Dto)];

    /// <summary>Adds a picture to an item; the first one becomes the main picture.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>; at the field <c>file</c>: <c>empty</c>,
    /// <c>too_large</c>, <c>type_not_allowed</c>, <c>too_many</c>.</exception>
    public async Task<ItemImageDto> AddAsync(Guid itemId, FileUpload upload, string? altText, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        _context.Demand(ItemsModule.Write);
        var items = new ItemService(_context);
        var item = await items.FindAsync(itemId, ct);
        var db = _context.Db;
        if (upload.Content is null || upload.Length == 0)
        {
            throw ItemService.Error("empty", "items.Error.ImageEmpty", FileField);
        }

        if (upload.Length > MaxBytes)
        {
            throw ItemService.Error("too_large", "items.Error.ImageTooLarge", FileField, 5);
        }

        // the bytes are read once, at most one more than allowed
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await upload.Content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                throw ItemService.Error("too_large", "items.Error.ImageTooLarge", FileField, 5);
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            throw ItemService.Error("empty", "items.Error.ImageEmpty", FileField);
        }

        if (Sniff(buffer.GetBuffer().AsSpan(0, (int)Math.Min(buffer.Length, 64))) is not { } type)
        {
            throw ItemService.Error("type_not_allowed", "items.Error.ImageType", FileField);
        }

        // the name keeps what the person called it, with the extension of what it is
        var name = FileNames.Clean(upload.FileName);
        var stem = Path.GetFileNameWithoutExtension(name);
        name = (stem.Length == 0 ? "bild" : stem) + "." + type.Extension;
        buffer.Position = 0;

        // one at a time per item: of two first pictures at once only one becomes the main picture
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(item, ct);
        var existing = await db.ItemImage.Where(i => i.ItemId == item.Id).Select(i => i.SortOrder).ToListAsync(ct);
        if (existing.Count >= MaxCount)
        {
            throw ItemService.Error("too_many", "items.Error.TooManyImages", FileField, MaxCount);
        }

        var file = await _context.Files.SaveAsync(new FileUpload(name, buffer.Length, buffer), Purpose, ct);

        var alt = ItemService.Clean(altText);
        var image = new ItemImage
        {
            AppId = Guid.CreateVersion7(),
            ItemId = item.Id,
            ItemAppId = item.AppId,
            FileId = file.Id,
            FileName = file.FileName,
            ContentType = file.ContentType,
            Size = file.Size,
            AltText = alt is null ? null : alt.Length > ItemImage.AltLength ? alt[..ItemImage.AltLength] : alt,
            SortOrder = (existing.Count == 0 ? 0 : existing.Max()) + 10,
            IsMain = existing.Count == 0,
        };
        db.ItemImage.Add(image);
        await items.PublishChangedAsync(item, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Dto(image);
    }

    /// <summary>Puts the pictures in the order of <paramref name="order"/> (pictures not named keep their place behind); the first is the main picture.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<ItemImageDto>> ReorderAsync(Guid itemId, IReadOnlyList<Guid> order, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        _context.Demand(ItemsModule.Write);
        var items = new ItemService(_context);
        var item = await items.FindAsync(itemId, ct);
        await using var tx = await _context.Db.Database.BeginTransactionAsync(ct);
        await _context.Db.LockAsync(item, ct);
        var all = await _context.Db.ItemImage.Where(i => i.ItemId == item.Id).ToListAsync(ct);
        var position = order.Distinct().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        var sorted = all.OrderBy(i => position.TryGetValue(i.AppId, out var p) ? p : int.MaxValue).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
        var changed = Renumber(sorted);
        if (changed)
        {
            await items.PublishChangedAsync(item, ct);
            await _context.Db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return [.. sorted.Select(Dto)];
    }

    /// <summary>Removes a picture (the row softly; the file stays for the retention); the next one becomes the main picture.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public async Task RemoveAsync(Guid imageId, CancellationToken ct = default)
    {
        _context.Demand(ItemsModule.Write);
        _ = _context.Company;
        var db = _context.Db;
        var image = await db.ItemImage.FirstOrDefaultAsync(i => i.AppId == imageId, ct) ?? throw new BizException("not_found", "items.Error.ImageNotFound");
        var item = await db.Item.FirstAsync(i => i.Id == image.ItemId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockAsync(item, ct);
        var rest = (await db.ItemImage.Where(i => i.ItemId == image.ItemId && i.Id != image.Id).ToListAsync(ct))
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
        db.ItemImage.Remove(image);
        Renumber(rest);
        await new ItemService(_context).PublishChangedAsync(item, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The bytes of a picture of the company (with the right to read items); null when there is none.</summary>
    public async Task<FileContent?> OpenAsync(Guid imageId, CancellationToken ct = default)
    {
        if (_context.Actor.CompanyId is null)
        {
            return null;
        }

        _context.Demand(ItemsModule.Read);
        var file = await _context.Db.ItemImage.AsNoTracking().Where(i => i.AppId == imageId).Select(i => (Guid?)i.FileId).FirstOrDefaultAsync(ct);
        return file is { } id ? await _context.Files.OpenAsync(id, ct) : null;
    }

    /// <summary>Gives <paramref name="images"/> the sort order 10, 20, … and the first the main picture; whether anything changed.</summary>
    private static bool Renumber(List<ItemImage> images)
    {
        var changed = false;
        for (var i = 0; i < images.Count; i++)
        {
            var sort = (i + 1) * 10;
            var main = i == 0;
            if (images[i].SortOrder != sort || images[i].IsMain != main)
            {
                images[i].SortOrder = sort;
                images[i].IsMain = main;
                changed = true;
            }
        }

        return changed;
    }

    private static ItemImageDto Dto(ItemImage i) => new(i.AppId, i.FileId, i.FileName, i.ContentType, i.Size, i.AltText, i.SortOrder, i.IsMain);
}
