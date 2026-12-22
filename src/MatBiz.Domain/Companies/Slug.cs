using System.Globalization;
using System.Text;

namespace MatBiz.Domain.Companies;

/// <summary>
/// The short name of a company (<c>mueller-gmbh</c>), unique in an installation (port of <c>TenantSlug</c> of generation 2): lower case
/// letters, digits and single dashes between them, at most <see cref="MaxLength"/> characters.
/// </summary>
public static class Slug
{
    /// <summary>The longest slug.</summary>
    public const int MaxLength = 60;

    /// <summary>The slug of a name that has no letter or digit.</summary>
    public const string Fallback = "firma";

    /// <summary>
    /// The slug of <paramref name="name"/>: umlauts written out (ä → ae, ß → ss), other accents dropped, lower case, every run of other
    /// characters a single dash, no dash at either end, at most <see cref="MaxLength"/> characters; <see cref="Fallback"/> when nothing is left.
    /// </summary>
    public static string From(string? name)
    {
        var text = (name ?? string.Empty).Trim().ToLowerInvariant()
            .Replace("\u00e4", "ae", StringComparison.Ordinal)
            .Replace("\u00f6", "oe", StringComparison.Ordinal)
            .Replace("\u00fc", "ue", StringComparison.Ordinal)
            .Replace("\u00df", "ss", StringComparison.Ordinal);

        var slug = new StringBuilder(text.Length);
        var dash = false;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (dash && slug.Length > 0)
                {
                    slug.Append('-');
                }

                slug.Append(c);
                dash = false;
            }
            else
            {
                dash = true;
            }
        }

        var result = slug.ToString();
        if (result.Length > MaxLength)
        {
            result = result[..MaxLength].TrimEnd('-');
        }

        return result.Length == 0 ? Fallback : result;
    }

    /// <summary>Whether <paramref name="slug"/> is a slug: 1 to <see cref="MaxLength"/> characters, lower case letters and digits, single dashes between them.</summary>
    public static bool IsValid(string? slug)
    {
        if (string.IsNullOrEmpty(slug) || slug.Length > MaxLength || slug[0] == '-' || slug[^1] == '-')
        {
            return false;
        }

        for (var i = 0; i < slug.Length; i++)
        {
            var c = slug[i];
            if (c == '-')
            {
                if (slug[i - 1] == '-')
                {
                    return false;
                }
            }
            else if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The <paramref name="n"/>th variant of <paramref name="slug"/> for when it is taken: <c>mueller-gmbh-2</c>, shortened so that it stays a
    /// valid slug. <paramref name="n"/> 1 is the slug itself.
    /// </summary>
    public static string Numbered(string slug, int n)
    {
        ArgumentException.ThrowIfNullOrEmpty(slug);
        ArgumentOutOfRangeException.ThrowIfLessThan(n, 1);
        if (n == 1)
        {
            return slug;
        }

        var suffix = "-" + n.ToString(CultureInfo.InvariantCulture);
        var stem = slug.Length + suffix.Length > MaxLength ? slug[..(MaxLength - suffix.Length)].TrimEnd('-') : slug;
        return stem + suffix;
    }
}
