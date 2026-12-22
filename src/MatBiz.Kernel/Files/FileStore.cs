using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace MatBiz.Kernel.Files;

/// <summary>What a store wrote: its key (with the scheme of the store), the size and the SHA-256 of the content.</summary>
/// <param name="Key">The key, <c>{scheme}:{path}</c>.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Sha256">The SHA-256, lower case hex.</param>
public sealed record SavedFile(string Key, long Size, string Sha256);

/// <summary>
/// Where the bytes of files lie (port of <c>IFileStore</c> of MatBill). A store makes up the key of a new file itself; a name a person chose
/// never becomes a path. The part of a key before the colon names the store (<see cref="Scheme"/>), so a later store (MatDrive, an NAS) does
/// not strand the files written before. Register another one as a scoped <see cref="IFileStore"/>.
/// </summary>
public interface IFileStore
{
    /// <summary>The scheme of the keys of this store (<c>local</c>).</summary>
    string Scheme { get; }

    /// <summary>
    /// Stores <paramref name="content"/> for <paramref name="companyId"/> under a key the store makes up; null when it is larger than
    /// <paramref name="maxBytes"/>, and then nothing is left behind.
    /// </summary>
    Task<SavedFile?> SaveAsync(long companyId, Stream content, long maxBytes, CancellationToken ct = default);

    /// <summary>The content under <paramref name="key"/>, to be disposed by the caller; null when there is none.</summary>
    /// <exception cref="ArgumentException">The key is not one of this store.</exception>
    Task<Stream?> OpenAsync(string key, CancellationToken ct = default);

    /// <summary>Removes the file under <paramref name="key"/> (only an upload whose row could not be saved); nothing when there is none.</summary>
    /// <exception cref="ArgumentException">The key is not one of this store.</exception>
    Task DeleteAsync(string key, CancellationToken ct = default);

    /// <summary>Whether there is a file under <paramref name="key"/>.</summary>
    /// <exception cref="ArgumentException">The key is not one of this store.</exception>
    Task<bool> ExistsAsync(string key, CancellationToken ct = default);
}

/// <summary>
/// The files in the data folder, <c>{data}/files</c> (port of <c>DocumentStore</c> of generation 2): the key <c>local:{companyId}/{yyyy}/{guid:N}</c>,
/// writing through a <c>.part</c> file that is renamed at the end (a broken upload leaves nothing behind), refused while it is read when it
/// grows beyond the limit, the SHA-256 counted on the way. Every key is checked against its pattern and against the root before it becomes a path.
/// </summary>
public sealed partial class LocalFileStore : IFileStore
{
    /// <summary>The scheme of the keys of this store.</summary>
    public const string LocalScheme = "local";

    /// <summary>The folder below the data folder.</summary>
    public const string FolderName = "files";

    private const int BufferSize = 81920;

    private readonly TimeProvider _clock;

    /// <param name="root">The folder of the files: <c>{data}/files</c>.</param>
    /// <param name="clock">The clock: the year in the key.</param>
    public LocalFileStore(string root, TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(clock);
        Root = Path.GetFullPath(root);
        _clock = clock;
    }

    /// <summary>The folder of the files.</summary>
    public string Root { get; }

    /// <inheritdoc />
    public string Scheme => LocalScheme;

    [GeneratedRegex("^[0-9]+/[0-9]{4}/[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex PathPattern();

    /// <inheritdoc />
    public async Task<SavedFile?> SaveAsync(long companyId, Stream content, long maxBytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegative(companyId);
        var key = $"{LocalScheme}:{companyId}/{_clock.GetUtcNow().UtcDateTime:yyyy}/{Guid.NewGuid():N}";
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".part";
        long size = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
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
            return new SavedFile(key, size, Convert.ToHexStringLower(sha.GetHashAndReset()));
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <inheritdoc />
    public Task<Stream?> OpenAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        return Task.FromResult<Stream?>(File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true) : null);
    }

    /// <inheritdoc />
    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(string key, CancellationToken ct = default) => Task.FromResult(File.Exists(PathOf(key)));

    /// <summary>The path of <paramref name="key"/>: only a key of this store, only below <see cref="Root"/>.</summary>
    private string PathOf(string key)
    {
        var prefix = LocalScheme + ":";
        if (key is null || !key.StartsWith(prefix, StringComparison.Ordinal) || !PathPattern().IsMatch(key[prefix.Length..]))
        {
            throw new ArgumentException("Not a key of the local store.", nameof(key));
        }

        var path = Path.GetFullPath(Path.Combine(Root, key[prefix.Length..]));
        return path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new ArgumentException("Not a key of the local store.", nameof(key));
    }
}

/// <summary>A stream that gives a head that was read already, then the rest of the stream it came from: the content from the start without rewinding.</summary>
internal sealed class HeadStream(byte[] head, int headLength, Stream rest) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_position < headLength)
        {
            var n = Math.Min(buffer.Length, headLength - _position);
            head.AsSpan(_position, n).CopyTo(buffer);
            _position += n;
            return n;
        }

        return rest.Read(buffer);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position < headLength)
        {
            var n = Math.Min(buffer.Length, headLength - _position);
            head.AsMemory(_position, n).CopyTo(buffer);
            _position += n;
            return ValueTask.FromResult(n);
        }

        return rest.ReadAsync(buffer, cancellationToken);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
