using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace MatBiz.Bank.Business;

/// <summary>A statement file between its preview and its import.</summary>
/// <param name="AccountId">The account it was read for.</param>
/// <param name="FileName">Its name.</param>
/// <param name="Content">Its bytes.</param>
internal sealed record WaitingStatement(Guid AccountId, string? FileName, byte[] Content);

/// <summary>
/// The statement files that wait between the preview and the import, below <c>{data}/tmp/bank</c>: one folder per company, under a name the store makes up. A name from
/// outside is only ever one of these forms, and a file of another company is never found. What nobody takes over is removed after <see cref="Keep"/>, with the next preview.
/// </summary>
internal sealed class StatementStore(string dataDirectory, TimeProvider clock)
{
    /// <summary>How long a file waits.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromHours(1);

    /// <summary>The most files that wait for one company; the oldest go first.</summary>
    public const int Most = 50;

    private const int HeadLength = 20;

    private readonly string _root = Path.GetFullPath(Path.Combine(dataDirectory, "tmp", "bank"));

    /// <summary>Keeps a file; returns its name.</summary>
    public async Task<string> SaveAsync(long company, WaitingStatement file, CancellationToken ct)
    {
        var folder = Folder(company);
        Directory.CreateDirectory(folder);
        Clean(folder);
        var token = Guid.NewGuid().ToString("N");
        var name = Encoding.UTF8.GetBytes(file.FileName ?? string.Empty);
        var bytes = new byte[HeadLength + name.Length + file.Content.Length];
        file.AccountId.TryWriteBytes(bytes);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), name.Length);
        name.CopyTo(bytes, HeadLength);
        file.Content.CopyTo(bytes, HeadLength + name.Length);
        var path = Path.Combine(folder, token);
        await File.WriteAllBytesAsync(path, bytes, ct);
        File.SetLastWriteTimeUtc(path, clock.GetUtcNow().UtcDateTime);
        return token;
    }

    /// <summary>The file <paramref name="token"/> of the company; null when it is gone, too old, or no name of this store.</summary>
    public async Task<WaitingStatement?> ReadAsync(long company, string? token, CancellationToken ct)
    {
        if (!Guid.TryParseExact(token, "N", out var id) || Path.Combine(Folder(company), id.ToString("N")) is var path && !File.Exists(path) || Old(path))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, ct);
        var length = bytes.Length < HeadLength ? -1 : BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        return length < 0 || length > bytes.Length - HeadLength
            ? null
            : new WaitingStatement(new Guid(bytes.AsSpan(0, 16)), length == 0 ? null : Encoding.UTF8.GetString(bytes, HeadLength, length), bytes[(HeadLength + length)..]);
    }

    private string Folder(long company) => Path.Combine(_root, company.ToString(CultureInfo.InvariantCulture));

    private bool Old(string path) => File.GetLastWriteTimeUtc(path) < clock.GetUtcNow().UtcDateTime - Keep;

    private void Clean(string folder)
    {
        var files = new DirectoryInfo(folder).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        foreach (var file in files.Where((f, i) => i >= Most - 1 || Old(f.FullName)))
        {
            try
            {
                file.Delete();
            }
            catch (IOException)
            {
                // somebody reads it right now: it goes the next time
            }
        }
    }
}
