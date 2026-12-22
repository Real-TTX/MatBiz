using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Modules;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// A kind of record a module takes from CSV files (K-21; <see cref="TransferManifest.ImportTarget{TTarget}"/> in its manifest): one new record per
/// row, through the module's own service (the same rules as its pages and its API), never through its data. The kernel reads the file, matches
/// the columns, runs the test and the import row by row and keeps the errors; the target only checks and makes one row. It works in the company
/// of <c>IBizHost.Actor</c>; the kernel asks it only while its module is on and the person has <see cref="Permission"/> and
/// <c>kernel.transfer.import</c>.
/// </summary>
public interface IImportTarget
{
    /// <summary>The target, <c>&lt;module&gt;.&lt;plural&gt;</c> (<c>contacts.contacts</c>).</summary>
    string Type { get; }

    /// <summary>The key of its name in the catalogue.</summary>
    string LabelKey { get; }

    /// <summary>The right that makes these records (the module's right to write them).</summary>
    string Permission { get; }

    /// <summary>
    /// The fields a row may fill, in their order, with the custom fields of the kind (K-10: <c>ICustomFields.FieldsAsync</c>, the label of such a
    /// field as text): asked per call, because custom fields belong to the company.
    /// </summary>
    Task<IReadOnlyList<ImportField>> FieldsAsync(CancellationToken ct);

    /// <summary>Checks a row (field name → cell, null for a field without a column) and saves nothing: the test run.</summary>
    Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct);

    /// <summary>Makes the record of a row through the module's service, with the module's events; the errors when the rules say no.</summary>
    Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct);
}

/// <summary>
/// A kind of record a module gives out as a CSV file (K-21; <see cref="TransferManifest.ExportSource{TSource}"/> in its manifest). It reads through
/// the module's service and leaves out what the person may not see (in generation 2: the purchase price). The kernel asks it only while its
/// module is on and the person has <see cref="Permission"/> and <c>kernel.transfer.export</c>.
/// </summary>
public interface IExportSource
{
    /// <summary>The source, <c>&lt;module&gt;.&lt;plural&gt;</c> (<c>contacts.contacts</c>).</summary>
    string Type { get; }

    /// <summary>The key of its name in the catalogue.</summary>
    string LabelKey { get; }

    /// <summary>The module's own right to export these records (<c>contacts.export</c>).</summary>
    string Permission { get; }

    /// <summary>
    /// The list (K-12, <c>services.AddList(…)</c>) whose search, filters and sort an export from its page takes (<see cref="RowsAsync"/> gets them
    /// as a <see cref="ListRequest"/>); null for a source without a list.
    /// </summary>
    string? ListId { get; }

    /// <summary>
    /// The keys of the headers (or, for a custom field, its label as text), in the order of the cells of <see cref="RowsAsync"/>; asked per
    /// call, because custom fields belong to the company. Without a column the person may not see.
    /// </summary>
    Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct);

    /// <summary>
    /// Every row in the order of <see cref="ColumnsAsync"/>: all of them, or (<paramref name="query"/>) those of the list with its search, filters and
    /// sort, without a limit of pages (<c>ListRunner.AllAsync</c>).
    /// </summary>
    IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, CancellationToken ct);
}

/// <summary>An import target in a manifest (<see cref="TransferManifest.ImportTarget{TTarget}"/>).</summary>
/// <param name="Implementation">The <see cref="IImportTarget"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record ImportTargetDefinition(Type Implementation, string ModuleId);

/// <summary>An export source in a manifest (<see cref="TransferManifest.ExportSource{TSource}"/>).</summary>
/// <param name="Implementation">The <see cref="IExportSource"/>.</param>
/// <param name="ModuleId">The module.</param>
public sealed record ExportSourceDefinition(Type Implementation, string ModuleId);

/// <summary>
/// The declarations of K-21 in a module's manifest, through <see cref="ModuleBuilder.Add{T}"/>. The kernel makes the classes per call in the scope of
/// the call (registered by the module, else built from their public constructor) and offers them only while their module is on.
/// </summary>
public static class TransferManifest
{
    /// <summary>A kind of record the module takes from CSV files.</summary>
    public static ModuleBuilder ImportTarget<TTarget>(this ModuleBuilder module)
        where TTarget : class, IImportTarget
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new ImportTargetDefinition(typeof(TTarget), module.ModuleId));
    }

    /// <summary>A kind of record the module gives out as a CSV file.</summary>
    public static ModuleBuilder ExportSource<TSource>(this ModuleBuilder module)
        where TSource : class, IExportSource
    {
        ArgumentNullException.ThrowIfNull(module);
        return module.Add(new ExportSourceDefinition(typeof(TSource), module.ModuleId));
    }
}
