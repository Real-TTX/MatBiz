using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Domain.Files;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Files;

/// <summary>What a stored file is for (<see cref="IFiles.SaveAsync"/>).</summary>
public static class FilePurposes
{
    /// <summary>A file attached to a record (<see cref="IAttachments"/>).</summary>
    public const string Attachment = "attachment";
}

/// <summary>
/// The files of the actor's company, for every module instead of folders of its own: the key comes from the store, the kind from the bytes,
/// the size is limited (<see cref="FileOptions"/>). It checks no rights of a record: a module that keeps its own files (article pictures,
/// saved PDFs) checks its own; attached files go through <see cref="IAttachments"/>.
/// </summary>
public interface IFiles
{
    /// <summary>
    /// Stores an upload: first the file, then its row; when the row cannot be saved, the file is removed again.
    /// </summary>
    /// <param name="upload">The file.</param>
    /// <param name="purpose">What it is for (<see cref="FilePurposes"/>): lower case, digits and hyphens.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>no_company</c>, at the field <c>file</c>: <c>empty</c>, <c>too_large</c>, <c>type_not_allowed</c>, <c>type_mismatch</c>.</exception>
    Task<FileDto> SaveAsync(FileUpload upload, string purpose, CancellationToken ct = default);

    /// <summary>
    /// Stores a file MatBiz made itself (S-02: the export for the tax adviser): as <see cref="SaveAsync"/>, but the limits of uploads (size, allowed endings) are not its limits. Never for bytes a
    /// person or another system sent.
    /// </summary>
    /// <param name="made">The file.</param>
    /// <param name="purpose">What it is for.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>no_company</c>, <c>empty</c>.</exception>
    Task<FileDto> SaveMadeAsync(FileUpload made, string purpose, CancellationToken ct = default);

    /// <summary>A file of the actor's company; null when there is none with this id.</summary>
    Task<FileDto?> FindAsync(Guid id, CancellationToken ct = default);

    /// <summary>The content of a file of the actor's company; null when there is none (or its bytes are gone).</summary>
    Task<FileContent?> OpenAsync(Guid id, CancellationToken ct = default);

    /// <summary>Which of <paramref name="ids"/> cannot be opened: no file of the actor's company, or its bytes are gone. Nothing is read.</summary>
    Task<IReadOnlySet<Guid>> MissingAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

/// <summary>The files of the kernel (<see cref="IFiles"/>).</summary>
internal sealed partial class FileService : IFiles
{
    /// <summary>The name of the field of the file in errors.</summary>
    public const string Field = "file";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IEnumerable<IFileStore> _stores;
    private readonly FileOptions _options;

    public FileService(IBizHost host, KernelDbContext db, IEnumerable<IFileStore> stores, FileOptions options)
    {
        _host = host;
        _db = db;
        _stores = stores;
        _options = options;
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex PurposePattern();

    public Task<FileDto> SaveAsync(FileUpload upload, string purpose, CancellationToken ct = default) => KeepAsync(upload, purpose, made: false, ct);

    public Task<FileDto> SaveMadeAsync(FileUpload made, string purpose, CancellationToken ct = default) => KeepAsync(made, purpose, made: true, ct);

    private async Task<FileDto> KeepAsync(FileUpload upload, string purpose, bool made, CancellationToken ct)
    {
        var row = await StoreAsync(upload, purpose, ct, made);
        try
        {
            _db.Add(row);
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await ForgetAsync(row);
            throw;
        }

        return ToDto(row);
    }

    public async Task<FileDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var row = await _db.Set<StoredFile>().AsNoTracking().FirstOrDefaultAsync(f => f.AppId == id, ct);
        return row is null ? null : ToDto(row);
    }

    public async Task<FileContent?> OpenAsync(Guid id, CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var row = await _db.Set<StoredFile>().AsNoTracking().FirstOrDefaultAsync(f => f.AppId == id, ct);
        return row is null ? null : await ContentAsync(row, ct);
    }

    public async Task<IReadOnlySet<Guid>> MissingAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var missing = ids.ToHashSet();
        if (missing.Count == 0 || _host.Actor.CompanyId is null)
        {
            return missing;
        }

        foreach (var file in await _db.Set<StoredFile>().AsNoTracking().Where(f => ids.Contains(f.AppId)).Select(f => new { f.AppId, f.StorageKey }).ToListAsync(ct))
        {
            if (StoreOf(file.StorageKey) is { } store && await store.ExistsAsync(file.StorageKey, ct))
            {
                missing.Remove(file.AppId);
            }
        }

