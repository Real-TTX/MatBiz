using System.Text.RegularExpressions;
using MatBiz.Contracts.Backup;

namespace MatBiz.Host.Backup;

/// <summary>A backup file at a target, as far as a store and the retention rules need to know.</summary>
/// <param name="Name">The file name.</param>
/// <param name="CreatedUtc">When it was written (UTC).</param>
/// <param name="Size">The size in bytes.</param>
public sealed record BackupFileInfo(string Name, DateTime CreatedUtc, long Size)
{
    /// <summary>What the target itself calls it, where a name is not enough (MatCloud, C-05); null elsewhere.</summary>
    public string? Id { get; init; }

    /// <summary>The device that made it, where several installations write to one place; null elsewhere.</summary>
    public string? Device { get; init; }

    /// <summary>Whether this installation made it: only these count for the retention and may be deleted.</summary>
    public bool IsOwn { get; init; } = true;

    /// <summary>What names it to the store.</summary>
    public string Key => BackupNames.KeyOf(Name, Id);
}

/// <summary>
/// Which backups of a plan are kept (port of generation 2). The rules add up: the newest N are kept, and the newest of each of the last D days,
/// W weeks and M months. Everything else can go. A rule that is 0 keeps nothing; with all rules 0 nothing is deleted (a plan without a rule
/// must not eat its own history).
/// </summary>
public static class BackupRetention
{
    public static IReadOnlyList<BackupFileInfo> ToDelete(IEnumerable<BackupFileInfo> files, int keepLast, int keepDaily, int keepWeekly, int keepMonthly, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(zone);
        var all = files.OrderByDescending(f => f.CreatedUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).ToList();
        if (keepLast <= 0 && keepDaily <= 0 && keepWeekly <= 0 && keepMonthly <= 0)
        {
            return [];
        }

        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in all.Take(Math.Max(0, keepLast)))
        {
            keep.Add(f.Name);
        }

        KeepNewestPer(all, keep, keepDaily, f => Local(f, zone).Date);
        KeepNewestPer(all, keep, keepWeekly, f => StartOfWeek(Local(f, zone).Date));
        KeepNewestPer(all, keep, keepMonthly, f => new DateTime(Local(f, zone).Year, Local(f, zone).Month, 1, 0, 0, 0, DateTimeKind.Unspecified));
        return [.. all.Where(f => !keep.Contains(f.Name))];
    }

    /// <summary>The same with the rules of a plan.</summary>
    public static IReadOnlyList<BackupFileInfo> ToDelete(IEnumerable<BackupFileInfo> files, BackupRetentionRules rules, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return ToDelete(files, rules.KeepLast, rules.KeepDaily, rules.KeepWeekly, rules.KeepMonthly, zone);
    }

    private static void KeepNewestPer(List<BackupFileInfo> newestFirst, HashSet<string> keep, int count, Func<BackupFileInfo, DateTime> period)
    {
        if (count <= 0)
        {
            return;
        }

        var seen = new HashSet<DateTime>();
        foreach (var f in newestFirst)
        {
            var p = period(f);
            if (seen.Count >= count && !seen.Contains(p))
            {
                break;
            }

            if (seen.Add(p))
            {
                keep.Add(f.Name);
            }
        }
    }

    private static DateTime Local(BackupFileInfo f, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(f.CreatedUtc, DateTimeKind.Utc), zone);

    private static DateTime StartOfWeek(DateTime date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
}

/// <summary>When a backup plan runs next (port of generation 2). The times of a plan are the clock of the installation (its time zone), the answer is UTC.</summary>
public static class BackupSchedule
{
    /// <summary>The first run after <paramref name="afterUtc"/>.</summary>
    public static DateTime Next(BackupTiming timing, DateTime afterUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(timing);
        ArgumentNullException.ThrowIfNull(zone);
        var after = DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc);
        if (timing.Kind == BackupScheduleKind.Hourly)
        {
            return after.AddHours(Math.Clamp(timing.IntervalHours, 1, 168));
        }

        var local = TimeZoneInfo.ConvertTimeFromUtc(after, zone);
        var date = DateOnly.FromDateTime(local);
        for (var i = 0; i < 400; i++)
        {
            var day = date.AddDays(i);
            if (!Matches(timing, day))
            {
                continue;
            }

            var candidate = ToUtc(day, timing.TimeOfDay, zone);
            if (candidate > after)
            {
                return candidate;
            }
        }

