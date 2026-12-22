using MatBiz.Contracts;
using MatBiz.Contracts.Transfer;
using MatBiz.Kernel.Texts;

namespace MatBiz.Kernel.Transfer;

/// <summary>
/// Helpers for an <see cref="IImportTarget"/>: what a module's service says (a <see cref="BizException"/> with its key and its field) as the
/// result of a row, in the language of the one who acts.
/// </summary>
public static class ImportRows
{
    /// <summary>
    /// Runs <paramref name="action"/> (a check or the saving of one row through the module's service) and turns a <see cref="BizException"/> into a
    /// failed row: its text in the person's language, its field through <paramref name="fieldOf"/> (the property of the module's DTO → the name of
    /// the <see cref="ImportField"/>; without it the field as the exception names it).
    /// </summary>
    /// <param name="action">The check or the saving; returns the id of the new record (null for a check).</param>
    /// <param name="fieldOf">The name of the import field of a property of the module's input; null keeps the name.</param>
    public static async Task<ImportRowResult> RunAsync(Func<Task<Guid?>> action, Func<string?, string?>? fieldOf = null)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            return ImportRowResult.Ok(await action());
        }
        catch (BizException ex)
        {
            return Failed(ex, fieldOf);
        }
    }

    /// <summary>The failed row of <paramref name="exception"/>: its text in the person's language at its field (through <paramref name="fieldOf"/>).</summary>
    public static ImportRowResult Failed(BizException exception, Func<string?, string?>? fieldOf = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var field = fieldOf is null ? exception.Field : fieldOf(exception.Field);
        return ImportRowResult.Fail(field, Text.T(exception.TextKey, [.. exception.Args]));
    }

    /// <summary>A failed row with the text of <paramref name="textKey"/> in the person's language at <paramref name="field"/>.</summary>
    public static ImportRowResult Fail(string? field, string textKey, params object[] args) =>
        ImportRowResult.Fail(field, Text.T(textKey, args));
}
