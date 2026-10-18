using System.Globalization;
using MatBiz.Modules.Documents.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Documents.Services;

/// <summary>What describes a document (the file comes separately).</summary>
public sealed record DocumentInput
{
    public string? Title { get; init; }

    public DocumentKind Kind { get; init; } = DocumentKind.Other;

    public string? Description { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>The custom fields; left out, they stay as they are (a new upload checks none: they are filled afterwards).</summary>
    public System.Text.Json.JsonElement? CustomFields { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyDictionary<string, string[]>? CustomPost { get; init; }
}

/// <summary>A file as it arrives: its name as the person's computer called it, its length, its content.</summary>
public sealed record Upload(string FileName, long Length, Stream Content);

/// <summary>The payload of the document events (version 1); never the content or the place of the file.</summary>
public sealed record DocumentEventPayload(long Id, string Title, string Kind, string FileName, string ContentType, long Size, int Version);

/// <summary>The result of a change: the record, or the errors by field.</summary>
public sealed record ChangeResult<T>(T? Value, IReadOnlyDictionary<string, string> Errors) where T : class
{
    public bool Succeeded => Value is not null && Errors.Count == 0;

    public static ChangeResult<T> Ok(T value) => new(value, new Dictionary<string, string>());

    public static ChangeResult<T> Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ChangeResult<T> Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>A file to download: its content, its name, its type.</summary>
public sealed record Download(Stream Content, string FileName, string ContentType, string Sha256);

/// <summary>
/// The business rules of documents, for the pages and the REST API alike: the kinds of file that are allowed, the size limit, versions, the events.
/// Everything happens in the active tenant; the files of other tenants are out of reach because a file is found only through its row.
/// </summary>
public sealed class DocumentService(DocumentsDbContext db, DocumentStore store, ISettings settings, ICustomFields customFields)
{
    public const string DefaultExtensions = "pdf, docx, xlsx, pptx, odt, ods, odp, txt, csv, rtf, png, jpg, jpeg, gif, webp, tif, tiff, zip, xml, eml, msg";

    /// <summary>Kinds of file a browser could run or that carry code: never allowed, whatever the settings say.</summary>
    public static readonly string[] Forbidden =
        ["html", "htm", "xhtml", "svg", "svgz", "js", "mjs", "exe", "dll", "bat", "cmd", "com", "ps1", "sh", "msi", "jar", "vbs", "scr", "php", "aspx", "hta"];

    private static readonly FileExtensionContentTypeProvider Types = new();

    public long MaxBytes => Math.Clamp(settings.GetInt(DocumentsModule.ModuleId, DocumentsModule.Settings.MaxSizeMb, 20), 1, 95) * 1024L * 1024L;

    public IReadOnlyList<string> Extensions
        => [.. (settings.Get(DocumentsModule.ModuleId, DocumentsModule.Settings.Extensions) ?? DefaultExtensions)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant())
            .Where(e => e.Length > 0 && !Forbidden.Contains(e))
            .Distinct()];

    /// <summary>The value of the <c>accept</c> attribute of a file field: ".pdf,.docx,…".</summary>
    public string Accept => string.Join(',', Extensions.Select(e => "." + e));

    public IQueryable<Document> Query() => db.Document.AsNoTracking();

    public Task<Document?> FindAsync(long id, CancellationToken ct = default)
        => db.Document.Include(d => d.Versions.OrderByDescending(v => v.Number)).FirstOrDefaultAsync(d => d.Id == id, ct);

    /// <summary>A new document with its first version. Without a title the file name (without its ending) is the title.</summary>
    public async Task<ChangeResult<Document>> CreateAsync(DocumentInput input, Upload? upload, string? comment, CancellationToken ct = default)
    {
        var errors = Validate(input, upload, titleRequired: false);
        if (errors.Count > 0)
        {
            return ChangeResult<Document>.Fail(errors);
        }

        var stored = await StoreAsync(upload!, ct);
        if (stored is null)
        {
            return TooLarge();
        }

        var document = new Document();
        Apply(document, input with { Title = string.IsNullOrWhiteSpace(input.Title) ? Path.GetFileNameWithoutExtension(CleanName(upload!.FileName)) : input.Title });
        var version = NewVersion(1, upload!, stored, comment);
        document.Versions.Add(version);
        Current(document, version);
        try
        {
            // The ids are known only after the insert: the document and its event are one transaction.
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.Document.Add(document);
            await db.SaveChangesAsync(ct);
            db.Publish(DocumentsModule.Events.DocumentCreated, 1, Payload(document));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            store.Delete(stored.Key);
            throw;
        }

        return ChangeResult<Document>.Ok(document);
    }

    /// <summary>A new file for a document: it becomes the current version, the old ones stay. The same content as the current version is refused.</summary>
    public async Task<ChangeResult<DocumentVersion>> AddVersionAsync(long documentId, Upload? upload, string? comment, CancellationToken ct = default)
    {
        var document = await db.Document.Include(d => d.Versions).FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return ChangeResult<DocumentVersion>.Fail(string.Empty, "Das Dokument gibt es nicht (mehr).");
        }

        var errors = FileErrors(upload);
        if (errors.Count > 0)
        {
            return ChangeResult<DocumentVersion>.Fail(errors);
        }

        var stored = await StoreAsync(upload!, ct);
        if (stored is null)
        {
            return ChangeResult<DocumentVersion>.Fail(TooLarge().Errors);
        }

        if (document.Versions.FirstOrDefault(v => v.Number == document.CurrentVersion) is { } current && current.Sha256 == stored.Sha256)
        {
            store.Delete(stored.Key);
            return ChangeResult<DocumentVersion>.Fail("File", "Diese Datei ist schon die aktuelle Version.");
        }

        var version = NewVersion(document.Versions.Count == 0 ? 1 : document.Versions.Max(v => v.Number) + 1, upload!, stored, comment);
        document.Versions.Add(version);
        Current(document, version);
        db.Publish(DocumentsModule.Events.VersionAdded, 1, Payload(document));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            store.Delete(stored.Key);
            throw;
        }

        return ChangeResult<DocumentVersion>.Ok(version);
    }

