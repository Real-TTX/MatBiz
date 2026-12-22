namespace MatBiz.Kernel.Lists;

/// <summary>
/// A text as a LIKE pattern that contains it (port of generation 2): <c>%</c>, <c>_</c> and <c>\</c> of the text are escaped with
/// <see cref="Escape"/>, so they are searched as text. Name the escape character: <c>EF.Functions.ILike(n.Title, SqlLike.Contains(text), SqlLike.Escape)</c>
/// (without it Npgsql writes <c>ESCAPE ''</c>, and the backslash is a plain character).
/// </summary>
public static class SqlLike
{
    /// <summary>The escape character of the patterns, for the third argument of <c>EF.Functions.ILike</c>.</summary>
    public const string Escape = "\\";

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
