using System.Text.RegularExpressions;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// The uploaded files of imports until they are imported (port of generation 2's <c>TransferStore</c>): below <c>{data}/tmp/import</c>, one folder per
/// company, under a key the store makes up (<c>&lt;company&gt;/&lt;32 hex&gt;.csv</c>), never a name from outside. A key of another company is
/// never read, written or removed.
/// </summary>
internal sealed partial class TransferStore
{
    /// <summary>The folder below the data folder.</summary>
    public static readonly string Folder = Path.Combine("tmp", "import");

    private readonly string _root;

    public TransferStore(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(dataDirectory);
        _root = Path.GetFullPath(Path.Combine(dataDirectory, Folder));
    }

    /// <summary>The root folder of the store.</summary>
    public string Root => _root;

    [GeneratedRegex("^(?<company>[0-9]{1,19})/[0-9a-f]{32}\\.csv$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>Keeps <paramref name="bytes"/> for <paramref name="companyId"/>; returns the key.</summary>
    public async Task<string> SaveAsync(long companyId, byte[] bytes, CancellationToken ct)
    {
        var key = $"{companyId}/{Guid.NewGuid():N}.csv";
        var path = PathOf(companyId, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, bytes, ct);
        return key;
    }

    /// <summary>The bytes of <paramref name="key"/>; null when they are gone or the key is not of <paramref name="companyId"/>.</summary>
    public async Task<byte[]?> ReadAsync(long companyId, string? key, CancellationToken ct)
    {
        if (!Owns(companyId, key))
        {
            return null;
        }

        var path = PathOf(companyId, key!);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }

    /// <summary>Removes <paramref name="key"/> (nothing when it is gone or not of <paramref name="companyId"/>).</summary>
    public void Delete(long companyId, string? key)
    {
        if (Owns(companyId, key) && PathOf(companyId, key!) is var path && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>The keys of the files of <paramref name="companyId"/> with the time each was written (UTC).</summary>
    public IReadOnlyList<(string Key, DateTime Written)> FilesOf(long companyId)
    {
        var folder = Path.Combine(_root, companyId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(folder, "*.csv")
            .Select(f => ($"{companyId}/{Path.GetFileName(f)}", File.GetLastWriteTimeUtc(f)))
            .Where(f => Owns(companyId, f.Item1))];
    }

    /// <summary>Whether <paramref name="key"/> is a key of the store for <paramref name="companyId"/>.</summary>
    public static bool Owns(long companyId, string? key) =>
        key is not null && KeyPattern().Match(key) is { Success: true } match
        && match.Groups["company"].Value == companyId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private string PathOf(long companyId, string key)
    {
        if (!Owns(companyId, key))
        {
            throw new ArgumentException("Not a key of the store for this company.", nameof(key));
        }

        return Path.Combine(_root, key.Replace('/', Path.DirectorySeparatorChar));
    }
}
