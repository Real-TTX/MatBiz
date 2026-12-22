using System.Text.RegularExpressions;

namespace MatBiz.Contracts.Rights;

/// <summary>
/// The form of a right (K-04): <c>module.right</c>, lower case, at most 64 characters, letters, digits, <c>_</c> and dots, no dash. The platform
/// contract allows <c>^[a-z0-9][a-z0-9_-]{0,63}$</c> and C-01 turns every dot into a dash; a dash of our own could not come back.
/// </summary>
public static partial class RightKey
{
    /// <summary>The longest key.</summary>
    public const int MaxLength = 64;

    /// <summary>Whether <paramref name="key"/> is a well-formed right (without looking at its prefix).</summary>
    public static bool IsValid(string? key) => key is not null && Pattern().IsMatch(key);

    /// <summary>Whether <paramref name="key"/> is a well-formed right that begins with <c>&lt;moduleId&gt;.</c>.</summary>
    public static bool IsValid(string? key, string moduleId) =>
        IsValid(key) && moduleId is { Length: > 0 } && key!.Length > moduleId.Length + 1 && key.StartsWith(moduleId + ".", StringComparison.Ordinal);

    [GeneratedRegex("^[a-z0-9][a-z0-9_.]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
