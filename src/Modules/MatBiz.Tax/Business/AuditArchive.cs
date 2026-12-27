using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Home;

namespace MatBiz.Tax.Business;

/// <summary>
/// The ZIP for an auditor while it is written (S-03). Papers go into it one after another; the tables grow beside it in files of their own, because a ZIP takes one entry at a time, and go in at the end with
/// the list of all hashes. Everything lies in temporary files that go away with this object, so memory holds one paper and one row, not the period; the archive itself keeps the names of its entries.
/// </summary>
internal sealed class AuditArchive : IAsyncDisposable
{
    /// <summary>The name of the list of all files with their hashes, in the form of <c>sha256sum</c>.</summary>
    public const string Manifest = "sha256.txt";

    private const int BufferSize = 81920;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly FileStream _file = Temporary();
    private readonly FileStream _manifest = Temporary();
    private readonly List<AuditTable> _tables = [];
    private readonly ZipArchive _zip;
    private readonly CultureInfo _culture;
    private bool _finished;

    public AuditArchive(string language)
    {
        _culture = HomeClock.CultureOf(language);
        _zip = new ZipArchive(_file, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
    }

    /// <summary>How many files are in it, the list of the hashes too.</summary>
    public int Files { get; private set; }

    /// <summary>Begins a table; its columns are the keys the description explains.</summary>
    public async Task<AuditTable> TableAsync(string name, IReadOnlyList<string> columns, CancellationToken ct)
    {
        var table = new AuditTable(name, columns, Temporary(), _culture);
        _tables.Add(table);
        await table.BeginAsync(ct);
        return table;
    }

    /// <summary>A file with a content; gives its hash.</summary>
    public async Task<string> AddAsync(string name, Stream content, CompressionLevel level, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var entry = await _zip.CreateEntry(name, level).OpenAsync(ct))
        {
            var buffer = new byte[BufferSize];
            int read;
            while ((read = await content.ReadAsync(buffer, ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await entry.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }

        var hex = Convert.ToHexStringLower(hash.GetHashAndReset());
        await _manifest.WriteAsync(Utf8.GetBytes(hex + "  " + name + "\n"), ct);
        Files++;
        return hex;
    }

    /// <summary>A text for people.</summary>
    public async Task AddTextAsync(string name, string text, CancellationToken ct)
    {
        using var content = new MemoryStream([.. Encoding.UTF8.GetPreamble(), .. Utf8.GetBytes(text.ReplaceLineEndings("\r\n"))], writable: false);
        await AddAsync(name, content, CompressionLevel.Optimal, ct);
    }

    /// <summary>Puts the tables and the list of the hashes in and closes the archive; its content from the start, the stream belongs to this object.</summary>
    public async Task<Stream> FinishAsync(CancellationToken ct)
    {
        foreach (var table in _tables)
        {
            await AddAsync(table.Name, await table.EndAsync(ct), CompressionLevel.Optimal, ct);
        }

        // the list names every file but itself
        _manifest.Position = 0;
        await using (var entry = await _zip.CreateEntry(Manifest, CompressionLevel.Optimal).OpenAsync(ct))
        {
            await _manifest.CopyToAsync(entry, ct);
        }

        Files++;
        _finished = true;
        await _zip.DisposeAsync();
        await _file.FlushAsync(ct);
        _file.Position = 0;
        return _file;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_finished)
        {
            await _zip.DisposeAsync();
        }

        foreach (var table in _tables)
        {
            await table.DisposeAsync();
        }

        await _manifest.DisposeAsync();
        await _file.DisposeAsync();
    }

    /// <summary>
    /// Deletes what a server left behind that was killed while it wrote (S-03): on Linux a file of <see cref="Temporary"/> only goes when .NET closes it. For the start of the server, before it writes itself.
    /// </summary>
    /// <returns>How many files it deleted.</returns>
    public static int Sweep(string folder)
    {
        var gone = 0;
        foreach (var file in Directory.EnumerateFiles(folder, Prefix + "*"))
        {
            try
            {
                File.Delete(file);
                gone++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // on Windows somebody still has it open: it goes when that one closes it
            }
        }

        return gone;
    }

    private const string Prefix = "matbiz-audit-";

    private static FileStream Temporary() => new(
        Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N")), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize,
        System.IO.FileOptions.DeleteOnClose | System.IO.FileOptions.Asynchronous);
}

/// <summary>A table of an <see cref="AuditArchive"/>: semicolon, UTF-8 with a mark, numbers in the way of the language, days as <c>2026-11-30</c>.</summary>
internal sealed class AuditTable(string name, IReadOnlyList<string> columns, FileStream file, CultureInfo culture) : IAsyncDisposable
{
    private readonly StreamWriter _writer = new(file, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 65536, leaveOpen: true);

    public string Name => name;

    public IReadOnlyList<string> Columns => columns;

    /// <summary>How many rows it has.</summary>
    public int Rows { get; private set; }

    public Task BeginAsync(CancellationToken ct) => LineAsync(columns, ct);

    /// <summary>A row, a value per column.</summary>
    public async Task AddAsync(CancellationToken ct, params object?[] values)
    {
        if (values.Length != columns.Count)
        {
            throw new ArgumentException("Every row has a value for every column.", nameof(values));
        }

        Rows++;
        await LineAsync(values.Select(Text), ct);
    }

    /// <summary>The whole table from its start.</summary>
    public async Task<Stream> EndAsync(CancellationToken ct)
    {
        await _writer.FlushAsync(ct);
        file.Position = 0;
        return file;
    }

    public async ValueTask DisposeAsync()
    {
        await _writer.DisposeAsync();
        await file.DisposeAsync();
    }

    private Task LineAsync(IEnumerable<string> cells, CancellationToken ct) => _writer.WriteAsync((string.Join(';', cells.Select(Csv.Cell)) + "\r\n").AsMemory(), ct);

    private string Text(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        decimal number => number.ToString("0.00##########", culture),
        DateOnly day => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime at => DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
        Guid id => id.ToString("D"),
        bool yes => yes ? "1" : "0",
        IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}
