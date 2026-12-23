using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Pages.Settings.Backup;

/// <summary>The words of the pages of the backup: kinds, scopes, schedules and states in the language of the page.</summary>
internal static class BackupView
{
    /// <summary>The address of the overview.</summary>
    public const string Home = "/Settings/Backup";

    public static string Kind(BackupTargetKind kind) => Text.T("backup.Kind." + kind);

    public static string Scope(BackupScope scope) => Text.T("backup.Scope." + scope);

    public static string Status(BackupRunStatus status) => Text.T("backup.Status." + status);

    public static string Day(DayOfWeek day) => Text.T("backup.Day." + day);

    /// <summary>"täglich um 02:30" and so on.</summary>
    public static string Describe(BackupTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        var time = timing.TimeOfDay.ToString("HH:mm", CultureInfo.InvariantCulture);
        return timing.Kind switch
        {
            BackupScheduleKind.Hourly => timing.IntervalHours == 1 ? Text.T("backup.Describe.EveryHour") : Text.T("backup.Describe.Hourly", timing.IntervalHours),
            BackupScheduleKind.Daily => Text.T("backup.Describe.Daily", time),
            BackupScheduleKind.Weekly => Text.T("backup.Describe.Weekly", Day(timing.DayOfWeek), time),
            _ => Text.T("backup.Describe.Monthly", timing.DayOfMonth, time),
        };
    }

    /// <summary>Where a target writes to, in one line.</summary>
    public static string Where(BackupTargetDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return target.Kind switch
        {
            BackupTargetKind.Smb => $"\\\\{target.Host}\\{target.Share}" + (string.IsNullOrEmpty(target.Path) ? string.Empty : "\\" + target.Path.Replace('/', '\\')),
            BackupTargetKind.Local => string.IsNullOrEmpty(target.Path) ? Text.T("backup.Targets.DefaultFolder") : target.Path,
            _ => Text.T("backup.Targets.CloudWhere"),
        };
    }

    /// <summary>The choices of the scope.</summary>
    public static IReadOnlyList<Choice> Scopes() =>
        [new(nameof(BackupScope.DatabaseAndFiles), Scope(BackupScope.DatabaseAndFiles)), new(nameof(BackupScope.Database), Scope(BackupScope.Database))];

    /// <summary>The text of an error of the business layer.</summary>
    public static string Message(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return Text.T(ex.TextKey, [.. ex.Args]);
    }
}
