using System.Security.Cryptography;
using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Lists;
using MatBiz.Documents.Data;
using MatBiz.Documents.Models;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;
using IoFileOptions = System.IO.FileOptions;

namespace MatBiz.Documents.Business;

/// <summary>
/// The business rules of filed documents (port of generation 2's <c>DocumentService</c>, on DTOs), for the pages and the API alike: upload,
/// versions, describe, delete, open. The files go through the kernel's file store (<see cref="IFiles"/>, K-15): its settings
/// <c>files.maxSizeMb</c> and <c>files.extensions</c> and its recognition of the kind of a file hold here too. Everything happens in the company of
/// the one who acts; a file of another company is out of reach because a file is found only through its row.
/// </summary>
public sealed class DocumentService
{
    /// <summary>The id of the list of documents (saved views are kept under it).</summary>
    public const string ListId = "documents.documents";

    /// <summary>What the kernel's file store keeps the files of this module for.</summary>
    public const string FilePurpose = "document";

    private readonly IBizHost _host;
    private readonly DocumentsDbContext _db;
    private readonly IFiles _files;
    private readonly ICustomFields _fields;
    private readonly ILookups _lookups;

    // the context is internal, so the constructor is too: the module registers a factory (DocumentsModule.ConfigureServices)
    internal DocumentService(IBizHost host, DocumentsDbContext db, IFiles files, ICustomFields fields, ILookups lookups)
    {
        _host = host;
        _db = db;
        _files = files;
        _fields = fields;
        _lookups = lookups;
    }

