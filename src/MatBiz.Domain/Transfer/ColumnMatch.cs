namespace MatBiz.Domain.Transfer;

/// <summary>A field of an import as the matching of columns sees it: its name and every other name a header may give it (labels, aliases).</summary>
/// <param name="Name">The name of the field (also a header that is recognised).</param>
/// <param name="Names">The other headers that mean this field: its labels in every language and its aliases.</param>
public sealed record ColumnField(string Name, IReadOnlyList<string> Names);

/// <summary>Which column of a file goes into which field of an import (port of generation 2's <c>TransferService.AutoMap</c>).</summary>
public static class ColumnMatch
{
    /// <summary>
    /// The column of each field whose header is the field's name or one of its other names, ignoring case, spaces, dashes and every other sign
    /// that is no letter or digit. A column goes to one field at most (the first that names it); a field without a matching column is left out.
    /// </summary>
    /// <returns>Field name → index of the column in <paramref name="headers"/>.</returns>
    public static Dictionary<string, int> AutoMap(IReadOnlyList<ColumnField> fields, IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(headers);
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        var normalized = headers.Select(Normalize).ToList();
        foreach (var field in fields)
        {
            var names = field.Names.Prepend(field.Name).Select(Normalize).Where(n => n.Length > 0).ToHashSet(StringComparer.Ordinal);
            var index = normalized.FindIndex(h => h.Length > 0 && names.Contains(h));
            if (index >= 0 && !map.ContainsValue(index))
            {
                map[field.Name] = index;
            }
        }

        return map;
    }

    /// <summary>A header as the matching compares it: lower case, letters and digits only (<c>E-Mail Adresse</c> → <c>emailadresse</c>).</summary>
    public static string Normalize(string? text) =>
        new([.. (text ?? string.Empty).ToLowerInvariant().Where(char.IsLetterOrDigit)]);
}
