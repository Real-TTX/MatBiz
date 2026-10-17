using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace MatBiz.Modules.Documents.Services;

/// <summary>What the store wrote: where, how large, and the SHA-256 of the content.</summary>
public sealed record StoredFile(string Key, long Size, string Sha256);

/// <summary>
/// The files of the documents, below the data folder of the module (<c>/data/modules/documents/files</c>, part of a backup with files). A file gets a
/// key the store makes up (<c>{tenant}/{yyyy}/{guid}</c>): a name a person chose never becomes a path. Writing goes to a temporary file first, so a
/// broken upload leaves nothing behind; a file that grows beyond the limit is refused while it is read.
/// </summary>
public sealed partial class DocumentStore(string root, TimeProvider clock)
{
    [GeneratedRegex("^[0-9]+/[0-9]{4}/[0-9a-f]{32}$")]
    private static partial Regex KeyPattern();

    public string Root { get; } = Path.GetFullPath(root);

    /// <summary>Stores the content of <paramref name="content"/>; null when it is larger than <paramref name="maxBytes"/>.</summary>
    public async Task<StoredFile?> SaveAsync(long tenantId, Stream content, long maxBytes, CancellationToken ct)
    {
        var key = $"{tenantId}/{clock.GetUtcNow().UtcDateTime:yyyy}/{Guid.NewGuid():N}";
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        long size = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    size += read;
                    if (size > maxBytes)
                    {
                        break;
                    }

                    sha.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                }
            }

            if (size > maxBytes)
            {
                File.Delete(temp);
                return null;
            }

            File.Move(temp, path);
            return new StoredFile(key, size, Convert.ToHexStringLower(sha.GetHashAndReset()));
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    public Stream? Open(string key)
    {
        var path = PathOf(key);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    /// <summary>Removes a file (only for an upload whose database row could not be saved; deleted documents keep their files).</summary>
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
            throw new ArgumentException("Ungültiger Speicherschlüssel.", nameof(key));
        }

        var path = Path.GetFullPath(Path.Combine(Root, key));
        return path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path : throw new ArgumentException("Ungültiger Speicherschlüssel.", nameof(key));
    }
}