    /// <summary>The list of documents (K-12): search in title, file name, description and tags; filters kind and tag; four sorts.</summary>
    private static readonly ListSpec<Document> DocumentList = new()
    {
        Id = ListId,
        Title = "documents.List.Title",
        Search = (documents, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return documents.Where(d =>
                EF.Functions.ILike(d.Title, pattern, SqlLike.Escape)
                || EF.Functions.ILike(d.FileName, pattern, SqlLike.Escape)
                || (d.Description != null && EF.Functions.ILike(d.Description, pattern, SqlLike.Escape))
                || d.Tags.Any(t => EF.Functions.ILike(t, pattern, SqlLike.Escape)));
        },
        Sorts =
        [
            SortSpec<Document>.By("updated", "documents.List.Sort.Updated", d => d.UpdateDate),
            SortSpec<Document>.By("title", "documents.List.Sort.Title", d => d.Title),
            SortSpec<Document>.By("size", "documents.List.Sort.Size", d => d.Size),
            SortSpec<Document>.By("created", "documents.List.Sort.Created", d => d.CreateDate),
        ],
        DefaultSort = "updated",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("title", "documents.Column.Title", Fixed: true),
            new ColumnSpec("kind", "documents.Column.Kind"),
            new ColumnSpec("file", "documents.Column.File"),
            new ColumnSpec("size", "documents.Column.Size", Numeric: true),
            new ColumnSpec("version", "documents.Column.Version", Numeric: true),
            new ColumnSpec("updated", "documents.Column.Updated"),
        ],
    };

    /// <summary>What the list of documents offers, in the language of the one who acts: the kinds of the company and the tags in use as filters.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => (await SpecAsync(ct)).Describe(_host.Actor.Language);

    /// <summary>One page of the documents of the company (search, filters, sort, page of <paramref name="request"/>); an empty page without a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="DocumentsModule.Read"/>.</exception>
    public async Task<PageResult<FiledDocumentListItemDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _host.Actor.Demand(DocumentsModule.Read);
        if (_host.Actor.CompanyId is null)
        {
            return new PageResult<FiledDocumentListItemDto>([], 0, 0, 1, DocumentList.PageSize);
        }

        var page = await ListRunner.RunAsync(
            _db.Document.AsNoTracking(),
            request,
            await SpecAsync(ct),
            d => new FiledDocumentListItemDto(d.AppId, d.Title, d.KindKey, d.KindKey, d.FileName, d.ContentType, d.Size, d.CurrentVersion, d.Tags, d.Revision)
            {
                Created = d.CreateDate,
                Updated = d.UpdateDate,
            },
            ct);
        var kinds = await KindLabelsAsync(ct);
        return page with { Items = [.. page.Items.Select(i => i with { KindLabel = kinds.GetValueOrDefault(i.Kind, i.Kind) })] };
    }

    /// <summary>One document of the company with its versions; null when there is none with this id (or it is deleted, or of another company).</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="DocumentsModule.Read"/>.</exception>
    public async Task<FiledDocumentDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        (await GetManyAsync([id], ct)).FirstOrDefault();

    /// <summary>The documents of <paramref name="ids"/> that the company has, with their versions (for <c>GET changes</c>).</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="DocumentsModule.Read"/>.</exception>
    public async Task<IReadOnlyList<FiledDocumentDto>> GetManyAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        _host.Actor.Demand(DocumentsModule.Read);
        if (_host.Actor.CompanyId is null || ids.Count == 0)
        {
            return [];
        }

        var documents = await _db.Document.AsNoTracking().Include(d => d.Versions).Where(d => ids.Contains(d.AppId)).ToListAsync(ct);
        if (documents.Count == 0)
        {
            return [];
        }

        var kinds = await KindLabelsAsync(ct);
        return [.. documents.Select(d => ToDto(d, kinds))];
    }

    /// <summary>
    /// Uploads a new document with its first version: the file goes to the kernel's file store, the title without one is the file name
    /// without its ending, the kind without one is <c>other</c>. The input is checked before the file is stored. Publishes
    /// <see cref="DocumentsModule.CreatedEvent"/>.
    /// </summary>
    /// <param name="input">What describes the document; <see cref="FiledDocumentInput.Id"/> is the id a client chose (or null).</param>
    /// <param name="upload">The file.</param>
    /// <param name="comment">A comment on the first version.</param>
    /// <param name="custom">The custom fields of a form (key → texts); null takes <see cref="FiledDocumentInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException">
    /// <c>forbidden</c> (without <see cref="DocumentsModule.Write"/>), <c>no_company</c>, <c>too_long</c>, <c>invalid</c> (an unknown kind, a
    /// custom field: <see cref="DocumentFieldsException"/>), at the field <c>file</c>: <c>empty</c>, <c>too_large</c>, <c>type_not_allowed</c>,
    /// <c>type_mismatch</c>.
    /// </exception>
    public async Task<FiledDocumentDto> CreateAsync(
        FiledDocumentInput input,
        FileUpload upload,
        string? comment = null,
        IReadOnlyDictionary<string, string[]>? custom = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(upload);
        RequireCompany();
        _host.Actor.Demand(DocumentsModule.Write);
        var title = Title(input.Title, required: false);
        var kind = await KindAsync(input.Kind, null, ct);
        var description = Description(input.Description);
        var tags = Tags(input.Tags);
        var values = await CustomAsync(input, custom, null, ct);
        var note = Comment(comment);

        var file = await _files.SaveAsync(upload, FilePurpose, ct);
        var document = new Document
        {
            AppId = input.Id is { } chosen && chosen != Guid.Empty ? chosen : Guid.CreateVersion7(),
            Title = title.Length > 0 ? title : Cut(Path.GetFileNameWithoutExtension(file.FileName), Document.TitleLength),
            KindKey = kind,
            Description = description,
            Tags = tags,
            CustomValues = values,
        };
        if (document.Title.Length == 0)
        {
            document.Title = file.FileName;
        }

        var version = NewVersion(1, file, note);
        document.Versions.Add(version);
        Current(document, version);
        _db.Document.Add(document);
        _db.Publish(DocumentsModule.CreatedEvent, 1, Payload(document));
        await _db.SaveChangesAsync(ct);
        return ToDto(document, await KindLabelsAsync(ct));
    }

    /// <summary>
    /// A new file for a document: it becomes the current version, the old ones stay. The same content as the current version is refused with
    /// <c>same_content</c> (before it is stored when the sizes match). Publishes <see cref="DocumentsModule.VersionAddedEvent"/>.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>too_long</c> (the comment), at the field <c>file</c>: <c>same_content</c> and the
    /// codes of the file store.
    /// </exception>
    public async Task<FiledDocumentDto> AddVersionAsync(Guid id, FileUpload upload, string? comment = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        RequireCompany();
        _host.Actor.Demand(DocumentsModule.Write);
        var note = Comment(comment);
        var document = await FindAsync(id, ct);
        var current = document.Versions.FirstOrDefault(v => v.Number == document.CurrentVersion);

        FileDto file;
        await using (var checkedUpload = await SameContentCheckAsync(upload, current, ct))
        {
            file = await _files.SaveAsync(checkedUpload.Upload, FilePurpose, ct);
        }

        // the sender may have named another length than the file has: the store's hash decides (the stored copy stays, like every file)
        if (current is not null && string.Equals(current.Sha256, file.Sha256, StringComparison.Ordinal))
        {
            throw SameContent();
        }

        var version = NewVersion(document.Versions.Count == 0 ? 1 : document.Versions.Max(v => v.Number) + 1, file, note);
        document.Versions.Add(version);
        Current(document, version);
        _db.Publish(DocumentsModule.VersionAddedEvent, 1, Payload(document));
        await _db.SaveChangesAsync(ct);
        return ToDto(document, await KindLabelsAsync(ct));
    }

    /// <summary>Changes what describes a document: title (required), kind, description, tags, custom fields. Publishes <see cref="DocumentsModule.ChangedEvent"/>.</summary>
    /// <param name="id">The document.</param>
    /// <param name="input">What describes it now.</param>
    /// <param name="revision">The revision the caller saw; another one stored now is a <see cref="BizConflictException"/>. Null checks nothing.</param>
    /// <param name="custom">The custom fields of a form (key → texts); null takes <see cref="FiledDocumentInput.CustomFields"/>.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>required</c>, <c>too_long</c>, <c>invalid</c>.</exception>
    public async Task<FiledDocumentDto> SaveAsync(
        Guid id,
        FiledDocumentInput input,
        long? revision,
        IReadOnlyDictionary<string, string[]>? custom = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        RequireCompany();
        _host.Actor.Demand(DocumentsModule.Write);
        var document = await FindAsync(id, ct);
        _db.ExpectRevision(document, revision);
        var title = Title(input.Title, required: true);
        var kind = await KindAsync(input.Kind, document.KindKey, ct);
        var description = Description(input.Description);
        var tags = Tags(input.Tags);
        var values = await CustomAsync(input, custom, document.CustomValues, ct);

        document.Title = title;
        document.KindKey = kind;
        document.Description = description;
        document.Tags = tags;
        document.CustomValues = values;
        _db.Publish(DocumentsModule.ChangedEvent, 1, Payload(document));
        await _db.SaveChangesAsync(ct);
        return ToDto(document, await KindLabelsAsync(ct));
    }

    /// <summary>
    /// Deletes a document softly, with all its versions; the files stay in the store (a restore of the rows finds them again). Publishes
    /// <see cref="DocumentsModule.DeletedEvent"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c> (without <see cref="DocumentsModule.Delete"/>), <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task DeleteAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        RequireCompany();
        _host.Actor.Demand(DocumentsModule.Delete);
        var document = await FindAsync(id, ct);
        _db.ExpectRevision(document, revision);
        _db.DocumentVersion.RemoveRange(document.Versions);
        _db.Document.Remove(document);
        _db.Publish(DocumentsModule.DeletedEvent, 1, Payload(document));
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>The file of a version (the current one without <paramref name="version"/>); null when there is no such document, version or file.</summary>
    /// <exception cref="BizException"><c>forbidden</c> without <see cref="DocumentsModule.Read"/>.</exception>
    public async Task<FileContent?> OpenAsync(Guid id, int? version = null, CancellationToken ct = default)
    {
        _host.Actor.Demand(DocumentsModule.Read);
        if (_host.Actor.CompanyId is null)
        {
            return null;
        }

        var row = await _db.DocumentVersion.AsNoTracking()
            .Where(v => v.Document.AppId == id && v.Number == (version ?? v.Document.CurrentVersion))
            .Select(v => new { v.FileId, v.FileName, v.ContentType })
            .FirstOrDefaultAsync(ct);
        if (row is null || await _files.OpenAsync(row.FileId, ct) is not { } content)
        {
            return null;
        }

        // the name and the type of the version, as it was uploaded
        return content with { FileName = row.FileName, ContentType = row.ContentType };
    }

    /// <summary>The kinds the company offers for a new choice (value list <c>documents.kind</c>), in their order.</summary>
    public async Task<IReadOnlyList<LookupValueDto>> KindsAsync(CancellationToken ct = default) =>
        _host.Actor.CompanyId is null ? [] : await _lookups.ValuesAsync(DocumentsModule.KindList, false, ct);

    /// <summary>The tags in use in the company, sorted, at most 200 (suggestions of a form, options of the filter).</summary>
    public async Task<IReadOnlyList<string>> TagsAsync(CancellationToken ct = default)
    {
        if (_host.Actor.CompanyId is null || !_host.Actor.Has(DocumentsModule.Read))
        {
            return [];
        }

        return await _db.Document.AsNoTracking().SelectMany(d => d.Tags).Distinct().OrderBy(t => t).Take(200).ToListAsync(ct);
    }


    /// <summary>The payload of the events of <paramref name="document"/>: what it is, never its content or where its file lies.</summary>
    internal static FiledDocumentEvent Payload(Document document) =>
        new(document.AppId, document.Title, document.KindKey, document.FileName, document.ContentType, document.Size, document.CurrentVersion);

    // ------------------------------------------------------------------------------------------------------------- the list

    /// <summary>The list with the filters of this company: its kinds, its tags in use and its custom fields (their options are its own words).</summary>
    private async Task<ListSpec<Document>> SpecAsync(CancellationToken ct)
    {
        if (_host.Actor.CompanyId is null)
        {
            return DocumentList;
        }

        var language = _host.Actor.Language;
        var kinds = await _lookups.ValuesAsync(DocumentsModule.KindList, true, ct);
        var tags = await TagsAsync(ct);
        var custom = await _fields.FiltersAsync(DocumentsModule.DocumentType, ct);
        var list = DocumentList with
        {
            Filters =
            [
                new FilterSpec<Document>(
                    "kind",
                    Kernel.Texts.Text.In(language, "documents.List.Filter.Kind"),
                    [.. kinds.Select(k => new FilterOptionDto(k.Key, k.Label))],
                    (documents, value) => documents.Where(d => d.KindKey == value)) { Literal = true },
                new FilterSpec<Document>(
                    "tag",
                    Kernel.Texts.Text.In(language, "documents.List.Filter.Tag"),
                    [.. tags.Select(t => new FilterOptionDto(t, t))],
                    (documents, value) => documents.Where(d => d.Tags.Contains(value))) { Literal = true },
            ],
        };
        return list.WithCustomFields(DocumentsModule.DocumentType, d => d.CustomValues, custom);
    }

    /// <summary>The names of the kinds of the company by key (switched-off ones too: a document keeps its kind).</summary>
    private async Task<Dictionary<string, string>> KindLabelsAsync(CancellationToken ct) =>
        (await _lookups.ValuesAsync(DocumentsModule.KindList, true, ct)).ToDictionary(k => k.Key, k => k.Label, StringComparer.Ordinal);

    // ------------------------------------------------------------------------------------------------------------- the rules

    private void RequireCompany()
    {
        if (_host.Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    private async Task<Document> FindAsync(Guid id, CancellationToken ct) =>
        await _db.Document.Include(d => d.Versions).FirstOrDefaultAsync(d => d.AppId == id, ct)
        ?? throw new BizException("not_found", "documents.Error.NotFound");

    /// <summary>The trimmed title: at most <see cref="Document.TitleLength"/> characters; empty only when not <paramref name="required"/>.</summary>
    private static string Title(string? title, bool required)
    {
        var text = title?.Trim() ?? string.Empty;
        if (required && text.Length == 0)
        {
            throw new BizException("required", "documents.Error.TitleRequired") { Field = nameof(FiledDocumentInput.Title) };
        }

        if (text.Length > Document.TitleLength)
        {
            throw new BizException("too_long", "documents.Error.TitleTooLong", Document.TitleLength) { Field = nameof(FiledDocumentInput.Title) };
        }

        return text;
    }

    /// <summary>
    /// The key of the kind: empty is <c>other</c>; else an active value of the list <c>documents.kind</c>, or the one the document has (a value
    /// switched off stays valid for a document that has it).
    /// </summary>
    private async Task<string> KindAsync(string? kind, string? previous, CancellationToken ct)
    {
        var key = kind?.Trim() ?? string.Empty;
        if (key.Length == 0)
        {
            return previous ?? DocumentKinds.Other;
        }

        if (string.Equals(key, previous, StringComparison.Ordinal))
        {
            return key;
        }

        var values = await _lookups.ValuesAsync(DocumentsModule.KindList, true, ct);
        if (values.Any(v => v.Active && string.Equals(v.Key, key, StringComparison.Ordinal)))
        {
            return key;
        }

        throw new BizException("invalid", "documents.Error.KindUnknown", key) { Field = nameof(FiledDocumentInput.Kind) };
    }

    private static string? Description(string? description)
    {
        var text = description?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length > Document.DescriptionLength
            ? throw new BizException("too_long", "documents.Error.DescriptionTooLong", Document.DescriptionLength) { Field = nameof(FiledDocumentInput.Description) }
            : text;
    }

    /// <summary>The tags trimmed, without empty ones and doubles (case does not count); at most <see cref="Document.MaxTags"/> of at most <see cref="Document.TagLength"/> characters.</summary>
    private static List<string> Tags(IReadOnlyList<string>? tags)
    {
        var list = (tags ?? []).Select(t => t?.Trim() ?? string.Empty).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Any(t => t.Length > Document.TagLength))
        {
            throw new BizException("too_long", "documents.Error.TagTooLong", Document.TagLength) { Field = nameof(FiledDocumentInput.Tags) };
        }

        if (list.Count > Document.MaxTags)
        {
            throw new BizException("invalid", "documents.Error.TooManyTags", Document.MaxTags) { Field = nameof(FiledDocumentInput.Tags) };
        }

        return list;
    }

    private static string? Comment(string? comment)
    {
        var text = comment?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length > DocumentVersion.CommentLength
            ? throw new BizException("too_long", "documents.Error.CommentTooLong", DocumentVersion.CommentLength) { Field = "comment" }
            : text;
    }

    /// <summary>The custom fields checked and merged into <paramref name="previous"/>: those of a form, else those of the input.</summary>
    private async Task<string?> CustomAsync(FiledDocumentInput input, IReadOnlyDictionary<string, string[]>? custom, string? previous, CancellationToken ct)
    {
        var values = custom ?? CustomFieldJson.Read(input.CustomFields);
        var result = await _fields.ValidateAsync(DocumentsModule.DocumentType, values, previous, ct);
        return result.Succeeded ? result.Json : throw new DocumentFieldsException(result.Errors);
    }

    private static BizException SameContent() => new("same_content", "documents.Error.SameContent") { Field = "file" };

    /// <summary>
    /// Refuses an upload whose content is that of <paramref name="current"/> before anything is stored: only when the sizes match it is read
    /// into a temporary file while its hash is made; otherwise (or when it differs) the same bytes go on to the store.
    /// </summary>
    private static async Task<CheckedUpload> SameContentCheckAsync(FileUpload upload, DocumentVersion? current, CancellationToken ct)
    {
        if (current is null || upload.Content is null || upload.Length != current.Size || current.Size <= 0)
        {
            return new CheckedUpload(upload, null);
        }

        var path = Path.Combine(Path.GetTempPath(), "matbiz-document-" + Guid.NewGuid().ToString("N"));
        var temp = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, IoFileOptions.DeleteOnClose | IoFileOptions.Asynchronous);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            long copied = 0;
            int read;

            // at most one byte more than the current file: a longer upload is not the same, and the rest stays in the sender's stream
            while (copied <= current.Size && (read = await upload.Content.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, current.Size + 1 - copied)), ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                await temp.WriteAsync(buffer.AsMemory(0, read), ct);
                copied += read;
            }

            if (copied == current.Size && string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), current.Sha256, StringComparison.Ordinal))
            {
                throw SameContent();
            }

            temp.Position = 0;
            return new CheckedUpload(upload with { Content = new JoinedStream(temp, upload.Content) }, temp);
        }
        catch
        {
            await temp.DisposeAsync();
            throw;
        }
    }

    private static DocumentVersion NewVersion(int number, FileDto file, string? comment) => new()
    {
        Number = number,
        FileId = file.Id,
        FileName = Cut(file.FileName, Document.FileNameLength),
        ContentType = Cut(file.ContentType, Document.ContentTypeLength),
        Size = file.Size,
        Sha256 = file.Sha256,
        Comment = comment,
        CreatedByName = file.CreatedBy is null ? null : Cut(file.CreatedBy, DocumentVersion.CreatedByLength),
    };

    private static void Current(Document document, DocumentVersion version)
    {
        document.CurrentVersion = version.Number;
        document.FileName = version.FileName;
        document.ContentType = version.ContentType;
        document.Size = version.Size;
    }

    private static FiledDocumentDto ToDto(Document d, IReadOnlyDictionary<string, string> kinds) =>
        new(d.AppId, d.Title, d.KindKey, kinds.GetValueOrDefault(d.KindKey, d.KindKey), d.Description, [.. d.Tags], d.CurrentVersion, d.FileName, d.ContentType, d.Size, d.Revision)
        {
            Created = d.CreateDate,
            Updated = d.UpdateDate,
            CustomFields = CustomFieldJson.Element(d.CustomValues),
            Versions =
            [
                .. d.Versions.OrderByDescending(v => v.Number).Select(v =>
                    new FiledDocumentVersionDto(v.Number, v.FileName, v.ContentType, v.Size, v.Sha256, v.Comment, v.CreateDate, v.CreatedByName)),
            ],
        };

    private static string Cut(string text, int max) => text.Length > max ? text[..max] : text;

    /// <summary>An upload and the temporary file it reads from (disposed with it); none when the upload goes on as it came.</summary>
    private sealed record CheckedUpload(FileUpload Upload, Stream? Temp) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Temp?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}

