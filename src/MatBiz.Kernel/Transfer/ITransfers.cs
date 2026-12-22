using MatBiz.Contracts.Files;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Transfer;
using Microsoft.Extensions.Configuration;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// Import and export of the actor's company (K-21) over the targets and sources the modules declare. A target or source is there only while its
/// module is on and the person has its right and <c>kernel.transfer.import</c> (or <c>kernel.transfer.export</c>). An import goes file → mapping →
/// test run → import, row by row through the module's own rules (not one transaction: every row is a record of its own with its events); rows with
/// errors are left out and listed.
/// </summary>
public interface ITransfers
{
    /// <summary>The limits of a file.</summary>
    TransferOptions Limits { get; }

    /// <summary>What the person may import, by name.</summary>
    Task<IReadOnlyList<ImportTargetDto>> TargetsAsync(CancellationToken ct = default);

    /// <summary>What the person may export, by name.</summary>
    Task<IReadOnlyList<ExportSourceDto>> SourcesAsync(CancellationToken ct = default);

    /// <summary>The target <paramref name="type"/>; null when there is none the person may import into.</summary>
    Task<ImportTargetDto?> TargetAsync(string? type, CancellationToken ct = default);

    /// <summary>The source <paramref name="type"/>; null when there is none the person may export.</summary>
    Task<ExportSourceDto?> SourceAsync(string? type, CancellationToken ct = default);

    /// <summary>
    /// The list (K-12) whose search, filters and sort an export of <paramref name="type"/> takes, to read a request from an address; null when the
    /// source has none or the person may not export it.
    /// </summary>
    Task<ListDefinitionDto?> ExportListAsync(string? type, CancellationToken ct = default);

    /// <summary>
    /// Reads a file for a target: checks size, kind and rows, keeps it below <c>{data}/tmp/import</c> and matches the columns by their headers
    /// (<c>ColumnMatch.AutoMap</c>).
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c> (no such target for the person), at the field <c>file</c>:
    /// <c>empty</c>, <c>too_large</c>, <c>not_csv</c>, <c>too_many_rows</c>.</exception>
    Task<ImportJobDto> UploadAsync(string type, FileUpload file, CancellationToken ct = default);

    /// <summary>
    /// Sets the mapping (field name → column) and runs the test: every row through the target's <c>ValidateAsync</c>, nothing saved. Its errors replace
    /// those of the test before.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>, <c>job_closed</c> (imported or running), <c>file_gone</c>,
    /// <c>required</c> (a required field without a column, at <c>mapping</c>).</exception>
    Task<ImportJobDto> CheckAsync(Guid jobId, IReadOnlyDictionary<string, int> mapping, CancellationToken ct = default);

    /// <summary>
    /// Imports a tested file once: every row through the target's <c>ImportAsync</c>; a row that fails is listed and the others go on. Then the file is
    /// removed and <c>kernel.import.completed</c> published.
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>, <c>not_checked</c> (not tested yet, or running or done already),
    /// <c>file_gone</c>.</exception>
    Task<ImportJobDto> RunAsync(Guid jobId, CancellationToken ct = default);

    /// <summary>
    /// A whole file in one go (the API): the columns matched by their headers, then the test run (<paramref name="dryRun"/>, nothing saved and no
    /// import kept) or the import (kept as a completed import with its errors).
    /// </summary>
    /// <exception cref="Contracts.BizException">As <see cref="UploadAsync"/>; <c>required</c> when a required field has no column.</exception>
    Task<ImportSummaryDto> ImportFileAsync(string type, FileUpload file, bool dryRun, CancellationToken ct = default);

    /// <summary>The errors of an import as CSV (line, column, message) in the person's language; null when there is no such import.</summary>
    Task<FileContent?> ErrorReportAsync(Guid jobId, CancellationToken ct = default);

    /// <summary>The imports of the company, newest first (search in file and target, filter <c>status</c>); empty without the right to import.</summary>
    Task<PageResult<ImportJobDto>> JobsAsync(ListRequest request, CancellationToken ct = default);

    /// <summary>One import with its first 100 errors; null when the company has none with this id or the person may not import.</summary>
    Task<ImportJobDto?> FindAsync(Guid jobId, CancellationToken ct = default);

    /// <summary>
    /// The source as a CSV file (semicolon, UTF-8 with BOM, cells safe from formulas): every row, or those of <paramref name="query"/> (the search,
    /// filters and sort of its list, without pages).
    /// </summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    Task<FileContent> ExportAsync(string type, ListRequest? query, CancellationToken ct = default);

    /// <summary>An empty file with the headers of the target's fields in the person's language: the template to fill.</summary>
    /// <exception cref="Contracts.BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    Task<FileContent> TemplateAsync(string type, CancellationToken ct = default);
}

/// <summary>The limits of an import: <c>Transfer:MaxRows</c> (10 000) and <c>Transfer:MaxSizeMb</c> (10) of the configuration.</summary>
public sealed record TransferOptions
{
    /// <summary>The rows of a file when the configuration says nothing.</summary>
    public const int DefaultMaxRows = 10_000;

    /// <summary>The size of a file when the configuration says nothing, in MB.</summary>
    public const int DefaultMaxSizeMb = 10;

    /// <summary>The most rows of a file (below the header).</summary>
    public int MaxRows { get; init; } = DefaultMaxRows;

    /// <summary>The largest file in MB.</summary>
    public int MaxSizeMb { get; init; } = DefaultMaxSizeMb;

    /// <summary>The largest file in bytes.</summary>
    public long MaxBytes => Math.Max(1, MaxSizeMb) * 1024L * 1024L;

    /// <summary>The limits as the configuration says (<c>Transfer:MaxRows</c>, <c>Transfer:MaxSizeMb</c>); a value that is no positive number counts as missing.</summary>
    public static TransferOptions From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return new TransferOptions
        {
            MaxRows = Positive(configuration["Transfer:MaxRows"]) ?? DefaultMaxRows,
            MaxSizeMb = Positive(configuration["Transfer:MaxSizeMb"]) ?? DefaultMaxSizeMb,
        };
    }

    private static int? Positive(string? value) =>
        int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
}

/// <summary>The keys of the texts of import and export that pages and the kernel share.</summary>
public static class TransferLabels
{
    /// <summary>The key of the label of a state of an import.</summary>
    public static string Status(Contracts.Transfer.ImportJobStatus status) => status switch
    {
        Contracts.Transfer.ImportJobStatus.Uploaded => "transfer.Status.Uploaded",
        Contracts.Transfer.ImportJobStatus.Checked => "transfer.Status.Checked",
        Contracts.Transfer.ImportJobStatus.Running => "transfer.Status.Running",
        Contracts.Transfer.ImportJobStatus.Completed => "transfer.Status.Completed",
        _ => "transfer.Status.Failed",
    };
}
