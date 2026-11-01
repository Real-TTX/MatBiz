using System.Globalization;

namespace MatBiz.Sdk.Contracts;

// ---------------------------------------------------------------------------------------------------------------------------------------------
// Import and export: a module offers its records to the module "Import & Export" (CSV files, column mapping, a test run). It registers its
// targets and sources in ConfigureServices; the import itself goes through the module's own rules (the same checks as its pages and API).
// ---------------------------------------------------------------------------------------------------------------------------------------------

/// <summary>A column a target takes: its name (also the header that is recognised), what people call it, and other headers that mean the same.</summary>
public sealed record ImportField(string Name, string Label, bool Required = false, string? Hint = null, IReadOnlyList<string>? Aliases = null);

/// <summary>The result of one row: the id of the new record, or the errors by field (the name of the <see cref="ImportField"/>, or empty).</summary>
public sealed record ImportRowResult(long? Id, IReadOnlyDictionary<string, string> Errors)
{
    public bool Succeeded => Errors.Count == 0;

    public static ImportRowResult Ok(long? id = null) => new(id, new Dictionary<string, string>());

    public static ImportRowResult Fail(IReadOnlyDictionary<string, string> errors) => new(null, errors);

    public static ImportRowResult Fail(string field, string message) => new(null, new Dictionary<string, string> { [field] = message });
}

/// <summary>A kind of record that can be imported (one new record per row) in the active tenant.</summary>
public interface IImportTarget
{
    /// <summary><c>crm.customers</c>: the module id, a dot, a plural.</summary>
    string Type { get; }

    string Label { get; }

    string ModuleId { get; }

    /// <summary>The right one needs to create these records (the right of the module, e.g. <c>crm.customers.write</c>).</summary>
    string Permission { get; }

    IReadOnlyList<ImportField> Fields { get; }

    /// <summary>Checks a row without saving anything (the test run).</summary>
    Task<ImportRowResult> ValidateAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct);

    /// <summary>Creates the record of a row, with the module's events.</summary>
    Task<ImportRowResult> ImportAsync(IReadOnlyDictionary<string, string?> row, CancellationToken ct);
}

/// <summary>A kind of record that can be exported as a table in the active tenant.</summary>
public interface IExportSource
{
    /// <summary><c>crm.customers</c>.</summary>
    string Type { get; }

    string Label { get; }

    string ModuleId { get; }

    /// <summary>The right one needs for the export (e.g. <c>crm.customers.export</c>).</summary>
    string Permission { get; }

    IReadOnlyList<string> Columns { get; }

    /// <summary>The rows, in the order of <see cref="Columns"/>; a source leaves out what the person may not see.</summary>
    IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(CancellationToken ct);
}

/// <summary>Whether a module is on in the active tenant, and its name.</summary>
public interface IModuleStatus
{
    bool IsEnabled(string moduleId);

    string Name(string moduleId);
}

/// <summary>Reads the values of an import row the way people write them in a spreadsheet.</summary>
public static class ImportValue
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string? Text(IReadOnlyDictionary<string, string?> row, string name)
        => row.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    /// <summary>A number in German (1.234,56) or international (1234.56) writing; a currency sign or a percent sign at the end is ignored.</summary>
    public static bool TryDecimal(string? text, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var clean = text.Trim().TrimEnd('€', '%').Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase).Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
        var german = clean.Contains(',') && (!clean.Contains('.') || clean.LastIndexOf(',') > clean.LastIndexOf('.'));
        if (decimal.TryParse(clean, NumberStyles.Number, german ? German : CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    public static bool TryInt(string? text, out int? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        return false;
    }

    /// <summary>An enum by its name or by one of its German words (<paramref name="label"/>), ignoring case; empty is the default.</summary>
    public static bool TryEnum<TEnum>(string? text, Func<TEnum, string> label, out TEnum? value) where TEnum : struct, Enum
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var t = text.Trim();
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(candidate.ToString(), t, StringComparison.OrdinalIgnoreCase) || string.Equals(label(candidate), t, StringComparison.OrdinalIgnoreCase))
            {
                value = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>A list in one cell, separated by commas or semicolons.</summary>
    /// <summary>Ja/Nein the way a spreadsheet writes it: ja, nein, x, 1, 0, true, false, wahr, falsch; empty is null.</summary>
    public static bool TryBool(string? text, out bool? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        switch (text.Trim().ToLowerInvariant())
        {
            case "ja" or "j" or "x" or "1" or "true" or "wahr" or "yes" or "y":
                value = true;
                return true;
            case "nein" or "n" or "0" or "false" or "falsch" or "no" or "-":
                value = false;
                return true;
            default:
                return false;
        }
    }

    public static string[] List(string? text)
        => (text ?? string.Empty).Split([',', ';', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The German words of an enum for the hint of a field: "Firma, Person".</summary>
    public static string Choices<TEnum>(Func<TEnum, string> label) where TEnum : struct, Enum => string.Join(", ", Enum.GetValues<TEnum>().Select(label));
}
