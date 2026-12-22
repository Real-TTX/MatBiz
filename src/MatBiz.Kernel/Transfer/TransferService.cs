using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Transfer;
using MatBiz.Domain.Files;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// <see cref="ITransfers"/> (port of generation 2's <c>TransferService</c>): the targets and sources of the modules that are on, the files below
/// <c>{data}/tmp/import</c> (<see cref="TransferStore"/>), the imports in <c>kernel.ImportJob</c>. Every row of a test or an import goes to the target
/// in a scope of its own as the same person; a row whose module throws something unexpected is listed and the scope made anew, so one bad row
/// neither stops nor spoils the others.
/// </summary>
internal sealed class TransferService : ITransfers
{
    /// <summary>The errors kept per run (test or import); the counts go on.</summary>
    public const int MaxErrors = 1000;

    /// <summary>The errors an import shows on its page.</summary>
    public const int ShownErrors = 100;

    /// <summary>The endings of a file an import takes.</summary>
    private static readonly string[] Endings = ["csv", "txt", "tsv"];

    /// <summary>The list of imports (<see cref="JobsAsync"/>).</summary>
    private static readonly ListSpec<ImportJob> JobList = new()
    {
        Id = "kernel.imports",
        Title = "transfer.Jobs.Title",
        Search = (jobs, text) => jobs.Where(j => EF.Functions.ILike(j.FileName, SqlLike.Contains(text), SqlLike.Escape)
                                                 || EF.Functions.ILike(j.Target, SqlLike.Contains(text), SqlLike.Escape)),
        Filters =
        [
            new FilterSpec<ImportJob>(
                "status",
                "transfer.Jobs.Status",
                [.. Enum.GetValues<ImportJobStatus>().Select(s => new FilterOptionDto(s.ToString().ToLowerInvariant(), TransferLabels.Status(s)))],
                (jobs, value) => Enum.TryParse<ImportJobStatus>(value, ignoreCase: true, out var status) ? jobs.Where(j => j.Status == status) : jobs),
        ],
        Sorts =
        [
            SortSpec<ImportJob>.By("created", "transfer.Jobs.Created", j => j.CreateDate),
            SortSpec<ImportJob>.By("file", "transfer.Jobs.File", j => j.FileName),
        ],
        DefaultSort = "created",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("file", "transfer.Jobs.File", Fixed: true),
            new ColumnSpec("rows", "transfer.Jobs.Rows", Numeric: true),
            new ColumnSpec("imported", "transfer.Jobs.Imported", Numeric: true),
            new ColumnSpec("errors", "transfer.Jobs.Errors", Numeric: true),
            new ColumnSpec("status", "transfer.Jobs.Status"),
            new ColumnSpec("created", "transfer.Jobs.Created"),
        ],
    };

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IModules _modules;
    private readonly IServiceProvider _services;
    private readonly IServiceScopeFactory _scopes;
    private readonly ListCatalog _lists;
    private readonly ILogger<TransferService> _logger;
    private Dictionary<string, string>? _targetLabels;

    public TransferService(
        IBizHost host,
        KernelDbContext db,
        IModules modules,
        IServiceProvider services,
        IServiceScopeFactory scopes,
        ListCatalog lists,
        TransferOptions options,
        ILogger<TransferService> logger)
    {
        _host = host;
        _db = db;
        _modules = modules;
        _services = services;
        _scopes = scopes;
        _lists = lists;
        Limits = options;
        _logger = logger;
    }

    public TransferOptions Limits { get; }

    private BizActor Actor => _host.Actor;

    private DateTime Now => _host.Clock.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------------------------------------------------- targets and sources

    public async Task<IReadOnlyList<ImportTargetDto>> TargetsAsync(CancellationToken ct = default)
    {
        var targets = new List<ImportTargetDto>();
        foreach (var target in Targets())
        {
            targets.Add(await DescribeAsync(target, ct));
        }

        return [.. targets.OrderBy(t => t.Label, StringComparer.CurrentCulture)];
    }

    public async Task<IReadOnlyList<ExportSourceDto>> SourcesAsync(CancellationToken ct = default)
    {
        var sources = new List<ExportSourceDto>();
        foreach (var source in Sources())
        {
            sources.Add(await DescribeAsync(source, ct));
        }

        return [.. sources.OrderBy(s => s.Label, StringComparer.CurrentCulture)];
    }

    public async Task<ImportTargetDto?> TargetAsync(string? type, CancellationToken ct = default) =>
        Targets().FirstOrDefault(t => t.Part.Type == type) is { } target ? await DescribeAsync(target, ct) : null;

    public async Task<ExportSourceDto?> SourceAsync(string? type, CancellationToken ct = default) =>
        Sources().FirstOrDefault(s => s.Part.Type == type) is { } source ? await DescribeAsync(source, ct) : null;

    public async Task<ListDefinitionDto?> ExportListAsync(string? type, CancellationToken ct = default) =>
        Sources().FirstOrDefault(s => s.Part.Type == type) is { Part.ListId: { } listId } ? (await _lists.FindAsync(listId, ct))?.Definition : null;

    // ------------------------------------------------------------------------------------------------------------- import

    public async Task<ImportJobDto> UploadAsync(string type, FileUpload file, CancellationToken ct = default)
    {
        var target = RequireTarget(type);
        var company = Actor.CompanyId!.Value;
        var (bytes, table, name) = await ReadAsync(file, ct);
        var fields = await target.Part.FieldsAsync(ct);
        var store = Store();
        var key = await store.SaveAsync(company, bytes, ct);
        var job = new ImportJob
        {
            Target = target.Part.Type,
            FileName = name,
            StorageKey = key,
            Headers = JsonSerializer.Serialize(table.Headers),
            Mapping = JsonSerializer.Serialize(AutoMap(fields, table.Headers)),
            Rows = table.Rows.Count,
        };
        _db.Add(job);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            store.Delete(company, key);
            throw;
        }

        return Dto(job, [], 0);
    }

    public async Task<ImportJobDto> CheckAsync(Guid jobId, IReadOnlyDictionary<string, int> mapping, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        var job = await OpenAsync(jobId, ct);
        if (job.Status is not (ImportJobStatus.Uploaded or ImportJobStatus.Checked))
        {
            throw new BizException("job_closed", "transfer.Error.Closed");
        }

        var target = Targets().FirstOrDefault(t => t.Part.Type == job.Target) ?? throw TargetGone();
        var table = await TableAsync(job, ct);
        var fields = await target.Part.FieldsAsync(ct);
        var clean = Clean(mapping, fields, table.Headers.Count);
        RequireMapped(fields, clean);

        job.Mapping = JsonSerializer.Serialize(clean);
        await _db.Set<ImportJobError>().Where(e => e.ImportJobId == job.Id).ExecuteDeleteAsync(ct);
        var outcome = new Outcome();
        await ProcessAsync(target, fields, table, clean, import: false, outcome, ct);
        job.Valid = outcome.Valid;
        job.Invalid = outcome.Invalid;
        job.Status = ImportJobStatus.Checked;
        AddErrors(job, outcome);
        await _db.SaveChangesAsync(ct);
        return await FindAsync(jobId, ct) ?? throw NotFound();
    }

    public async Task<ImportJobDto> RunAsync(Guid jobId, CancellationToken ct = default)
    {
        var job = await OpenAsync(jobId, ct);
        if (job.Status != ImportJobStatus.Checked)
        {
            throw new BizException("not_checked", "transfer.Error.NotChecked");
        }

        var target = Targets().FirstOrDefault(t => t.Part.Type == job.Target) ?? throw TargetGone();
        var table = await TableAsync(job, ct);
        var fields = await target.Part.FieldsAsync(ct);

        // only one run per import: whoever moves it from "checked" to "running" runs it, else records would be made twice
        var claimed = await _db.Set<ImportJob>()
            .Where(j => j.Id == job.Id && j.Status == ImportJobStatus.Checked)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.Status, ImportJobStatus.Running).SetProperty(j => j.Revision, j => j.Revision + 1), ct);
        if (claimed == 0)
        {
            throw new BizException("not_checked", "transfer.Error.NotChecked");
        }

        _db.Entry(job).State = EntityState.Detached;
        job = await _db.Set<ImportJob>().FirstAsync(j => j.Id == job.Id, ct);
        await _db.Set<ImportJobError>().Where(e => e.ImportJobId == job.Id).ExecuteDeleteAsync(ct);

        var mapping = MappingOf(job);
        var outcome = new Outcome();
        try
        {
            await ProcessAsync(target, fields, table, mapping, import: true, outcome, ct);
        }
        catch
        {
            await EndAsync(job, outcome, ImportJobStatus.Failed);
            throw;
        }

        await EndAsync(job, outcome, ImportJobStatus.Completed);
        return await FindAsync(jobId, CancellationToken.None) ?? throw NotFound();
    }

    public async Task<ImportSummaryDto> ImportFileAsync(string type, FileUpload file, bool dryRun, CancellationToken ct = default)
    {
        var target = RequireTarget(type);
        var (_, table, name) = await ReadAsync(file, ct);
        var fields = await target.Part.FieldsAsync(ct);
        var mapping = AutoMap(fields, table.Headers);
        RequireMapped(fields, mapping);

        var outcome = new Outcome();
        if (dryRun)
        {
            await ProcessAsync(target, fields, table, mapping, import: false, outcome, ct);
            return Summary(table, outcome);
        }

        var job = new ImportJob
        {
            Target = target.Part.Type,
            FileName = name,
            Headers = JsonSerializer.Serialize(table.Headers),
            Mapping = JsonSerializer.Serialize(mapping),
            Rows = table.Rows.Count,
            Status = ImportJobStatus.Running,
        };
        _db.Add(job);
        await _db.SaveChangesAsync(ct);
        try
        {
            await ProcessAsync(target, fields, table, mapping, import: true, outcome, ct);
        }
        catch
        {
            await EndAsync(job, outcome, ImportJobStatus.Failed);
            throw;
        }

        job.Valid = outcome.Valid;
        job.Invalid = outcome.Invalid;
        await EndAsync(job, outcome, ImportJobStatus.Completed);
        return Summary(table, outcome);
    }

    public async Task<FileContent?> ErrorReportAsync(Guid jobId, CancellationToken ct = default)
    {
        if (await JobAsync(jobId, ct) is not { } job)
        {
            return null;
        }

        var errors = await _db.Set<ImportJobError>().AsNoTracking()
            .Where(e => e.ImportJobId == job.Id)
            .OrderBy(e => e.Line).ThenBy(e => e.Id)
            .ToListAsync(ct);
        var headers = HeadersOf(job);
        var mapping = MappingOf(job);
        var labels = await FieldLabelsAsync(job.Target, ct);
        string Column(string? field) =>
            field is null ? string.Empty
            : mapping.TryGetValue(field, out var index) && index < headers.Count && headers[index].Length > 0 ? headers[index]
            : labels.GetValueOrDefault(field, field);

        var bytes = Csv.Write(
            [T("transfer.Report.Line"), T("transfer.Report.Column"), T("transfer.Report.Message")],
            errors.Select(e => (IReadOnlyList<string?>)[e.Line.ToString(CultureInfo.InvariantCulture), Column(e.Field), e.Message]));
        var stem = Path.GetFileNameWithoutExtension(job.FileName);
        return CsvFile(bytes, $"{(stem.Length == 0 ? "import" : stem)}-{T("transfer.Report.Suffix")}.csv");
    }

    public async Task<PageResult<ImportJobDto>> JobsAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Actor.CompanyId is null || !Actor.Has(KernelRights.TransferImport))
        {
            return new PageResult<ImportJobDto>([], 0, 0, 1, JobList.PageSize);
        }

        var page = await ListRunner.RunAsync(_db.Set<ImportJob>().AsNoTracking(), request, JobList, j => j, ct);
        return new PageResult<ImportJobDto>([.. page.Items.Select(j => Dto(j, [], 0))], page.Total, page.Matching, page.Page, page.PageSize);
    }

    public async Task<ImportJobDto?> FindAsync(Guid jobId, CancellationToken ct = default)
    {
        if (await JobAsync(jobId, ct) is not { } job)
        {
            return null;
        }

        var errors = _db.Set<ImportJobError>().AsNoTracking().Where(e => e.ImportJobId == job.Id);
        var count = await errors.CountAsync(ct);
        var first = await errors.OrderBy(e => e.Line).ThenBy(e => e.Id).Take(ShownErrors)
            .Select(e => new ImportLineErrorDto(e.Line, e.Field, e.Message))
            .ToListAsync(ct);
        return Dto(job, first, count);
    }

    // ------------------------------------------------------------------------------------------------------------- export

    public async Task<FileContent> ExportAsync(string type, ListRequest? query, CancellationToken ct = default)
    {
        var source = RequireSource(type);
        UseLanguage();
        var columns = await source.Part.ColumnsAsync(ct);
        var rows = new List<IReadOnlyList<string?>>();
        await foreach (var row in source.Part.RowsAsync(query, ct))
        {
            rows.Add(row);
        }

        var bytes = Csv.Write([.. columns.Select(c => T(c))], rows);
        return CsvFile(bytes, $"{source.Part.Type.Replace('.', '-')}-{Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.csv");
    }

    public async Task<FileContent> TemplateAsync(string type, CancellationToken ct = default)
    {
        var target = RequireTarget(type);
        var fields = await target.Part.FieldsAsync(ct);
        var bytes = Csv.Write([.. fields.Select(f => T(f.LabelKey))], []);
        return CsvFile(bytes, $"{target.Part.Type.Replace('.', '-')}-{T("transfer.Template.Suffix")}.csv");
    }

    // ------------------------------------------------------------------------------------------------------------- the rows

    /// <summary>
    /// Every row of <paramref name="table"/> through the target (<c>ValidateAsync</c> or <c>ImportAsync</c>) in a scope of its own as the one who
    /// acts, in the person's language; counts and errors go into <paramref name="outcome"/> as they come (so a run that breaks off keeps them).
    /// </summary>
    private async Task ProcessAsync(
        Found target,
        IReadOnlyList<ImportField> fields,
        CsvTable table,
        IReadOnlyDictionary<string, int> mapping,
        bool import,
        Outcome outcome,
        CancellationToken ct)
    {
        var actor = Actor;
        UseLanguage();
        AsyncServiceScope? scope = null;
        IDisposable? acting = null;
        IImportTarget? part = null;
        try
        {
            foreach (var row in table.Rows)
            {
                ct.ThrowIfCancellationRequested();
                if (part is null)
                {
                    scope = _scopes.CreateAsyncScope();
                    acting = scope.Value.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor);
                    part = RecordParts.Make<IImportTarget>(scope.Value.ServiceProvider, target.Implementation);
                }

                var values = fields.ToDictionary(
                    f => f.Name,
                    f => mapping.TryGetValue(f.Name, out var i) && i < row.Cells.Count ? row.Cells[i] : null,
                    StringComparer.Ordinal);
                ImportRowResult result;
                try
                {
                    result = import ? await part.ImportAsync(values, ct) : await part.ValidateAsync(values, ct);
                }
                catch (BizException ex)
                {
                    result = ImportRows.Failed(ex);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Import into {Target}: line {Line} failed", target.Part.Type, row.Line);
                    result = ImportRowResult.Fail(null, T("transfer.Error.RowFailed"));

                    // the scope of the module may hold the half of a failed save: the next row gets a new one
                    acting?.Dispose();
                    await scope!.Value.DisposeAsync();
                    (part, scope, acting) = (null, null, null);
                }

                outcome.Count(row.Line, result, import);
            }
        }
        finally
        {
            acting?.Dispose();
            if (scope is { } open)
            {
                await open.DisposeAsync();
            }
        }
    }

    /// <summary>Ends a run: counts, errors, state, the file removed, the event published, saved (also when the request was cancelled).</summary>
    private async Task EndAsync(ImportJob job, Outcome outcome, ImportJobStatus status)
    {
        job.Imported = outcome.Imported;
        job.Failed = outcome.Failed;
        AddErrors(job, outcome);
        if (Actor.CompanyId is { } company)
        {
            Store().Delete(company, job.StorageKey);
        }

        job.StorageKey = null;
        job.Status = status;
        job.CompletedAt = Now;
        _db.Publish(TransferEvents.ImportCompleted, TransferEvents.Version, new ImportCompletedEvent(job.AppId, job.Target, job.FileName, job.Rows, job.Imported, job.Failed));
        await _db.SaveChangesAsync(CancellationToken.None);
    }

    private void AddErrors(ImportJob job, Outcome outcome)
    {
        foreach (var (line, error) in outcome.Errors)
        {
            _db.Add(new ImportJobError
            {
                ImportJobId = job.Id,
                Line = line,
                Field = error.Field is { Length: > 0 } field ? Cut(field, ImportJobError.FieldLength) : null,
                Message = Cut(error.Message, ImportJobError.MessageLength),
            });
        }
    }

    private static ImportSummaryDto Summary(CsvTable table, Outcome outcome) => new(
        table.Rows.Count,
        outcome.Valid,
        outcome.Invalid,
        outcome.Imported,
        outcome.Failed,
        [.. outcome.Errors.Select(e => new ImportLineErrorDto(e.Line, e.Error.Field is { Length: > 0 } f ? f : null, e.Error.Message))]);

    // ------------------------------------------------------------------------------------------------------------- reading a file

    private async Task<(byte[] Bytes, CsvTable Table, string Name)> ReadAsync(FileUpload file, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Content is null)
        {
            throw FileError("empty", "transfer.Error.Empty");
        }

        var name = FileNames.Clean(file.FileName);
        if (!Endings.Contains(FileTypes.ExtensionOf(name)))
        {
            throw FileError("not_csv", "transfer.Error.NotCsv");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await file.Content.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > Limits.MaxBytes)
            {
                throw FileError("too_large", "transfer.Error.TooLarge", Limits.MaxSizeMb);
            }
        }

        if (buffer.Length == 0)
        {
            throw FileError("empty", "transfer.Error.Empty");
        }

        var bytes = buffer.ToArray();
        if (!LooksLikeText(bytes))
        {
            throw FileError("not_csv", "transfer.Error.NotCsv");
        }

        var table = Csv.Read(bytes);
        if (table.Headers.All(string.IsNullOrWhiteSpace) || table.Rows.Count == 0)
        {
            throw FileError("empty", "transfer.Error.NoRows");
        }

        if (table.Rows.Count > Limits.MaxRows)
        {
            throw FileError("too_many_rows", "transfer.Error.TooManyRows", table.Rows.Count, Limits.MaxRows);
        }

        return (bytes, table, name);
    }

    /// <summary>Text, not a program, a PDF or a workbook (<c>.xlsx</c> is a ZIP, <c>.xls</c> an OLE container): no NUL byte unless it is UTF-16.</summary>
    private static bool LooksLikeText(byte[] bytes)
    {
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            return true;
        }

        if (bytes is [0x50, 0x4B, 0x03, 0x04, ..] or [0xD0, 0xCF, 0x11, 0xE0, ..] or [0x25, 0x50, 0x44, 0x46, ..])
        {
            return false;
        }

        return Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 8192)) < 0;
    }

    private async Task<CsvTable> TableAsync(ImportJob job, CancellationToken ct)
    {
        var bytes = Actor.CompanyId is { } company ? await Store().ReadAsync(company, job.StorageKey, ct) : null;
        return bytes is null ? throw new BizException("file_gone", "transfer.Error.FileGone") : Csv.Read(bytes);
    }

    // ------------------------------------------------------------------------------------------------------------- mapping

    private static Dictionary<string, int> AutoMap(IReadOnlyList<ImportField> fields, IReadOnlyList<string> headers) =>
        ColumnMatch.AutoMap(
            [.. fields.Select(f => new ColumnField(f.Name, [.. BizLanguages.Codes.Select(l => Text.In(l, f.LabelKey)), .. f.Aliases ?? []]))],
            headers);

    private static Dictionary<string, int> Clean(IReadOnlyDictionary<string, int> mapping, IReadOnlyList<ImportField> fields, int columns) =>
        mapping.Where(m => m.Value >= 0 && m.Value < columns && fields.Any(f => f.Name == m.Key))
            .ToDictionary(m => m.Key, m => m.Value, StringComparer.Ordinal);

    private void RequireMapped(IReadOnlyList<ImportField> fields, IReadOnlyDictionary<string, int> mapping)
    {
        var missing = fields.Where(f => f.Required && !mapping.ContainsKey(f.Name)).Select(f => T(f.LabelKey)).ToList();
        if (missing.Count > 0)
        {
            throw new BizException("required", "transfer.Error.Missing", string.Join(", ", missing)) { Field = "mapping" };
        }
    }

    private static Dictionary<string, int> MappingOf(ImportJob job) =>
        JsonSerializer.Deserialize<Dictionary<string, int>>(job.Mapping) ?? [];

    private static List<string> HeadersOf(ImportJob job) =>
        JsonSerializer.Deserialize<List<string>>(job.Headers) ?? [];

    // ------------------------------------------------------------------------------------------------------------- the parts of the modules

    /// <summary>A target or a source of a module: the instance in the scope of the call, its module and its class.</summary>
    private sealed record Found(IImportTarget Part, string Module, Type Implementation);

    private sealed record FoundSource(IExportSource Part, string Module);

    /// <summary>The targets the person may import into: modules that are on, the right of the kernel and the right of the target.</summary>
    private List<Found> Targets()
    {
        if (Actor.CompanyId is not { } company || !Actor.Has(KernelRights.TransferImport))
        {
            return [];
        }

        return [.. RecordParts.Of<ImportTargetDefinition>(_modules, company, d => d.ModuleId)
            .Select(d => new Found(RecordParts.Make<IImportTarget>(_services, d.Implementation), d.ModuleId, d.Implementation))
            .Where(t => Actor.Has(t.Part.Permission))];
    }

    /// <summary>The sources the person may export: modules that are on, the right of the kernel and the right of the source.</summary>
    private List<FoundSource> Sources()
    {
        if (Actor.CompanyId is not { } company || !Actor.Has(KernelRights.TransferExport))
        {
            return [];
        }

        return [.. RecordParts.Of<ExportSourceDefinition>(_modules, company, d => d.ModuleId)
            .Select(d => new FoundSource(RecordParts.Make<IExportSource>(_services, d.Implementation), d.ModuleId))
            .Where(s => Actor.Has(s.Part.Permission))];
    }

    private Found RequireTarget(string? type)
    {
        RequireCompany();
        Actor.Demand(KernelRights.TransferImport);
        return Targets().FirstOrDefault(t => t.Part.Type == type) ?? throw new BizException("not_found", "transfer.Error.NoTarget");
    }

    private FoundSource RequireSource(string? type)
    {
        RequireCompany();
        Actor.Demand(KernelRights.TransferExport);
        return Sources().FirstOrDefault(s => s.Part.Type == type) ?? throw new BizException("not_found", "transfer.Error.NoSource");
    }

    private void RequireCompany()
    {
        if (Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }
    }

    private async Task<ImportTargetDto> DescribeAsync(Found target, CancellationToken ct)
    {
        var fields = await target.Part.FieldsAsync(ct);
        return new ImportTargetDto(
            target.Part.Type,
            T(target.Part.LabelKey),
            target.Module,
            ModuleName(target.Module),
            [.. fields.Select(f => new ImportFieldDto(f.Name, T(f.LabelKey), f.Required, f.HintKey is null ? null : T(f.HintKey), f.Aliases ?? []))]);
    }

    private async Task<ExportSourceDto> DescribeAsync(FoundSource source, CancellationToken ct)
    {
        var columns = await source.Part.ColumnsAsync(ct);
        return new ExportSourceDto(source.Part.Type, T(source.Part.LabelKey), source.Module, ModuleName(source.Module), [.. columns.Select(c => T(c))], source.Part.ListId);
    }

    private string ModuleName(string module) => _modules.Find(module) is { } manifest ? T(manifest.Module.NameKey) : module;

    /// <summary>The label of a target by its type, also when its module is off or the person lacks its right (the list of imports); else the type.</summary>
    private string TargetLabel(string type)
    {
        _targetLabels ??= _modules.AllContributions<ImportTargetDefinition>()
            .Select(d => RecordParts.Make<IImportTarget>(_services, d.Implementation))
            .GroupBy(t => t.Type, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().LabelKey, StringComparer.Ordinal);
        return _targetLabels.TryGetValue(type, out var key) ? T(key) : type;
    }

    /// <summary>The labels of the fields of a target the person may import into, by field name; empty when there is none.</summary>
    private async Task<Dictionary<string, string>> FieldLabelsAsync(string type, CancellationToken ct) =>
        Targets().FirstOrDefault(t => t.Part.Type == type) is { } target
            ? (await target.Part.FieldsAsync(ct)).ToDictionary(f => f.Name, f => T(f.LabelKey), StringComparer.Ordinal)
            : [];

    // ------------------------------------------------------------------------------------------------------------- imports

    /// <summary>An import of the company; null without the right to import or when there is none.</summary>
    private async Task<ImportJob?> JobAsync(Guid id, CancellationToken ct) =>
        Actor.CompanyId is null || !Actor.Has(KernelRights.TransferImport)
            ? null
            : await _db.Set<ImportJob>().AsNoTracking().FirstOrDefaultAsync(j => j.AppId == id, ct);

    /// <summary>An import of the company to work on (tracked).</summary>
    private async Task<ImportJob> OpenAsync(Guid id, CancellationToken ct)
    {
        RequireCompany();
        Actor.Demand(KernelRights.TransferImport);
        return await _db.Set<ImportJob>().FirstOrDefaultAsync(j => j.AppId == id, ct) ?? throw NotFound();
    }

    private ImportJobDto Dto(ImportJob job, IReadOnlyList<ImportLineErrorDto> errors, int errorCount) => new(
        job.AppId,
        job.Target,
        TargetLabel(job.Target),
        job.FileName,
        job.Status,
        HeadersOf(job),
        MappingOf(job),
        job.Rows,
        job.Valid,
        job.Invalid,
        job.Imported,
        job.Failed,
        job.StorageKey is not null,
        new DateTimeOffset(DateTime.SpecifyKind(job.CreateDate, DateTimeKind.Utc)),
        job.CompletedAt is { } done ? new DateTimeOffset(DateTime.SpecifyKind(done, DateTimeKind.Utc)) : null,
        errorCount,
        errors);

    // ------------------------------------------------------------------------------------------------------------- small things

    private TransferStore Store() => new(_host.DataDirectory);

    /// <summary>The texts of the modules (<c>Text.T</c>) in the language of the one who acts, for the rest of this flow.</summary>
    private void UseLanguage() => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(BizLanguages.Normalize(Actor.Language));

    private string T(string key, params object[] args) => Text.In(Actor.Language, key, args);

    private static FileContent CsvFile(byte[] bytes, string fileName) => new(new MemoryStream(bytes), FileNames.Clean(fileName), "text/csv; charset=utf-8");

    private static string Cut(string text, int length) => text.Length <= length ? text : text[..length];

    private static BizException FileError(string code, string textKey, params object[] args) => new(code, textKey, args) { Field = "file" };

    private static BizException NotFound() => new("not_found", "transfer.Error.NotFound");

    private static BizException TargetGone() => new("not_found", "transfer.Error.TargetGone");

    /// <summary>The counts and the errors of a run as they come.</summary>
    private sealed class Outcome
    {
        public int Valid { get; private set; }

        public int Invalid { get; private set; }

        public int Imported { get; private set; }

        public int Failed { get; private set; }

        public List<(int Line, ImportError Error)> Errors { get; } = [];

        public void Count(int line, ImportRowResult result, bool import)
        {
            if (result.Succeeded)
            {
                Valid++;
                Imported += import ? 1 : 0;
                return;
            }

            Invalid++;
            Failed += import ? 1 : 0;
            foreach (var error in result.Errors.Take(Math.Max(0, MaxErrors - Errors.Count)))
            {
                Errors.Add((line, error));
            }
        }
    }
}
