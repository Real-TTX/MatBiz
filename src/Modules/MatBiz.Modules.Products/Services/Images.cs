using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MatBiz.Modules.Products.Services;

/// <summary>
/// The pictures of articles and categories, below the data folder of the module (<c>/data/modules/products/images</c>, part of a backup with files).
/// Only JPEG, PNG, WebP and GIF are taken, recognised by their first bytes (never by the name or the type the browser claims; no SVG: it can carry
/// scripts); at most <see cref="MaxBytes"/>. The key is made up here (<c>{tenant}/{guid}</c>).
/// </summary>
public sealed partial class ImageStore(string root)
{
    public const long MaxBytes = 5 * 1024 * 1024;

    [GeneratedRegex("^[0-9]+/[0-9a-f]{32}$")]
    private static partial Regex KeyPattern();

    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>The type of a picture from its first bytes, or null when it is none of the four.</summary>
    public static string? Sniff(ReadOnlySpan<byte> head) => head switch
    {
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
        [0x47, 0x49, 0x46, 0x38, ..] => "image/gif",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };

    /// <summary>Stores a picture: its key and type, or the reason it was refused.</summary>
    public async Task<(string? Key, string? ContentType, long Size, string? Error)> SaveAsync(long tenantId, Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                return (null, null, 0, "Das Bild ist zu groß (höchstens 5 MB).");
            }

            buffer.Write(chunk, 0, read);
        }

        var bytes = buffer.ToArray();
        if (Sniff(bytes) is not { } type)
        {
            return (null, null, 0, "Nur Bilder im Format JPEG, PNG, WebP oder GIF.");
        }

        var key = $"{tenantId}/{Guid.NewGuid():N}";
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, ct);
        return (key, type, bytes.Length, null);
    }

    public Stream? Open(string key)
    {
        var path = PathOf(key);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    public void Delete(string key)
    {
        var path = PathOf(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private string PathOf(string key)
    {
        if (!KeyPattern().IsMatch(key))
        {
            throw new ArgumentException("Ungültiger Bildschlüssel.", nameof(key));
        }

        var path = Path.GetFullPath(Path.Combine(Root, key));
        return path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path : throw new ArgumentException("Ungültiger Bildschlüssel.", nameof(key));
    }
}

/// <summary>
/// The long description of an article as simple formatting, safe by construction: every character is encoded first, then only these marks become HTML –
/// <c>## Überschrift</c>, <c>- Punkt</c> (a list), <c>**fett**</c>, <c>*kursiv*</c>, empty lines between paragraphs. No links, no HTML from the text.
/// </summary>
public static partial class ProductText
{
    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?!\*)")]
    private static partial Regex Italic();

    public static string ToHtml(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var html = new StringBuilder();
        var paragraph = new List<string>();
        var inList = false;
        void Flush()
        {
            if (paragraph.Count > 0)
            {
                html.Append("<p>").Append(string.Join("<br>", paragraph)).Append("</p>");
                paragraph.Clear();
            }
        }

        void CloseList()
        {
            if (inList)
            {
                html.Append("</ul>");
                inList = false;
            }
        }

        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                Flush();
                CloseList();
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("# ", StringComparison.Ordinal))
            {
                Flush();
                CloseList();
                html.Append("<h3>").Append(Inline(line.TrimStart('#').Trim())).Append("</h3>");
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
            {
                Flush();
                if (!inList)
                {
                    html.Append("<ul>");
                    inList = true;
                }

                html.Append("<li>").Append(Inline(line[2..].Trim())).Append("</li>");
            }
            else
            {
                CloseList();
                paragraph.Add(Inline(line.Trim()));
            }
        }

        Flush();
        CloseList();
        return html.ToString();
    }

    private static string Inline(string text) => Italic().Replace(Bold().Replace(WebUtility.HtmlEncode(text), "<strong>$1</strong>"), "<em>$1</em>");
}

/// <summary>The pictures of articles for other modules (<see cref="MatBiz.Sdk.Contracts.IProductImages"/>): only those of the active tenant.</summary>
public sealed class ProductImageSource(ProductService products) : MatBiz.Sdk.Contracts.IProductImages
{
    public async Task<MatBiz.Sdk.Contracts.ProductImageFile?> OpenAsync(long imageId, CancellationToken ct = default)
        => await products.FindImageAsync(imageId, ct) is { } image && products.OpenImage(image.StorageKey) is { } stream
            ? new MatBiz.Sdk.Contracts.ProductImageFile(stream, image.ContentType, image.FileName)
            : null;
}

/// <summary>Articles created for other modules (<see cref="MatBiz.Sdk.Contracts.IProductCatalog"/>): with all the rules of <see cref="ProductService"/>.</summary>
public sealed class ProductCatalogSource(ProductService products) : MatBiz.Sdk.Contracts.IProductCatalog
{
    public async Task<MatBiz.Sdk.Contracts.ProductDraftResult> CreateAsync(MatBiz.Sdk.Contracts.ProductDraft draft, CancellationToken ct = default)
    {
        var vat = products.DefaultVatRate;
        var net = draft.GrossPrice is not { } gross ? (decimal?)null
            : draft.MarginScheme ? gross : Math.Round(gross / (1 + vat / 100m), 4, MidpointRounding.AwayFromZero);
        var name = draft.Name.Trim();
        var result = await products.CreateAsync(new ProductInput
        {
            Name = name.Length > 200 ? name[..200] : name,
            Description = draft.Description,
            SalesPrice = net,
            VatRate = vat,
            Gtin = draft.Gtin is { } gtin && Gtin.IsValid(gtin) ? gtin : null,
            Manufacturer = draft.Manufacturer,
            ManufacturerNumber = draft.ManufacturerNumber,
            Condition = draft.Condition,
            IsUnique = draft.IsUnique,
            MarginScheme = draft.MarginScheme,
        }, ct);
        if (!result.Succeeded)
        {
            foreach (var (content, _) in draft.Images)
            {
                await content.DisposeAsync();
            }

            return new MatBiz.Sdk.Contracts.ProductDraftResult(null, null, result.Errors);
        }

        foreach (var (content, fileName) in draft.Images)
        {
            await using (content)
            {
                await products.AddImageAsync(result.Value!.Id, content, fileName, draft.Name, ct);
            }
        }

        return new MatBiz.Sdk.Contracts.ProductDraftResult(result.Value!.Id, result.Value.Number, new Dictionary<string, string>());
    }
}