        return after.AddDays(1);
    }

    private static bool Matches(BackupTiming timing, DateOnly day) => timing.Kind switch
    {
        BackupScheduleKind.Daily => true,
        BackupScheduleKind.Weekly => day.DayOfWeek == timing.DayOfWeek,

        // "the 31st" in a month with 30 days means the last day of that month
        BackupScheduleKind.Monthly => day.Day == Math.Min(Math.Clamp(timing.DayOfMonth, 1, 31), DateTime.DaysInMonth(day.Year, day.Month)),
        _ => false,
    };

    /// <summary>A time that does not exist (the hour that is skipped when the clocks go forward) runs an hour later.</summary>
    private static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            local = local.AddHours(1);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}

/// <summary>
/// File names of backups: <c>matbiz-{name}_{plan}-{yyyyMMdd-HHmmss}.mbbackup</c>, <c>.mbbackup.enc</c> when the file is encrypted. The plan is the end of
/// its id: names of plans change and repeat, and several installations may write to one share, so only the id says whose backup a file is (C-05). Names
/// without it (from before C-05, a download, a safety copy) stay valid.
/// </summary>
public static partial class BackupNames
{
    /// <summary>The characters of a plan's id in a file name: the last ones, the first ones are only the time it was made.</summary>
    private const int PlanLength = 12;

    /// <summary>Between the name and the plan; a name never contains it.</summary>
    private const char PlanMark = '_';

    public const string Extension = ".mbbackup";

    public const string EncryptedExtension = ".mbbackup.enc";

    private const string Prefix = "matbiz-";

    /// <summary>Whether <paramref name="name"/> is the name of a backup (and only a name: no folder in it).</summary>
    public static bool IsBackup(string? name) =>
        name is not null
        && name.StartsWith(Prefix, StringComparison.Ordinal)
        && (name.EndsWith(Extension, StringComparison.Ordinal) || name.EndsWith(EncryptedExtension, StringComparison.Ordinal))
        && name.IndexOfAny(['/', '\\', ':']) < 0
        && !name.Contains("..", StringComparison.Ordinal);

    public static bool IsEncrypted(string name) => name is not null && name.EndsWith(EncryptedExtension, StringComparison.Ordinal);

    /// <summary>The name of a backup of <paramref name="label"/> (a plan's name, as a slug) at <paramref name="utc"/>; with <paramref name="plan"/> it names its plan.</summary>
    public static string Make(string label, DateTime utc, bool encrypted, Guid? plan = null) =>
        Prefix + Slug(label) + (plan is { } id ? PlanMark + PlanKey(id) : string.Empty)
        + "-" + utc.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + (encrypted ? EncryptedExtension : Extension);

    /// <summary>A plan's name as the files carry it: small letters, digits and hyphens, at most 40. Different names may have the same one.</summary>
    public static string Slug(string? label)
    {
        var slug = new string([.. (label ?? string.Empty).ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')]).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return slug.Length == 0 ? "backup" : slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    /// <summary>
    /// Whether <paramref name="name"/> says that a run of <paramref name="plan"/> made it; null when it names no plan. Only a name exactly as
    /// <see cref="Make"/> writes it counts: a copy somebody set aside ("... (1)", "...-before-the-move") belongs to nobody.
    /// </summary>
    public static bool? IsOf(string name, Guid plan) =>
        !IsBackup(name) || !name.Contains(PlanMark, StringComparison.Ordinal) ? null
            : MadeName().Match(name) is { Success: true } made && made.Groups["plan"].Value == PlanKey(plan);

    /// <summary>What names a backup at a target that gives it an id (MatCloud): <c>name?id</c>; without an id the name.</summary>
    public static string KeyOf(string name, string? id) => string.IsNullOrEmpty(id) ? name : name + "?" + id;

    /// <summary>The name and the id of a key made by <see cref="KeyOf"/>.</summary>
    public static (string Name, string? Id) SplitKey(string? key)
    {
        var text = key ?? string.Empty;
        var cut = text.IndexOf('?', StringComparison.Ordinal);
        return cut < 0 ? (text, null) : (text[..cut], text[(cut + 1)..]);
    }

    private static string PlanKey(Guid plan) => plan.ToString("N")[^PlanLength..];

    [GeneratedRegex(@"^matbiz-[a-z0-9-]{1,40}_(?<plan>[0-9a-f]{12})-[0-9]{8}-[0-9]{6}\.mbbackup(\.enc)?\z", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex MadeName();
}