/// <summary>The custom fields of a document said no: every error by the key of its field (<c>cf.&lt;key&gt;</c> in a form).</summary>
public sealed class DocumentFieldsException : BizException
{
    /// <summary>The errors by the key of the field; the first one is the exception's own code, text and field.</summary>
    public DocumentFieldsException(IReadOnlyDictionary<string, CustomFieldError> errors)
        : base("invalid", First(errors).Value.TextKey, [.. First(errors).Value.Args])
    {
        Errors = errors;
        Field = "cf." + First(errors).Key;
    }

    /// <summary>The errors by the key of the field.</summary>
    public IReadOnlyDictionary<string, CustomFieldError> Errors { get; }

    private static KeyValuePair<string, CustomFieldError> First(IReadOnlyDictionary<string, CustomFieldError> errors) =>
        errors?.Count > 0 ? errors.First() : throw new ArgumentException("At least one error.", nameof(errors));
}

/// <summary>A stream that reads <paramref name="first"/> to its end and then <paramref name="rest"/>: a checked head and the rest of an upload.</summary>
internal sealed class JoinedStream(Stream first, Stream rest) : Stream
{
    private bool _firstDone;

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
        if (!_firstDone)
        {
            var n = first.Read(buffer);
            if (n > 0 || buffer.Length == 0)
            {
                return n;
            }

            _firstDone = true;
        }

        return rest.Read(buffer);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_firstDone)
        {
            var n = await first.ReadAsync(buffer, cancellationToken);
            if (n > 0 || buffer.Length == 0)
            {
                return n;
            }

            _firstDone = true;
        }

        return await rest.ReadAsync(buffer, cancellationToken);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
