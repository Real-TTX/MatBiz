namespace MatBiz.Kernel.Lists;

/// <summary>
/// A text as a LIKE pattern that contains it (port of generation 2), for <c>EF.Functions.ILike</c> with PostgreSQL's default escape character
/// (the backslash): <c>%</c>, <c>_</c> and <c>\</c> of the text are escaped, so they are searched as text.
/// </summary>
public static class SqlLike
{
    /// <summary><c>%text%</c> with the wildcards of <paramref name="text"/> escaped (trimmed first).</summary>
    public static string Contains(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return "%" + text.Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
    }
}
