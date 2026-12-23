using MatBiz.Contracts;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Backup.Targets;

/// <summary>
/// A target of the backup (<c>/Settings/Backup/Targets/Edit</c>): name, kind, folder or server, share, user and password; "Prüfen" saves and
/// tries it. Without an id it creates one.
/// </summary>
internal sealed class EditModel(IBackupTargets targets) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Kind { get; set; } = nameof(BackupTargetKind.Smb);

    [BindProperty]
    public string? Path { get; set; }

    [BindProperty]
    public string? Host { get; set; }

    [BindProperty]
    public string? Share { get; set; }

    [BindProperty]
    public string? Domain { get; set; }

    [BindProperty]
    public string? UserName { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The target as stored; null for a new one.</summary>
    public BackupTargetDto? Target { get; private set; }

    /// <summary>The answer of "Prüfen", shown above the form.</summary>
    public BackupCheckDto? Check { get; private set; }

    /// <summary>
    /// The kinds to choose from. A stored target keeps its own, also while it is not offered (MatCloud without a connection), and does not change between
    /// MatCloud and another one: its backups lie where they are.
    /// </summary>
    public IReadOnlyList<Choice> Kinds
    {
        get
        {
            var kinds = Target is { } stored
                ? targets.Kinds.Append(stored.Kind).Where(k => (k == BackupTargetKind.MatCloud) == (stored.Kind == BackupTargetKind.MatCloud)).Distinct()
                : targets.Kinds;
            return [.. kinds.Select(k => new Choice(k.ToString(), BackupView.Kind(k)))];
        }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            if (await targets.FindAsync(id, Ct) is not { } target)
            {
                return NotFound();
            }

            Show(target);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (Id is { } id && await targets.FindAsync(id, Ct) is null)
        {
            return NotFound();
        }

        if (await SaveAsync() is not { } saved)
        {
            return Page();
        }

        Flash(Text.T(Id is null ? "backup.Targets.Created" : "backup.Targets.Saved", saved.Name));
        return LocalRedirect("/Settings/Backup/Targets");
    }

    /// <summary>Saves the form and tries the target; the answer stands above the form.</summary>
    public async Task<IActionResult> OnPostCheckAsync()
    {
        if (Id is { } id && await targets.FindAsync(id, Ct) is null)
        {
            return NotFound();
        }

        if (await SaveAsync() is not { } saved)
        {
            return Page();
        }

        Check = await targets.CheckAsync(saved.Id, Ct);
        Id = saved.Id;
        Show(saved);
        ModelState.Clear();
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await targets.DeleteAsync(id, Ct);
        }
        catch (BizException ex)
        {
            FlashError(BackupView.Message(ex));
            return LocalRedirect("/Settings/Backup/Targets/Edit?id=" + id);
        }

        Flash(Text.T("backup.Targets.Deleted"));
        return LocalRedirect("/Settings/Backup/Targets");
    }

    private async Task<BackupTargetDto?> SaveAsync()
    {
        var stored = Id is { } existing ? await targets.FindAsync(existing, Ct) : null;
        var input = new BackupTargetInput
        {
            Name = Name,
            Kind = Enum.TryParse<BackupTargetKind>(Kind, out var kind) ? kind : (BackupTargetKind)(-1),
            Path = Path,
            Host = Host,
            Share = Share,
            Domain = Domain,
            UserName = UserName,
            Password = Password,
            Port = stored?.Port ?? SmbShare.SmbPort,
        };
        try
        {
            return await targets.SaveAsync(Id, input, Revision, Ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, BackupView.Message(ex));
            Target = stored;
            Password = null;
            return null;
        }
    }

    private void Show(BackupTargetDto target)
    {
        Target = target;
        (Name, Kind, Path, Host, Share, Domain, UserName, Revision, Password) =
            (target.Name, target.Kind.ToString(), target.Path, target.Host, target.Share, target.Domain, target.UserName, target.Revision, null);
    }
}
