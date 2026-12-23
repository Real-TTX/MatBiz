using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Plans;

/// <summary>
/// A plan of the backup (<c>/Settings/Backup/Plans/Edit</c>): target, scope, schedule, retention, encryption; "Jetzt sichern" for a stored one.
/// Without an id it creates one.
/// </summary>
internal sealed class EditModel(IBackupPlans plans, IBackupTargets targets, IBackups backups) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>The target; an address may name it (the page of MatCloud does).</summary>
    [BindProperty(SupportsGet = true)]
    public string? TargetId { get; set; }

    [BindProperty]
    public string? Scope { get; set; } = nameof(BackupScope.DatabaseAndFiles);

    [BindProperty]
    public string? Schedule { get; set; } = nameof(BackupScheduleKind.Daily);

    [BindProperty]
    public int IntervalHours { get; set; } = 6;

    /// <summary>The time of day, <c>HH:mm</c>.</summary>
    [BindProperty]
    public string? TimeOfDay { get; set; } = "02:30";

    [BindProperty]
    public string? DayOfWeek { get; set; } = nameof(System.DayOfWeek.Sunday);

    [BindProperty]
    public int DayOfMonth { get; set; } = 1;

    [BindProperty]
    public int KeepLast { get; set; } = 7;

    [BindProperty]
    public int KeepDaily { get; set; }

    [BindProperty]
    public int KeepWeekly { get; set; }

    [BindProperty]
    public int KeepMonthly { get; set; }

    [BindProperty]
    public string? Passphrase { get; set; }

    [BindProperty]
    public bool RemovePassphrase { get; set; }

    [BindProperty]
    public bool IsEnabled { get; set; } = true;

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The plan as stored; null for a new one.</summary>
    public BackupPlanDto? Plan { get; private set; }

    public IReadOnlyList<Choice> Targets { get; private set; } = [];

    /// <summary>The ids of the targets in MatCloud, separated by comma: what does not hold there hides (C-05).</summary>
    public string CloudTargets { get; private set; } = string.Empty;

    /// <summary>The ids of the other targets.</summary>
    public string OtherTargets { get; private set; } = string.Empty;

    /// <summary>Whether the chosen target is in MatCloud.</summary>
    public bool IsCloud => TargetId is { Length: > 0 } id && CloudTargets.Contains(id, StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<Choice> Schedules =>
    [
        new(nameof(BackupScheduleKind.Daily), Text.T("backup.Schedule.Daily")),
        new(nameof(BackupScheduleKind.Weekly), Text.T("backup.Schedule.Weekly")),
        new(nameof(BackupScheduleKind.Monthly), Text.T("backup.Schedule.Monthly")),
        new(nameof(BackupScheduleKind.Hourly), Text.T("backup.Schedule.Hourly")),
    ];

    public IReadOnlyList<Choice> Days =>
        [.. new[] { System.DayOfWeek.Monday, System.DayOfWeek.Tuesday, System.DayOfWeek.Wednesday, System.DayOfWeek.Thursday, System.DayOfWeek.Friday, System.DayOfWeek.Saturday, System.DayOfWeek.Sunday }
            .Select(d => new Choice(d.ToString(), BackupView.Day(d)))];

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await plans.FindAsync(id, Ct) is not { } plan)
            {
                return NotFound();
            }

            Show(plan);
        }

        await LoadTargetsAsync();
        if (Id is null && TargetId is null && Targets.Count > 0)
        {
            TargetId = Targets[0].Value;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Id is { } existing && await plans.FindAsync(existing, Ct) is null)
        {
            return NotFound();
        }

        var input = new BackupPlanInput
        {
            Name = Name,
            TargetId = Guid.TryParse(TargetId, out var target) ? target : null,
            Scope = Enum.TryParse<BackupScope>(Scope, out var scope) ? scope : (BackupScope)(-1),
            Timing = new BackupTiming(
                Enum.TryParse<BackupScheduleKind>(Schedule, out var kind) ? kind : (BackupScheduleKind)(-1),
                IntervalHours,
                TimeOnly.TryParseExact(TimeOfDay, ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : new TimeOnly(2, 30),
                Enum.TryParse<DayOfWeek>(DayOfWeek, out var day) ? day : System.DayOfWeek.Sunday,
                DayOfMonth),
            Retention = new BackupRetentionRules(KeepLast, KeepDaily, KeepWeekly, KeepMonthly),
            Passphrase = Passphrase,
            RemovePassphrase = RemovePassphrase,
            IsEnabled = IsEnabled,
        };

        BackupPlanDto saved;
        try
        {
            saved = await plans.SaveAsync(Id, input, Revision, Ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, BackupView.Message(ex));
            Plan = Id is { } id ? await plans.FindAsync(id, Ct) : null;
            Passphrase = null;
            await LoadTargetsAsync();
            return Page();
        }

        Flash(Text.T(Id is null ? "backup.Plans.Created" : "backup.Plans.Saved", saved.Name));
        return LocalRedirect("/Settings/Backup/Plans");
    }

    /// <summary>Runs the stored plan now (the form's changes are not saved) and goes to the overview.</summary>
    public async Task<IActionResult> OnPostRunAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            var run = await backups.RunNowAsync(id, Ct);
            if (run.Status == BackupRunStatus.Ok)
            {
                Flash(Text.T("backup.Index.RunOk", run.FileName ?? string.Empty));
            }
            else
            {
                FlashError(Text.T("backup.Index.RunFailed", run.Message ?? string.Empty));
            }
        }
        catch (BizException ex)
        {
            FlashError(BackupView.Message(ex));
        }

        return LocalRedirect(BackupView.Home);
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        await plans.DeleteAsync(id, Ct);
        Flash(Text.T("backup.Plans.Deleted"));
        return LocalRedirect("/Settings/Backup/Plans");
    }

    /// <summary>
    /// "Sicherung einrichten" on the page of MatCloud: the target there, made when there is none yet, and then a new plan with it. Nothing else to enter, so
    /// nobody has to know that a plan needs a target.
    /// </summary>
    public async Task<IActionResult> OnPostCloudAsync()
    {
        var target = (await targets.ListAsync(Ct)).FirstOrDefault(t => t.Kind == BackupTargetKind.MatCloud);
        try
        {
            target ??= await targets.SaveAsync(null, new BackupTargetInput { Name = BackupView.Kind(BackupTargetKind.MatCloud), Kind = BackupTargetKind.MatCloud }, null, Ct);
        }
        catch (BizException ex)
        {
            FlashError(BackupView.Message(ex));
            return LocalRedirect("/Settings/Connections/MatCloud");
        }

        return LocalRedirect("/Settings/Backup/Plans/Edit?TargetId=" + target.Id.ToString("D"));
    }

    private async Task LoadTargetsAsync()
    {
        var all = await targets.ListAsync(Ct);
        Targets = [.. all.Select(t => new Choice(t.Id.ToString("D"), t.Name))];
        CloudTargets = string.Join(',', all.Where(t => t.Kind == BackupTargetKind.MatCloud).Select(t => t.Id.ToString("D")));
        OtherTargets = string.Join(',', all.Where(t => t.Kind != BackupTargetKind.MatCloud).Select(t => t.Id.ToString("D")));
    }

    private void Show(BackupPlanDto plan)
    {
        Plan = plan;
        Name = plan.Name;
        TargetId = plan.TargetId.ToString("D");
        Scope = plan.Scope.ToString();
        Schedule = plan.Timing.Kind.ToString();
        IntervalHours = plan.Timing.IntervalHours;
        TimeOfDay = plan.Timing.TimeOfDay.ToString("HH:mm", CultureInfo.InvariantCulture);
        DayOfWeek = plan.Timing.DayOfWeek.ToString();
        DayOfMonth = plan.Timing.DayOfMonth;
        (KeepLast, KeepDaily, KeepWeekly, KeepMonthly) = (plan.Retention.KeepLast, plan.Retention.KeepDaily, plan.Retention.KeepWeekly, plan.Retention.KeepMonthly);
        IsEnabled = plan.IsEnabled;
        Revision = plan.Revision;
    }
}
