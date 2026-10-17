using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace MatBiz.Core.Versioning;

/// <summary>
/// A semantic version (major.minor.patch with an optional pre-release after a dash). Build metadata after a plus sign is ignored,
/// as the specification says. Used for modules, plugins and the platform API.
/// </summary>
public sealed record SemVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<SemVersion>
{
    public static SemVersion Parse(string text)
        => TryParse(text, out var version) ? version : throw new FormatException($"'{text}' ist keine gültige Version (erwartet: 1.2.3).");

    public static bool TryParse(string? text, [NotNullWhen(true)] out SemVersion? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var core = text.Trim().TrimStart('v', 'V');
        var plus = core.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            core = core[..plus];
        }

        string? pre = null;
        var dash = core.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            pre = core[(dash + 1)..];
            core = core[..dash];
            if (pre.Length == 0)
            {
                return false;
            }
        }

        var parts = core.Split('.');
        if (parts.Length is < 1 or > 3)
        {
            return false;
        }

        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        version = new SemVersion(numbers[0], numbers[1], numbers[2], pre);
        return true;
    }

    public int CompareTo(SemVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var result = Major.CompareTo(other.Major);
        if (result == 0) { result = Minor.CompareTo(other.Minor); }
        if (result == 0) { result = Patch.CompareTo(other.Patch); }
        if (result != 0)
        {
            return result;
        }

        // A pre-release is lower than the release of the same number.
        return (PreRelease, other.PreRelease) switch
        {
            (null, null) => 0,
            (null, _) => 1,
            (_, null) => -1,
            _ => string.CompareOrdinal(PreRelease, other.PreRelease),
        };
    }

    public static bool operator <(SemVersion a, SemVersion b) => a.CompareTo(b) < 0;

    public static bool operator >(SemVersion a, SemVersion b) => a.CompareTo(b) > 0;

    public static bool operator <=(SemVersion a, SemVersion b) => a.CompareTo(b) <= 0;

    public static bool operator >=(SemVersion a, SemVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}

/// <summary>
/// A range of versions, written as space separated comparisons: <c>"&gt;=1.0 &lt;2.0"</c>, <c>"^1.2"</c> (same major, at least 1.2),
/// <c>"~1.2"</c> (same minor), <c>"1.2.3"</c> (exactly) or <c>"*"</c>. A plugin says with it which platform API it needs.
/// </summary>
public sealed class VersionRange
{
    private readonly List<(string Op, SemVersion Version)> _rules;

    private VersionRange(string text, List<(string, SemVersion)> rules)
    {
        Text = text;
        _rules = rules;
    }

    public string Text { get; }

    public static VersionRange Parse(string text)
        => TryParse(text, out var range) ? range : throw new FormatException($"'{text}' ist kein gültiger Versionsbereich (z. B. \">=1.0 <2.0\").");

    public static bool TryParse(string? text, [NotNullWhen(true)] out VersionRange? range)
    {
        range = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var rules = new List<(string, SemVersion)>();
        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "*")
            {
                continue;
            }

            var op = token.StartsWith(">=", StringComparison.Ordinal) || token.StartsWith("<=", StringComparison.Ordinal) ? token[..2]
                : token[0] is '>' or '<' or '=' or '^' or '~' ? token[..1]
                : "=";
            var number = op == "=" && token[0] != '=' ? token : token[op.Length..];
            if (!SemVersion.TryParse(number, out var version))
            {
                return false;
            }

            switch (op)
            {
                case "^":
                    rules.Add((">=", version));
                    rules.Add(("<", new SemVersion(version.Major + 1, 0, 0)));
                    break;
                case "~":
                    rules.Add((">=", version));
                    rules.Add(("<", new SemVersion(version.Major, version.Minor + 1, 0)));
                    break;
                default:
                    rules.Add((op, version));
                    break;
            }
        }

        range = new VersionRange(text.Trim(), rules);
        return true;
    }

    public bool Contains(SemVersion version) => _rules.All(rule => rule.Op switch
    {
        ">=" => version >= rule.Version,
        "<=" => version <= rule.Version,
        ">" => version > rule.Version,
        "<" => version < rule.Version,
        _ => version.CompareTo(rule.Version) == 0,
    });

    public override string ToString() => Text;
}
