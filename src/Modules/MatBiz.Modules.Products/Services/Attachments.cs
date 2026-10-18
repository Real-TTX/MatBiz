using MatBiz.Modules.Products.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Products.Services;

/// <summary>
/// Data sheets, manuals and certificates of an article: PDF only (recognised by its first bytes, <c>%PDF</c>), at most 20 MB, at most 20 per article;
/// kept in the store of the module (<c>/data/modules/products/files</c>) and always sent as a download.
/// </summary>
public sealed class AttachmentService(ProductsDbContext db, AttachmentStore store)
{
    public const long MaxBytes = 20 * 1024 * 1024;

    public Task<List<ProductAttachment>> OfAsync(long productId, CancellationToken ct = default)
        => db.ProductAttachment.AsNoTracking().Where(a => a.ProductId == productId).OrderBy(a => a.Title).ToListAsync(ct);

    public Task<ProductAttachment?> FindAsync(long id, CancellationToken ct = default) => db.ProductAttachment.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);

    public Stream? Open(ProductAttachment a) => store.Open(a.StorageKey);

    public async Task<ChangeResult<ProductAttachment>> AddAsync(long productId, Stream content, string? fileName, string? title, CancellationToken ct = default)
    {
        if (!await db.Product.AnyAsync(p => p.Id == productId, ct))
        {
            return ChangeResult<ProductAttachment>.Fail(string.Empty, "Den Artikel gibt es nicht (mehr).");
        }

        if (await db.ProductAttachment.CountAsync(a => a.ProductId == productId, ct) >= 20)
        {
            return ChangeResult<ProductAttachment>.Fail("File", "Ein Artikel hat höchstens 20 Anhänge.");
        }

        var (key, size, error) = await store.SaveAsync(db.CurrentTenantId, content, MaxBytes, ct);
        if (error is not null)
        {
            return ChangeResult<ProductAttachment>.Fail("File", error);
        }

        var name = Path.GetFileName(fileName ?? "datenblatt.pdf") is { Length: > 0 } n ? (n.Length > 200 ? n[^200..] : n) : "datenblatt.pdf";
        var attachment = new ProductAttachment
        {
            ProductId = productId, StorageKey = key!, FileName = name, Size = size,
            Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(name) : title.Trim() is { Length: > 200 } t ? t[..200] : title.Trim(),
        };
        db.ProductAttachment.Add(attachment);
        await db.SaveChangesAsync(ct);
        return ChangeResult<ProductAttachment>.Ok(attachment);
    }

    public async Task<bool> RemoveAsync(long productId, long attachmentId, CancellationToken ct = default)
    {
        var attachment = await db.ProductAttachment.FirstOrDefaultAsync(a => a.Id == attachmentId && a.ProductId == productId, ct);
        if (attachment is null)
        {
            return false;
        }

        db.ProductAttachment.Remove(attachment);
        await db.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>The files of the attachments: PDF only, by its first bytes; keys made up here (<c>{tenant}/{guid}</c>).</summary>
public sealed class AttachmentStore(string root)
{
    private readonly ImageStore _paths = new(root);

    public async Task<(string? Key, long Size, string? Error)> SaveAsync(long tenantId, Stream content, long maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return (null, 0, $"Die Datei ist zu groß (höchstens {maxBytes / 1024 / 1024} MB).");
            }

            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        if (bytes is not [0x25, 0x50, 0x44, 0x46, ..])
        {
            return (null, 0, "Nur PDF-Dateien (Datenblatt, Handbuch, Zertifikat).");
        }

        var key = $"{tenantId}/{Guid.NewGuid():N}";
        var path = Path.Combine(_paths.Root, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, ct);
        return (key, bytes.Length, null);
    }

    public Stream? Open(string key) => _paths.Open(key);
}
