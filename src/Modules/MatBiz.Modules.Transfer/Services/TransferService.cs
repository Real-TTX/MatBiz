using System.Globalization;
using MatBiz.Modules.Transfer.Data;
using MatBiz.Sdk.Contracts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Modules.Transfer.Services;

/// <summary>The payload of <c>transfer.import.completed</c> (version 1).</summary>
public sealed record ImportEventPayload(long JobId, string Target, string FileName, int Rows, int Imported, int Failed);

/// <summary>The outcome of a whole file in one go (the API): the counts and the errors by line.</summary>
public sealed record ImportSummary(int Rows, int Valid, int Invalid, int Imported, int Failed, IReadOnlyList<ImportLineError> Errors);

public sealed record ImportLineError(int Line, string? Field, string Message);

/// <summary>
/// Imports and exports through the targets and sources the modules offer. A target or source is there only when its module is on in the tenant and
/// the person has its right (and the right of this module). An import goes file → mapping → test run → import; rows with errors are left out and
/// listed, every other row becomes a record through the module's own rules.
/// </summary>
public sealed class TransferService(
    TransferDbContext db,
    IEnumerable<IImportTarget> targets,
    IEnumerable<IExportSource> sources,
    IModuleStatus modules,
    IPlatformContext platform,
    TransferStore store,
    TimeProvider clock)
{
    public const int MaxRows = 10_000;

    public const long MaxBytes = 10L * 1024 * 1024;

    public IReadOnlyList<IImportTarget> Targets
        => platform.Has(TransferModule.Permissions.Import)
            ? [.. targets.Where(t => modules.IsEnabled(t.ModuleId) && platform.Has(t.Permission)).OrderBy(t => t.Label, StringComparer.CurrentCulture)]
            : [];

    public IReadOnlyList<IExportSource> Sources
        => platform.Has(TransferModule.Permissions.Export)
            ? [.. sources.Where(s => modules.IsEnabled(s.ModuleId) && platform.Has(s.Permission)).OrderBy(s => s.Label, StringComparer.CurrentCulture)]
            : [];

    public string ModuleName(string moduleId) => modules.Name(moduleId);

    public IImportTarget? Target(string? type) => Targets.FirstOrDefault(t => t.Type == type);

    public IExportSource? Source(string? type) => Sources.FirstOrDefault(s => s.Type == type);

    public IQueryable<ImportJob> Jobs() => db.ImportJob.AsNoTracking();

    public Task<ImportJob?> FindAsync(long id, CancellationToken ct = default)
        => db.ImportJob.Include(j => j.Errors.OrderBy(e => e.Line).Take(200)).FirstOrDefaultAsync(j => j.Id == id, ct);

    // ------------------------------------------------------------------------------------------------ export

    /// <summary>The source as a CSV file, or null when the person may not export it.</summary>
    public async Task<(byte[] Content, string FileName)?> ExportAsync(string type, CancellationToken ct = default)
    {
        if (Source(type) is not { } source)
        {
            return null;
        }

        var rows = new List<IReadOnlyList<string?>>();
        await foreach (var row in source.RowsAsync(ct))
        {
            rows.Add(row);
        }

        var name = $"{source.Type.Replace('.', '-')}-{clock.GetUtcNow().UtcDateTime:yyyyMMdd}.csv";
        return (Csv.Write(source.Columns, rows), name);
    }

    // ------------------------------------------------------------------------------------------------ import

    /// <summary>Reads a file for a target: checks its size and rows, keeps it, matches the columns by their headers.</summary>
    public async Task<(ImportJob? Job, string? Error)> UploadAsync(string targetType, string fileName, Stream content, CancellationToken ct = default)
    {
        if (Target(targetType) is not { } target)
        {
            return (null, "Wähle, was importiert werden soll.");
        }

        var (bytes, error) = await ReadAsync(content, ct);
        if (error is not null)
        {
            return (null, error);
        }

        var table = Csv.Read(bytes!);
        if (table.Headers.Count == 0 || table.Rows.Count == 0)
        {
            return (null, "Die Datei hat keine Zeilen unter der Kopfzeile.");
        }

        if (table.Rows.Count > MaxRows)
        {
            return (null, $"Die Datei hat {table.Rows.Count} Zeilen; höchstens {MaxRows} gehen auf einmal.");
        }

        var job = new ImportJob
        {
            Target = target.Type,
            TargetLabel = target.Label,
            FileName = Path.GetFileName(fileName.Replace('\\', '/')),
            StorageKey = store.Save(db.CurrentTenantId, bytes!),
            Headers = [.. table.Headers],
            Mapping = [.. AutoMap(target, table.Headers).Select(m => $"{m.Key}={m.Value.ToString(CultureInfo.InvariantCulture)}")],
            Rows = table.Rows.Count,
        };
        db.ImportJob.Add(job);
        await db.SaveChangesAsync(ct);
        return (job, null);
    }

    /// <summary>The column of each field: its header is the field's name, its label or one of its aliases (ignoring case, spaces and dashes).</summary>
    public static Dictionary<string, int> AutoMap(IImportTarget target, IReadOnlyList<string> headers)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        var normalized = headers.Select(Normalize).ToList();
        foreach (var field in target.Fields)
        {
            var names = new[] { field.Name, field.Label }.Concat(field.Aliases ?? []).Select(Normalize).ToHashSet(StringComparer.Ordinal);
            var index = normalized.FindIndex(names.Contains);
            if (index >= 0 && !map.ContainsValue(index))
            {
                map[field.Name] = index;
            }
        }

        return map;
    }

    public static Dictionary<string, int> MappingOf(ImportJob job)
        => job.Mapping.Select(m => m.Split('=', 2)).Where(p => p.Length == 2 && int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            .ToDictionary(p => p[0], p => int.Parse(p[1], CultureInfo.InvariantCulture), StringComparer.Ordinal);

    /// <summary>Sets the mapping and runs the test: every row through the target's checks, nothing saved. Errors of the test replace those of the last test.</summary>
    public async Task<string?> CheckAsync(long jobId, IReadOnlyDictionary<string, int> mapping, CancellationToken ct = default)
    {
        var (job, target, table, error) = await OpenAsync(jobId, ct);
        if (error is not null)
        {
            return error;
        }

        var missing = target!.Fields.Where(f => f.Required && !mapping.ContainsKey(f.Name)).Select(f => f.Label).ToList();
        if (missing.Count > 0)
        {
            return $"Ordne eine Spalte zu für: {string.Join(", ", missing)}.";
        }

        job!.Mapping = [.. mapping.Where(m => m.Value >= 0 && m.Value < table!.Headers.Count).Select(m => $"{m.Key}={m.Value.ToString(CultureInfo.InvariantCulture)}")];
        await db.ImportJobError.Where(e => e.ImportJobId == job.Id).ExecuteDeleteAsync(ct);
        var valid = 0;
        var line = 1;
        foreach (var row in table!.Rows)
        {
            line++;
            var result = await target.ValidateAsync(Row(target, MappingOf(job), row), ct);
            if (result.Succeeded)
            {
                valid++;
            }
            else
            {
                AddErrors(job, line, result, target);
            }
        }

        job.Valid = valid;
        job.Invalid = table.Rows.Count - valid;
        job.Status = ImportStatus.Checked;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Imports the rows of a tested file: every row that passes becomes a record; the others are listed. The file is removed afterwards.</summary>
    public async Task<string?> RunAsync(long jobId, CancellationToken ct = default)
    {
        var (job, target, table, error) = await OpenAsync(jobId, ct);
        if (error is not null)
        {
            return error;
        }

        if (job!.Status != ImportStatus.Checked)
        {
            return "Prüfe die Datei zuerst.";
        }

        await db.ImportJobError.Where(e => e.ImportJobId == job.Id).ExecuteDeleteAsync(ct);
        var mapping = MappingOf(job);
        var line = 1;
        foreach (var row in table!.Rows)
        {
            line++;
            var result = await target!.ImportAsync(Row(target, mapping, row), ct);
            if (result.Succeeded)
            {
                job.Imported++;
            }
            else
            {
                job.Failed++;
                AddErrors(job, line, result, target);
            }
        }

        store.Delete(job.StorageKey!);
        job.StorageKey = null;
        job.Status = ImportStatus.Done;
        job.CompletedDate = clock.GetUtcNow().UtcDateTime;
        db.Publish(TransferModule.Events.ImportCompleted, 1, new ImportEventPayload(job.Id, job.Target, job.FileName, job.Rows, job.Imported, job.Failed));
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>A whole file in one go (the API): columns matched by their headers, then the test run or the import.</summary>
    public async Task<(ImportSummary? Summary, string? Error)> ImportFileAsync(string targetType, Stream content, bool dryRun, CancellationToken ct = default)
    {
        if (Target(targetType) is not { } target)
        {
            return (null, "Dieses Ziel gibt es nicht, oder es fehlt das Recht dafür.");
        }

        var (bytes, error) = await ReadAsync(content, ct);
        if (error is not null)
        {
            return (null, error);
        }

        var table = Csv.Read(bytes!);
        if (table.Rows.Count > MaxRows)
        {
            return (null, $"Höchstens {MaxRows} Zeilen auf einmal.");
        }

        var mapping = AutoMap(target, table.Headers);
        var missing = target.Fields.Where(f => f.Required && !mapping.ContainsKey(f.Name)).Select(f => f.Name).ToList();
        if (missing.Count > 0)
        {
            return (null, $"Es fehlen Spalten: {string.Join(", ", missing)}.");
        }

        var errors = new List<ImportLineError>();
        int valid = 0, imported = 0, line = 1;
        foreach (var row in table.Rows)
        {
            line++;
            var values = Row(target, mapping, row);
            var result = dryRun ? await target.ValidateAsync(values, ct) : await target.ImportAsync(values, ct);
            if (result.Succeeded)
            {
                valid++;
                imported += dryRun ? 0 : 1;
            }
            else
            {
                errors.AddRange(result.Errors.Select(e => new ImportLineError(line, e.Key.Length == 0 ? null : e.Key, e.Value)));
            }
        }

        var invalid = table.Rows.Count - valid;
        return (new ImportSummary(table.Rows.Count, valid, invalid, imported, dryRun ? 0 : invalid, errors), null);
    }

    /// <summary>The errors of an import as CSV (line, column, message), for the person to fix the file.</summary>
    public async Task<byte[]?> ErrorReportAsync(long jobId, CancellationToken ct = default)
    {
        var job = await db.ImportJob.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null)
        {
            return null;
        }

        var errors = await db.ImportJobError.AsNoTracking().Where(e => e.ImportJobId == jobId).OrderBy(e => e.Line).ToListAsync(ct);
        return Csv.Write(["Zeile", "Spalte", "Fehler"], errors.Select(e => (IReadOnlyList<string?>)[e.Line.ToString(CultureInfo.InvariantCulture), e.Field, e.Message]));
    }

    private void AddErrors(ImportJob job, int line, ImportRowResult result, IImportTarget target)
    {
        foreach (var (field, message) in result.Errors)
        {
            var label = target.Fields.FirstOrDefault(f => f.Name == field)?.Label ?? (field.Length == 0 ? null : field);
            db.ImportJobError.Add(new ImportJobError { ImportJobId = job.Id, Line = line, Field = label, Message = message.Length > 500 ? message[..500] : message });
        }
    }

    private async Task<(ImportJob? Job, IImportTarget? Target, CsvTable? Table, string? Error)> OpenAsync(long jobId, CancellationToken ct)
    {
        var job = await db.ImportJob.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null)
        {
            return (null, null, null, "Den Import gibt es nicht.");
        }

        if (job.Status == ImportStatus.Done || job.StorageKey is null || store.Read(job.StorageKey) is not { } bytes)
        {
            return (null, null, null, "Dieser Import ist abgeschlossen; lade die Datei neu hoch.");
        }

        if (Target(job.Target) is not { } target)
        {
            return (null, null, null, "Das Ziel ist nicht mehr da, oder es fehlt das Recht dafür.");
        }

        return (job, target, Csv.Read(bytes), null);
    }

    private static Dictionary<string, string?> Row(IImportTarget target, IReadOnlyDictionary<string, int> mapping, string[] cells)
        => target.Fields.ToDictionary(f => f.Name, f => mapping.TryGetValue(f.Name, out var i) && i < cells.Length ? cells[i] : null, StringComparer.Ordinal);

    private static async Task<(byte[]? Bytes, string? Error)> ReadAsync(Stream content, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > MaxBytes)
            {
                return (null, $"Die Datei ist zu groß (höchstens {MaxBytes / 1024 / 1024} MB).");
            }
        }

        return buffer.Length == 0 ? (null, "Bitte wähle eine CSV-Datei.") : (buffer.ToArray(), null);
    }

    private static string Normalize(string text)
        => new([.. text.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
}

/// <summary>The uploaded files until they are imported, below the data folder of the module: keys the store makes up, never a name from outside.</summary>
public sealed class TransferStore(string root)
{
    private readonly string _root = Path.GetFullPath(root);

    public string Save(long tenantId, byte[] bytes)
    {
        var key = $"{tenantId}/{Guid.NewGuid():N}.csv";
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return key;
    }

    public byte[]? Read(string key) => File.Exists(PathOf(key)) ? File.ReadAllBytes(PathOf(key)) : null;

    public void Delete(string key)
    {
        if (File.Exists(PathOf(key)))
        {
            File.Delete(PathOf(key));
        }
    }

    private string PathOf(string key)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(key, "^[0-9]+/[0-9a-f]{32}\\.csv$"))
        {
            throw new ArgumentException("Ungültiger Schlüssel.", nameof(key));
        }

        return Path.Combine(_root, key);
    }
}
