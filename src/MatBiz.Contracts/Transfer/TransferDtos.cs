namespace MatBiz.Contracts.Transfer;

/// <summary>
/// A column an import target takes (K-21): its name (also a header that is recognised), the key of its label (shown in the person's language and
/// recognised in every language), whether a row needs it, the key of a hint, and other headers that mean the same. A custom field (K-10) gives its
/// label as text; a text that is no key of the catalogue is shown as it is.
/// </summary>
/// <param name="Name">The name of the field in a row (<c>title</c>).</param>
/// <param name="LabelKey">The key of its label in the catalogue, or the label itself.</param>
/// <param name="Required">A row needs a column for it.</param>
/// <param name="HintKey">The key of a hint (what the cell may hold); null for none.</param>
/// <param name="Aliases">Other headers that mean this field (<c>Titel</c>, <c>Subject</c>).</param>
public sealed record ImportField(string Name, string LabelKey, bool Required = false, string? HintKey = null, IReadOnlyList<string>? Aliases = null);

/// <summary>What is wrong with a row of an import.</summary>
/// <param name="Field">The name of the <see cref="ImportField"/> it belongs to; null for the whole row.</param>
/// <param name="Message">The text, in the language of the person who imports.</param>
public sealed record ImportError(string? Field, string Message);

/// <summary>
/// The result of one row of an import: the id of the new record, or what is wrong with the row. Room for P-03 (update by a key): a later
/// result may say which record it changed.
/// </summary>
/// <param name="Id">The id of the new record; null in a test run or when the row failed.</param>
/// <param name="Errors">What is wrong; empty when the row is fine.</param>
public sealed record ImportRowResult(Guid? Id, IReadOnlyList<ImportError> Errors)
{
    /// <summary>The row is fine (and, in an import, its record was made).</summary>
    public bool Succeeded => Errors.Count == 0;

    /// <summary>A row that is fine; <paramref name="id"/> is the new record.</summary>
    public static ImportRowResult Ok(Guid? id = null) => new(id, []);

    /// <summary>A row with one error at <paramref name="field"/>.</summary>
    public static ImportRowResult Fail(string? field, string message) => new(null, [new ImportError(field, message)]);

    /// <summary>A row with <paramref name="errors"/>.</summary>
    public static ImportRowResult Fail(IReadOnlyList<ImportError> errors) => new(null, errors);
}

/// <summary>The state of an import.</summary>
public enum ImportJobStatus
{
    /// <summary>The file is read and kept; the columns are being matched.</summary>
    Uploaded = 0,

    /// <summary>The test run is done: how many rows are fine, which are not.</summary>
    Checked = 1,

    /// <summary>The rows are being imported.</summary>
    Running = 2,

    /// <summary>Imported; the file is gone. Rows with errors are listed.</summary>
    Completed = 3,

    /// <summary>Not imported: the run broke off, or the file was gone before it ran (after seven days).</summary>
    Failed = 4,
}

/// <summary>A field of an import target as the person sees it.</summary>
/// <param name="Name">The name of the field.</param>
/// <param name="Label">Its label in the person's language.</param>
/// <param name="Required">A row needs a column for it.</param>
/// <param name="Hint">What the cell may hold; null for nothing to say.</param>
/// <param name="Aliases">Other headers that mean it.</param>
public sealed record ImportFieldDto(string Name, string Label, bool Required, string? Hint, IReadOnlyList<string> Aliases);

/// <summary>A kind of record the person may import (<c>GET transfer/targets</c>).</summary>
/// <param name="Type">The target, <c>&lt;module&gt;.&lt;plural&gt;</c> (<c>sample.notes</c>).</param>
/// <param name="Label">Its name in the person's language.</param>
/// <param name="Module">The module.</param>
/// <param name="ModuleName">The name of the module in the person's language.</param>
/// <param name="Fields">The fields a row may fill.</param>
public sealed record ImportTargetDto(string Type, string Label, string Module, string ModuleName, IReadOnlyList<ImportFieldDto> Fields);

