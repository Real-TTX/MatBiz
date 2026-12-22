using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Files;

/// <summary>What the one who acts may do with the attachments of one record.</summary>
/// <param name="CanRead">See them and download them.</param>
/// <param name="CanWrite">Add and remove them.</param>
public readonly record struct AttachmentRights(bool CanRead, bool CanWrite)
{
    /// <summary>Nothing.</summary>
    public static AttachmentRights None => default;
}

/// <summary>
/// The seam between attachments and the module that owns a kind of record: the module registers one per kind (a scoped
/// <see cref="IAttachmentAccess"/>, <see cref="FileServices.AddAttachmentAccess{T}"/>) and checks in it that the record exists in the
/// company and what the actor (<see cref="IBizHost.Actor"/>) may do with it. Without an owner of a kind, its attachments are closed.
/// </summary>
public interface IAttachmentAccess
{
    /// <summary>The kind of record this owner answers for (<c>contacts.contact</c>).</summary>
    string RecordType { get; }

    /// <summary>What the actor may do with the attachments of the record <paramref name="recordId"/> (its <c>AppId</c>); <see cref="AttachmentRights.None"/> when it does not exist.</summary>
    Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default);
}

/// <summary>
/// Files attached to any record (a contact, an article, a document) of the actor's company. The rights are those of the record, asked from
/// its owner (<see cref="IAttachmentAccess"/>). Removing is soft: the row is gone for everybody, the file stays in the store (retention).
/// </summary>
public interface IAttachments
{
    /// <summary>What the actor may do with the attachments of <paramref name="record"/> (<see cref="AttachmentRights.None"/> without an owner of its kind).</summary>
    Task<AttachmentRights> RightsAsync(RecordRef record, CancellationToken ct = default);

    /// <summary>The attachments of <paramref name="record"/> in their order.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    Task<IReadOnlyList<AttachmentDto>> ListAsync(RecordRef record, CancellationToken ct = default);

    /// <summary>How many attachments <paramref name="record"/> has (the number on the tab).</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    Task<int> CountAsync(RecordRef record, CancellationToken ct = default);

    /// <summary>Stores <paramref name="upload"/> and attaches it to <paramref name="record"/> at the end of its list; publishes <see cref="AttachmentEvents.Added"/>.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, at the field <c>note</c> <c>too_long</c>, at the field <c>file</c> <c>empty</c>, <c>too_large</c>, <c>type_not_allowed</c>, <c>type_mismatch</c>.</exception>
    Task<AttachmentDto> AddAsync(RecordRef record, FileUpload upload, string? note, CancellationToken ct = default);

    /// <summary>Removes an attachment (the file stays); publishes <see cref="AttachmentEvents.Removed"/>.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>, <c>forbidden</c>.</exception>
    Task RemoveAsync(Guid attachmentId, CancellationToken ct = default);

    /// <summary>An attached file, when it hangs on a record the actor may read.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>, <c>forbidden</c>.</exception>
    Task<FileDto> FileAsync(Guid fileId, CancellationToken ct = default);

    /// <summary>The content of an attached file for a download, when it hangs on a record the actor may read; the caller disposes it.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>not_found</c>, <c>forbidden</c>.</exception>
    Task<FileContent> OpenFileAsync(Guid fileId, CancellationToken ct = default);
}

/// <summary>The attachments of the kernel (<see cref="IAttachments"/>).</summary>
internal sealed class AttachmentService : IAttachments
{
    /// <summary>The name of the field of the note in errors.</summary>
    public const string NoteField = "note";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly FileService _files;
    private readonly IEnumerable<IAttachmentAccess> _owners;

    public AttachmentService(IBizHost host, KernelDbContext db, FileService files, IEnumerable<IAttachmentAccess> owners)
    {
        _host = host;
        _db = db;
        _files = files;
        _owners = owners;
    }

    public async Task<AttachmentRights> RightsAsync(RecordRef record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (_host.Actor.CompanyId is null || _owners.FirstOrDefault(o => o.RecordType == record.Type) is not { } owner)
        {
            return AttachmentRights.None;
        }

        return await owner.ForAsync(record.Id, ct);
    }

