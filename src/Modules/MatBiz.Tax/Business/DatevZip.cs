using System.Globalization;
using System.IO.Compression;
using System.Text;
using MatBiz.Domain.Transfer;

namespace MatBiz.Tax.Business;

/// <summary>
/// The ZIP of an export while it is written: into a temporary file that goes away with this object, one entry after another, so the papers of a whole year are never in memory together.
/// </summary>
internal sealed class DatevZip : IAsyncDisposable
{
    private const int BufferSize = 81920;

    /// <summary>The folder of the papers.</summary>
    private const string Papers = "Belege/";

    // a character the set does not have would be a mistake of DatevText: better no file than a wrong one
    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    private readonly FileStream _file = new(
        Path.Combine(Path.GetTempPath(), "matbiz-datev-" + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize,
        System.IO.FileOptions.DeleteOnClose | System.IO.FileOptions.Asynchronous);

    private readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly ZipArchive _archive;
    private bool _finished;

    public DatevZip() => _archive = new ZipArchive(_file, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);

    /// <summary>A file in the DATEV format: windows-1252, without a mark at its start.</summary>
    public Task AddTextAsync(string name, string text, CancellationToken ct) => AddAsync(name, Windows1252.GetBytes(text), ct);

    /// <summary>A list for people.</summary>
    public Task AddListAsync(string name, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows, CancellationToken ct) => AddAsync(name, Csv.Write(header, rows), ct);

    /// <summary>A paper, named like its document in the bookings; a second one of the same name gets a number.</summary>
    public async Task AddPaperAsync(string reference, string extension, Stream content, CancellationToken ct)
    {
        var safe = string.Concat(reference.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-'));
        var ending = extension.ToLowerInvariant();
        var name = safe + ending;
        for (var i = 2; !_names.Add(name); i++)
        {
            name = safe + "_" + i.ToString(CultureInfo.InvariantCulture) + ending;
        }

        await using var entry = await _archive.CreateEntry(Papers + name, CompressionLevel.Fastest).OpenAsync(ct);
        await content.CopyToAsync(entry, ct);
    }

    /// <summary>Closes the archive and gives its content from the start; the stream belongs to this object.</summary>
    public async Task<Stream> FinishAsync(CancellationToken ct)
    {
        _finished = true;
        await _archive.DisposeAsync();
        await _file.FlushAsync(ct);
        _file.Position = 0;
        return _file;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_finished)
        {
            await _archive.DisposeAsync();
        }

        await _file.DisposeAsync();
    }

    private async Task AddAsync(string name, byte[] bytes, CancellationToken ct)
    {
        await using var entry = await _archive.CreateEntry(name, CompressionLevel.Optimal).OpenAsync(ct);
        await entry.WriteAsync(bytes, ct);
    }
}