/// <summary>A kind of record the person may export (<c>GET transfer/sources</c>).</summary>
/// <param name="Type">The source, <c>&lt;module&gt;.&lt;plural&gt;</c>.</param>
/// <param name="Label">Its name in the person's language.</param>
/// <param name="Module">The module.</param>
/// <param name="ModuleName">The name of the module in the person's language.</param>
/// <param name="Columns">The headers of the file, in the person's language.</param>
/// <param name="ListId">The list (K-12) whose search, filters and sort an export takes; null when the source has none.</param>
public sealed record ExportSourceDto(string Type, string Label, string Module, string ModuleName, IReadOnlyList<string> Columns, string? ListId);

/// <summary>What is wrong with a line of an imported file.</summary>
/// <param name="Line">The line of the file the row starts on (the header is line 1).</param>
/// <param name="Field">The name of the field; null for the whole row.</param>
/// <param name="Message">The text, in the language of the person who imported.</param>
public sealed record ImportLineErrorDto(int Line, string? Field, string Message);

/// <summary>An import of a file into a target: its file, its columns and how they are matched, its counts and its state.</summary>
/// <param name="Id">The id of the import.</param>
/// <param name="Target">The target (<c>sample.notes</c>).</param>
/// <param name="TargetLabel">Its name in the person's language (the type when the target is gone).</param>
/// <param name="FileName">The name of the file, cleaned.</param>
/// <param name="Status">The state.</param>
/// <param name="Headers">The headers of the file, in their order.</param>
/// <param name="Mapping">The column of each field: field name → index in <paramref name="Headers"/>.</param>
/// <param name="Rows">The rows of the file below the header.</param>
/// <param name="Valid">Rows the test run found fine.</param>
/// <param name="Invalid">Rows the test run found wrong.</param>
/// <param name="Imported">Rows that became records.</param>
/// <param name="Failed">Rows the import left out.</param>
/// <param name="HasFile">The file is still kept (until the import, at most seven days).</param>
/// <param name="CreatedAt">When the file came (UTC).</param>
/// <param name="CompletedAt">When the import ended (UTC); null before.</param>
/// <param name="ErrorCount">How many errors are kept (at most 1000 per run; the counts go on).</param>
/// <param name="Errors">The first errors, by line (at most 100).</param>
public sealed record ImportJobDto(
    Guid Id,
    string Target,
    string TargetLabel,
    string FileName,
    ImportJobStatus Status,
    IReadOnlyList<string> Headers,
    IReadOnlyDictionary<string, int> Mapping,
    int Rows,
    int Valid,
    int Invalid,
    int Imported,
    int Failed,
    bool HasFile,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    int ErrorCount,
    IReadOnlyList<ImportLineErrorDto> Errors);

/// <summary>The outcome of a whole file in one go (<c>POST transfer/imports/{type}</c>): the counts and the errors by line.</summary>
/// <param name="Rows">The rows of the file below the header.</param>
/// <param name="Valid">Rows that are fine.</param>
/// <param name="Invalid">Rows that are not.</param>
/// <param name="Imported">Rows that became records (0 in a test run).</param>
/// <param name="Failed">Rows the import left out (0 in a test run).</param>
/// <param name="Errors">The errors by line (at most 1000; the counts go on).</param>
public sealed record ImportSummaryDto(int Rows, int Valid, int Invalid, int Imported, int Failed, IReadOnlyList<ImportLineErrorDto> Errors);

/// <summary>The events of import and export (published in the outbox of the kernel).</summary>
public static class TransferEvents
{
    /// <summary>An import ended (payload <see cref="ImportCompletedEvent"/>); every record it made raised the events of its module.</summary>
    public const string ImportCompleted = "kernel.import.completed";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="TransferEvents.ImportCompleted"/>: never the content of the file.</summary>
/// <param name="Job">The id of the import.</param>
/// <param name="Target">The target (<c>sample.notes</c>).</param>
/// <param name="FileName">The name of the file.</param>
/// <param name="Rows">The rows of the file.</param>
/// <param name="Imported">Rows that became records.</param>
/// <param name="Failed">Rows that were left out.</param>
public sealed record ImportCompletedEvent(Guid Job, string Target, string FileName, int Rows, int Imported, int Failed);