        return missing;
    }

    /// <summary>
    /// Checks the upload, writes its bytes to the store and returns the row (not added to the context, not saved): the caller saves it, and
    /// calls <see cref="ForgetAsync"/> when that fails.
    /// </summary>
    internal async Task<StoredFile> StoreAsync(FileUpload upload, string purpose, CancellationToken ct, bool made = false)
    {
        ArgumentNullException.ThrowIfNull(upload);
        if (purpose is null || !PurposePattern().IsMatch(purpose))
        {
            throw new ArgumentException("A purpose is lower case letters, digits and hyphens.", nameof(purpose));
        }

        var actor = _host.Actor;
        var companyId = actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");
        if (upload.Content is null || upload.Length <= 0)
        {
            throw Error("empty", "files.Error.Empty");
        }

        if (!made && upload.Length > _options.MaxBytes)
        {
            throw TooLarge();
        }

        var name = FileNames.Clean(upload.FileName);
        var extension = FileTypes.ExtensionOf(name);
        if (!made && !_options.Allowed.Contains(extension))
        {
            throw NotAllowed();
        }

        // the first bytes tell the kind; they are kept and written first, the stream is never rewound
        var head = new byte[FileTypes.HeadLength];
        var length = 0;
        int read;
        while (length < head.Length && (read = await upload.Content.ReadAsync(head.AsMemory(length), ct)) > 0)
        {
            length += read;
        }

        var detection = FileTypes.Detect(head.AsSpan(0, length), name);
        if (detection.Kind is not { } kind)
        {
            throw detection.Refusal switch
            {
                FileRefusal.Empty => Error("empty", "files.Error.Empty"),
                FileRefusal.Mismatch => Error("type_mismatch", "files.Error.Mismatch", extension),
                _ => NotAllowed(),
            };
        }

        var saved = await WriteStore.SaveAsync(companyId, new HeadStream(head, length, upload.Content), made ? long.MaxValue : _options.MaxBytes, ct) ?? throw TooLarge();
        if (saved.Size == 0)
        {
            await WriteStore.DeleteAsync(saved.Key, ct);
            throw Error("empty", "files.Error.Empty");
        }

        return new StoredFile
        {
            AppId = Guid.CreateVersion7(),
            FileName = name,
            ContentType = kind.ContentType,
            Size = saved.Size,
            Sha256 = saved.Sha256,
            StorageKey = saved.Key,
            Purpose = purpose,
            CreatedByName = actor.PersonId is null || actor.DisplayName.Length == 0 ? null : Cut(actor.DisplayName, StoredFile.CreatedByLength),
        };
    }

    /// <summary>Removes the bytes of a row that could not be saved, and the row from the context.</summary>
    internal async Task ForgetAsync(StoredFile row)
    {
        _db.Entry(row).State = EntityState.Detached;
        if (StoreOf(row.StorageKey) is { } store)
        {
            await store.DeleteAsync(row.StorageKey, CancellationToken.None);
        }
    }

    /// <summary>The content of <paramref name="row"/>; null when its store or its bytes are gone.</summary>
    internal async Task<FileContent?> ContentAsync(StoredFile row, CancellationToken ct)
    {
        if (StoreOf(row.StorageKey) is not { } store || await store.OpenAsync(row.StorageKey, ct) is not { } stream)
        {
            return null;
        }

        return new FileContent(stream, row.FileName, row.ContentType);
    }

    internal static FileDto ToDto(StoredFile row) => new(
        row.AppId,
        row.FileName,
        row.ContentType,
        row.Size,
        row.Sha256,
        new DateTimeOffset(DateTime.SpecifyKind(row.CreateDate, DateTimeKind.Utc)),
        row.CreatedByName);

    /// <summary>The store new files go to: the local one.</summary>
    private IFileStore WriteStore =>
        _stores.FirstOrDefault(s => s.Scheme == LocalFileStore.LocalScheme) ?? throw new InvalidOperationException("No local file store is registered.");

    private IFileStore? StoreOf(string key)
    {
        var colon = key.IndexOf(':', StringComparison.Ordinal);
        return colon <= 0 ? null : _stores.FirstOrDefault(s => s.Scheme == key[..colon]);
    }

    private BizException TooLarge() => Error("too_large", "files.Error.TooLarge", _options.MaxSizeMbClamped);

    private BizException NotAllowed() => Error("type_not_allowed", "files.Error.NotAllowed", string.Join(", ", _options.Allowed));

    private static BizException Error(string code, string textKey, params object[] args) => new(code, textKey, args) { Field = Field };

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;
}