    public async Task<ChangeResult<Document>> UpdateAsync(long id, DocumentInput input, CancellationToken ct = default)
    {
        var document = await db.Document.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return ChangeResult<Document>.Fail(string.Empty, "Das Dokument gibt es nicht (mehr).");
        }

        var errors = Validate(input, null, titleRequired: true);
        if (errors.Count > 0)
        {
            return ChangeResult<Document>.Fail(errors);
        }

        var custom = await customFields.ValidateAsync(DocumentsModule.Records.Document, input.CustomPost ?? CustomFieldPost.Read(input.CustomFields), document.CustomValues, ct);
        if (!custom.Succeeded)
        {
            return ChangeResult<Document>.Fail(custom.Errors.ToDictionary(e => CustomFieldPost.Prefix + e.Key, e => e.Value));
        }

        document.CustomValues = custom.Json;
        Apply(document, input);
        db.Publish(DocumentsModule.Events.DocumentUpdated, 1, Payload(document));
        await db.SaveChangesAsync(ct);
        return ChangeResult<Document>.Ok(document);
    }

    /// <summary>Deletes softly, with all versions; the files stay in the store (a restore of the rows finds them again).</summary>
    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var document = await db.Document.Include(d => d.Versions).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return false;
        }

        db.DocumentVersion.RemoveRange(document.Versions);
        db.Document.Remove(document);
        db.Publish(DocumentsModule.Events.DocumentDeleted, 1, Payload(document));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The file of a version (the current one without <paramref name="version"/>), or null.</summary>
    public async Task<Download?> OpenAsync(long documentId, int? version, CancellationToken ct = default)
    {
        var document = await db.Document.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return null;
        }

        var number = version ?? document.CurrentVersion;
        var row = await db.DocumentVersion.AsNoTracking().FirstOrDefaultAsync(v => v.DocumentId == documentId && v.Number == number, ct);
        return row is not null && store.Open(row.StorageKey) is { } stream ? new Download(stream, row.FileName, row.ContentType, row.Sha256) : null;
    }

    public static DocumentEventPayload Payload(Document d) => new(d.Id, d.Title, d.Kind.ToString(), d.FileName, d.ContentType, d.Size, d.CurrentVersion);

    /// <summary>The name without folders and characters that do not belong into a file name.</summary>
    public static string CleanName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        var clean = new string([.. name.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c) && c is not ('"' or '<' or '>'))]).Trim();
        return clean.Length == 0 ? "datei" : clean.Length > 200 ? clean[^200..] : clean;
    }

    public static string ContentTypeOf(string fileName) => Types.TryGetContentType(fileName, out var type) ? type : "application/octet-stream";

    private Dictionary<string, string> Validate(DocumentInput input, Upload? upload, bool titleRequired)
    {
        var errors = upload is null && titleRequired ? new Dictionary<string, string>(StringComparer.Ordinal) : FileErrors(upload);
        if (titleRequired && string.IsNullOrWhiteSpace(input.Title))
        {
            errors[nameof(DocumentInput.Title)] = "Bitte gib einen Titel ein.";
        }
        else if (input.Title?.Trim().Length > 200)
        {
            errors[nameof(DocumentInput.Title)] = "Der Titel ist zu lang (höchstens 200 Zeichen).";
        }

        return errors;
    }

    private Dictionary<string, string> FileErrors(Upload? upload)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (upload is null || upload.Length == 0)
        {
            errors["File"] = "Bitte wähle eine Datei.";
            return errors;
        }

        var extension = Path.GetExtension(CleanName(upload.FileName)).TrimStart('.').ToLowerInvariant();
        if (!Extensions.Contains(extension))
        {
            errors["File"] = $"Diese Art von Datei ist nicht erlaubt. Erlaubt: {string.Join(", ", Extensions)}.";
        }
        else if (upload.Length > MaxBytes)
        {
            errors["File"] = TooLargeText;
        }

        return errors;
    }

    private string TooLargeText => $"Die Datei ist zu groß (höchstens {(MaxBytes / 1024 / 1024).ToString(CultureInfo.InvariantCulture)} MB).";

    private ChangeResult<Document> TooLarge() => ChangeResult<Document>.Fail("File", TooLargeText);

    private Task<StoredFile?> StoreAsync(Upload upload, CancellationToken ct) => store.SaveAsync(db.CurrentTenantId, upload.Content, MaxBytes, ct);

    private static DocumentVersion NewVersion(int number, Upload upload, StoredFile stored, string? comment)
    {
        var name = CleanName(upload.FileName);
        return new DocumentVersion
        {
            Number = number,
            FileName = name,
            ContentType = ContentTypeOf(name),
            Size = stored.Size,
            Sha256 = stored.Sha256,
            StorageKey = stored.Key,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(),
        };
    }

    private static void Current(Document document, DocumentVersion version)
    {
        document.CurrentVersion = version.Number;
        document.FileName = version.FileName;
        document.ContentType = version.ContentType;
        document.Size = version.Size;
    }

    private static void Apply(Document document, DocumentInput input)
    {
        document.Title = input.Title!.Trim();
        document.Kind = input.Kind;
        document.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        document.Tags = [.. (input.Tags ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(20)];
    }
}

/// <summary>The German words for the enums of the module.</summary>
public static class Labels
{
    public static string Of(DocumentKind kind) => kind switch
    {
        DocumentKind.Contract => "Vertrag",
        DocumentKind.Offer => "Angebot",
        DocumentKind.Invoice => "Rechnung",
        DocumentKind.Certificate => "Zertifikat",
        DocumentKind.Correspondence => "Schriftverkehr",
        DocumentKind.Image => "Bild",
        _ => "Sonstiges",
    };

    public static string Icon(string contentType) => contentType switch
    {
        _ when contentType.StartsWith("image/", StringComparison.Ordinal) => "image",
        _ => "file-text",
    };
}