    public async Task<IReadOnlyList<AttachmentDto>> ListAsync(RecordRef record, CancellationToken ct = default)
    {
        await RequireAsync(record, write: false, ct);
        var rows = await Of(record).Include(a => a.StoredFile).OrderBy(a => a.SortOrder).ThenBy(a => a.Id).ToListAsync(ct);
        return [.. rows.Select(ToDto)];
    }

    public async Task<int> CountAsync(RecordRef record, CancellationToken ct = default)
    {
        await RequireAsync(record, write: false, ct);
        return await Of(record).CountAsync(ct);
    }

    public async Task<AttachmentDto> AddAsync(RecordRef record, FileUpload upload, string? note, CancellationToken ct = default)
    {
        await RequireAsync(record, write: true, ct);
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (text?.Length > Attachment.NoteLength)
        {
            throw new BizException("too_long", "files.Error.NoteTooLong", Attachment.NoteLength) { Field = NoteField };
        }

        var file = await _files.StoreAsync(upload, FilePurposes.Attachment, ct);
        Attachment attachment;
        try
        {
            var last = await Of(record).MaxAsync(a => (int?)a.SortOrder, ct) ?? 0;
            attachment = new Attachment
            {
                AppId = Guid.CreateVersion7(),
                RecordType = record.Type,
                RecordId = record.Id,
                StoredFile = file,
                Note = text,
                SortOrder = last + 1,
            };
            _db.Add(file);
            _db.Add(attachment);
            _db.Publish(AttachmentEvents.Added, AttachmentEvents.Version, Event(attachment));
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            _db.ChangeTracker.Clear();
            await _files.ForgetAsync(file);
            throw;
        }

        return ToDto(attachment);
    }

    public async Task RemoveAsync(Guid attachmentId, CancellationToken ct = default)
    {
        RequireCompany();
        var attachment = await _db.Set<Attachment>().Include(a => a.StoredFile).FirstOrDefaultAsync(a => a.AppId == attachmentId, ct)
                         ?? throw NotFound();
        await RequireAsync(attachment.AuditRoot, write: true, ct);
        _db.Remove(attachment);
        _db.Publish(AttachmentEvents.Removed, AttachmentEvents.Version, Event(attachment));
        await _db.SaveChangesAsync(ct);
    }

    public async Task<FileDto> FileAsync(Guid fileId, CancellationToken ct = default) =>
        FileService.ToDto(await ReadableFileAsync(fileId, ct));

    public async Task<FileContent> OpenFileAsync(Guid fileId, CancellationToken ct = default)
    {
        var file = await ReadableFileAsync(fileId, ct);
        return await _files.ContentAsync(file, ct) ?? throw NotFound();
    }

    /// <summary>The file when it hangs on at least one record the actor may read.</summary>
    private async Task<StoredFile> ReadableFileAsync(Guid fileId, CancellationToken ct)
    {
        RequireCompany();
        var attachments = await _db.Set<Attachment>().AsNoTracking().Include(a => a.StoredFile)
            .Where(a => a.StoredFile.AppId == fileId).ToListAsync(ct);
        if (attachments.Count == 0)
        {
            throw NotFound();
        }

        foreach (var attachment in attachments.DistinctBy(a => (a.RecordType, a.RecordId)))
        {
            if ((await RightsAsync(attachment.AuditRoot, ct)).CanRead)
            {
                return attachment.StoredFile;
            }
        }

        throw Forbidden();
    }

    private async Task RequireAsync(RecordRef record, bool write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        RequireCompany();
        var rights = await RightsAsync(record, ct);
        if (!(write ? rights.CanWrite : rights.CanRead))
        {
            throw Forbidden();
        }
    }

    private void RequireCompany()
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    private IQueryable<Attachment> Of(RecordRef record) =>
        _db.Set<Attachment>().AsNoTracking().Where(a => a.RecordType == record.Type && a.RecordId == record.Id);

    private static AttachmentDto ToDto(Attachment a) => new(a.AppId, FileService.ToDto(a.StoredFile), a.Note, a.SortOrder);

    private static AttachmentEvent Event(Attachment a) =>
        new(a.AppId, a.AuditRoot, a.StoredFile.AppId, a.StoredFile.FileName, a.StoredFile.Size);

    private static BizException NotFound() => new("not_found", "files.Error.NotFound");

    private static BizException Forbidden() => new("forbidden", "files.Error.Forbidden");
}
