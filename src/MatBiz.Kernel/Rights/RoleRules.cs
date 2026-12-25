using MatBiz.Contracts.Modules;

namespace MatBiz.Kernel.Rights;

/// <summary>A default role every company has: its key, level, place and the text key of its name.</summary>
/// <param name="Key">The key.</param>
/// <param name="Level">The level: it has every right up to it.</param>
/// <param name="SortOrder">Its place.</param>
/// <param name="NameKey">The text key of its name (in the language of the company when it is created).</param>
/// <param name="DescriptionKey">The text key of its description.</param>
public sealed record StandardRole(string Key, RightLevel Level, int SortOrder, string NameKey, string DescriptionKey);

/// <summary>The rules of roles as pure functions (K-04).</summary>
public static class RoleRules
{
    /// <summary>The key of the default role "Lesen".</summary>
    public const string Viewer = "viewer";

    /// <summary>The key of the default role "Mitarbeit": what a new member of a company gets.</summary>
    public const string Staff = "staff";

    /// <summary>The key of the default role "Leitung".</summary>
    public const string Manager = "manager";

    /// <summary>The role a person gets who just became a member of a company.</summary>
    public const string MemberRole = Staff;

    /// <summary>The default roles, in their order.</summary>
    public static IReadOnlyList<StandardRole> Standard { get; } =
    [
        new(Viewer, RightLevel.Viewer, 10, "rights.Role.Viewer", "rights.Role.Viewer.Description"),
        new(Staff, RightLevel.Staff, 20, "rights.Role.Staff", "rights.Role.Staff.Description"),
        new(Manager, RightLevel.Manager, 30, "rights.Role.Manager", "rights.Role.Manager.Description"),
    ];

    /// <summary>Whether a default role of <paramref name="level"/> has <paramref name="right"/> without a difference: every right up to its level.</summary>
    public static bool IsDefault(RightLevel? level, RightDefinition right)
    {
        ArgumentNullException.ThrowIfNull(right);
        return level is { } own && right.Level <= own;
    }

    /// <summary>
    /// The rights of a role among <paramref name="catalog"/>: a default role (<paramref name="level"/> set) has every right up to its level, a
    /// role of the company's own none; then the rows decide (<c>true</c> gives, <c>false</c> takes).
    /// </summary>
    public static IReadOnlySet<string> RightsOf(RightLevel? level, IReadOnlyDictionary<string, bool> rows, IEnumerable<RightDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog
            .Where(r => rows.TryGetValue(r.Key, out var granted) ? granted : IsDefault(level, r))
            .Select(r => r.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static IReadOnlySet<string> RightsOf(Role role, IEnumerable<RoleRight> rows, IEnumerable<RightDefinition> catalog) =>
        RightsOf(role.IsStandard ? role.Level : null, Rows(rows), catalog);

    /// <summary>
    /// <paramref name="rights"/> and what they bring along (<see cref="RightDefinition.Includes"/>), as far as <paramref name="catalog"/> has it: what is gone with its module
    /// does not come back this way.
    /// </summary>
    public static IReadOnlySet<string> WithIncluded(IEnumerable<string> rights, IReadOnlyList<RightDefinition> catalog)
    {
        ArgumentNullException.ThrowIfNull(rights);
        ArgumentNullException.ThrowIfNull(catalog);
        var all = rights.ToHashSet(StringComparer.Ordinal);
        var open = new Queue<string>(all);
        while (open.TryDequeue(out var key))
        {
            foreach (var included in catalog.FirstOrDefault(r => r.Key == key)?.Includes ?? [])
            {
                if (catalog.Any(r => r.Key == included) && all.Add(included))
                {
                    open.Enqueue(included);
                }
            }
        }

        return all;
    }

    internal static Dictionary<string, bool> Rows(IEnumerable<RoleRight> rows) =>
        rows.GroupBy(r => r.Right, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().IsGranted, StringComparer.Ordinal);
}
