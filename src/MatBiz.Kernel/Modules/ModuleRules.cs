using System.Text.RegularExpressions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Modules;

/// <summary>
/// The checks of the manifests (port of <c>Describe</c> and <c>Admit</c> of generation 2) and their order (port of <c>Order</c>), as pure
/// functions. Any problem stops the start (<see cref="IModules"/> refuses to be built), each one a sentence with the module and the reason.
/// </summary>
public static partial class ModuleRules
{
    /// <summary>Ids a module may not have: they are addresses or names of the kernel and the host.</summary>
    public static IReadOnlySet<string> ReservedIds { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "kernel", "host", "api", "admin", "account", "company", "settings", "search", "error", "health", "openapi",
    };

    /// <summary>
    /// The id of a module: a lower case letter, then lower case letters and digits, at most 40 characters (<c>ModuleState.ModuleId</c>).
    /// Unlike generation 2 without a dash: the id is the prefix of the rights, and a right has no dash (C-01).
    /// </summary>
    [GeneratedRegex("^[a-z][a-z0-9]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex IdPattern();

    /// <summary>A right: lower case, at most 64 characters, letters, digits, <c>_</c> and dots, no dash (C-01 turns every dot into a dash).</summary>
    [GeneratedRegex("^[a-z0-9][a-z0-9_.]{0,63}$", RegexOptions.CultureInvariant)]
    public static partial Regex RightPattern();

    /// <summary>
    /// Everything wrong with <paramref name="modules"/>, as sentences; empty when all is well. An id in <c>Requires</c> or <c>Uses</c> has to be
    /// one of <see cref="ModuleIds"/> (or an installed module: the modules of the tests).
    /// </summary>
    public static IReadOnlyList<string> Problems(IReadOnlyCollection<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var problems = new List<string>();
        var installed = modules.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var known = new HashSet<string>(ModuleIds.All, StringComparer.Ordinal);
        known.UnionWith(installed);

        foreach (var group in modules.GroupBy(m => m.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add($"Module '{group.Key}': the id is used by {group.Count()} modules ({string.Join(", ", group.Select(m => m.Module.GetType().FullName))}).");
        }

        foreach (var module in modules)
        {
            var id = module.Id ?? string.Empty;
            if (!IdPattern().IsMatch(id))
            {
                problems.Add($"Module '{id}' ({module.Module.GetType().FullName}): the id must be a lower case letter, then lower case letters and digits, at most 40 characters.");
            }
            else if (ReservedIds.Contains(id))
            {
                problems.Add($"Module '{id}': the id is reserved for the kernel and the host.");
            }

            foreach (var right in module.Of<RightDefinition>())
            {
                if (!Contracts.Rights.RightKey.IsValid(right.Key, id))
                {
                    problems.Add($"Module '{id}': the right '{right.Key}' must begin with '{id}.' and have only lower case letters, digits, '_' and dots, at most 64 characters.");
                }
            }

            Prefixed(problems, id, "feature", module.Of<FeatureDefinition>().Select(f => f.Name));
            Prefixed(problems, id, "event", module.Of<EventDefinition>().Select(e => e.Type));
            Prefixed(problems, id, "setting", module.Of<SettingDefinition>().Select(s => s.Key));
            Prefixed(problems, id, "number range", module.Of<NumberRangeDefinition>().Select(n => n.Key));
            Prefixed(problems, id, "record type", module.Of<RecordTypeDefinition>().Select(r => r.Type));

            foreach (var entry in module.Of<MenuEntry>().SelectMany(e => e.Flatten()))
            {
                if (!PointsInto(entry.Href, id))
                {
                    problems.Add($"Module '{id}': the menu entry '{entry.TitleKey}' must point to a page below /{id} (not '{entry.Href}').");
                }
            }

            foreach (var entry in module.Of<MenuEntry>().Where(e => e.Feature is { } feature && !module.Of<FeatureDefinition>().Any(f => f.Name == feature)))
            {
                problems.Add($"Module '{id}': the menu entry '{entry.TitleKey}' depends on the feature '{entry.Feature}', which the module does not declare.");
            }

            foreach (var entry in module.Of<CreateEntry>())
            {
                if (!PointsInto(entry.Href, id))
                {
                    problems.Add($"Module '{id}': the entry '{entry.TitleKey}' of the menu New must point to a page below /{id} (not '{entry.Href}').");
                }
            }

            foreach (var type in module.Of<RecordTypeDefinition>())
            {
                if (!PointsInto(type.HrefTemplate, id) || !type.HrefTemplate.Contains("{id}", StringComparison.Ordinal))
                {
                    problems.Add($"Module '{id}': the page of the record type '{type.Type}' must be below /{id} and contain {{id}} (not '{type.HrefTemplate}').");
                }
            }

            foreach (var job in module.Of<JobDefinition>().Where(j => j.Every <= TimeSpan.Zero))
            {
                problems.Add($"Module '{id}': the job {job.JobType.Name} needs a rhythm above zero.");
            }

            foreach (var (list, name) in new[] { (module.Requires, "Requires"), (module.Uses, "Uses") })
            {
                foreach (var other in list)
                {
                    if (other == id)
                    {
                        problems.Add($"Module '{id}': it names itself in {name}.");
                    }
                    else if (name == "Requires" && !installed.Contains(other))
                    {
                        problems.Add($"Module '{id}': it requires the module '{other}', which is not installed.");
                    }
                    else if (!known.Contains(other))
                    {
                        problems.Add($"Module '{id}': '{other}' in {name} is no id of ModuleIds.");
                    }
                }
            }
        }

        Unique(problems, "schema", modules.SelectMany(m => m.Of<DatabaseDefinition>().Select(d => (m.Id, Key: d.Schema))));
        Unique(problems, "right", modules.SelectMany(m => m.Of<RightDefinition>().Select(r => (m.Id, r.Key))));
        Unique(problems, "feature", modules.SelectMany(m => m.Of<FeatureDefinition>().Select(f => (m.Id, Key: f.Name))));
        Unique(problems, "event", modules.SelectMany(m => m.Of<EventDefinition>().Select(e => (m.Id, Key: e.Type))));
        Unique(problems, "setting", modules.SelectMany(m => m.Of<SettingDefinition>().Select(s => (m.Id, s.Key))));
        Unique(problems, "number range", modules.SelectMany(m => m.Of<NumberRangeDefinition>().Select(n => (m.Id, n.Key))));
        Unique(problems, "record type", modules.SelectMany(m => m.Of<RecordTypeDefinition>().Select(r => (m.Id, Key: r.Type))));

        foreach (var cycle in Cycles(modules))
        {
            problems.Add($"Module '{cycle[0]}': its requirements go round in a circle ({string.Join(" -> ", cycle)}).");
        }

        return problems;
    }

    /// <summary>
    /// <paramref name="modules"/> so that each comes after the modules it requires (what others need first); among the ready ones by
    /// <see cref="IBizModule.Order"/>, then id. A circle (which <see cref="Problems"/> refuses) keeps the rest in that order.
    /// </summary>
    public static IReadOnlyList<ModuleManifest> Order(IEnumerable<ModuleManifest> modules)
    {
        ArgumentNullException.ThrowIfNull(modules);
        var all = modules.ToList();
        var ids = all.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        var result = new List<ModuleManifest>();
        var done = new HashSet<string>(StringComparer.Ordinal);
        var rest = all.OrderBy(m => m.Module.Order).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        while (rest.Count > 0)
        {
            var next = rest.FirstOrDefault(m => m.Requires.All(r => done.Contains(r) || !ids.Contains(r))) ?? rest[0];
            result.Add(next);
            done.Add(next.Id);
            rest.Remove(next);
        }

        return result;
    }

    private static bool HasPrefix(string key, string id) => key.StartsWith(id + ".", StringComparison.Ordinal) && key.Length > id.Length + 1;

    private static bool PointsInto(string href, string id)
    {
        var root = "/" + id;
        return href.Equals(root, StringComparison.OrdinalIgnoreCase)
               || href.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase)
               || href.StartsWith(root + "?", StringComparison.OrdinalIgnoreCase);
    }

    private static void Prefixed(List<string> problems, string id, string what, IEnumerable<string> keys)
    {
        foreach (var key in keys.Where(k => !HasPrefix(k ?? string.Empty, id)))
        {
            problems.Add($"Module '{id}': the {what} '{key}' must begin with '{id}.'.");
        }
    }

    private static void Unique(List<string> problems, string what, IEnumerable<(string Module, string Key)> keys)
    {
        foreach (var group in keys.GroupBy(k => k.Key, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            problems.Add($"Module '{group.First().Module}': the {what} '{group.Key}' is declared {group.Count()} times ({string.Join(", ", group.Select(g => g.Module).Distinct())}).");
        }
    }

    /// <summary>Every circle of requirements once, each as the path that closes it.</summary>
    private static List<List<string>> Cycles(IReadOnlyCollection<ModuleManifest> modules)
    {
        var byId = modules.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var cycles = new List<List<string>>();
        var finished = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();

        void Visit(string id)
        {
            var at = path.IndexOf(id);
            if (at >= 0)
            {
                cycles.Add([.. path[at..], id]);
                return;
            }

            if (finished.Contains(id) || !byId.TryGetValue(id, out var module))
            {
                return;
            }

            path.Add(id);
            foreach (var required in module.Requires.Where(r => r != id))
            {
                Visit(required);
            }

            path.RemoveAt(path.Count - 1);
            finished.Add(id);
        }

        foreach (var id in byId.Keys.Order(StringComparer.Ordinal))
        {
            Visit(id);
        }

        return cycles;
    }
}
