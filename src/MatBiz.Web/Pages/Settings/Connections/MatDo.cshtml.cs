using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Tasks;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Tasks;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The page "MatDo" (<c>/Settings/Connections/MatDo</c>, C-08): an address, then a code that is confirmed in MatDo; afterwards the account, the project, the switch, checking and
/// ending. It belongs to the company, so the right <see cref="KernelRights.ConnectionsManage"/> is enough. Opening it asks nobody outside, except for the list of the
/// projects while somebody has to choose one.
/// </summary>
[RequireRight(KernelRights.ConnectionsManage)]
public sealed class MatDoModel(IBizHost host, TaskBoardService tasks, IKernelSettings settings) : SettingsPageModel(host)
{
    /// <summary>The choice "a new project" in the list.</summary>
    public const string NewProject = "new";

    [BindProperty]
    public string? Server { get; set; }

    [BindProperty]
    public string? ProjectId { get; set; }

    [BindProperty]
    public string? ProjectName { get; set; }

    [BindProperty]
    public bool Push { get; set; }

    /// <summary>Opens the choice of the project (<c>?project=1</c>).</summary>
    [BindProperty(SupportsGet = true, Name = "project")]
    public bool Choose { get; set; }

    public TaskBoardStatusDto Status { get; private set; } = new(TaskBoardState.NotConnected, null);

    /// <summary>The projects to choose from; null while there is nothing to choose or MatDo does not answer.</summary>
    public IReadOnlyList<Choice>? Projects { get; private set; }

    /// <summary>A sentence about what the person has just pressed ("not confirmed yet"); null for none.</summary>
    public string? Notice { get; private set; }

    /// <summary>Whether MatBiz knows its own address: without it a task has no way back.</summary>
    public bool HasLinks => KernelSettings.PublicUrlOf(settings) is not null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        await LoadAsync(ct);
        return Page();
    }

    /// <summary>Where the sign-in stands, for the script that waits for the confirmation (<c>cloud-link.js</c>).</summary>
    public async Task<IActionResult> OnGetStateAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        var status = await tasks.StatusAsync(ct);
        return new JsonResult(new { state = status.State.ToString(), code = status.Code });
    }

    /// <summary>"Verbinden" and "Neu verbinden".</summary>
    public Task<IActionResult> OnPostConnectAsync(CancellationToken ct) => DoAsync(() => tasks.StartConnectAsync(Server, ct), null, ct);

    /// <summary>"Jetzt prüfen" while waiting.</summary>
    public async Task<IActionResult> OnPostPollAsync(CancellationToken ct)
    {
        var answer = await DoAsync(async () => Status = await tasks.PollAsync(ct), null, ct);
        if (answer is not RedirectResult || Status.State != TaskBoardState.Pending)
        {
            return answer;
        }

        Notice = Text.T("tasks.StillPending");
        return Page();
    }

    /// <summary>"Abbrechen" while waiting.</summary>
    public IActionResult OnPostCancel()
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        tasks.CancelConnect();
        return Redirect(TaskBoardService.Page);
    }

    /// <summary>"Prüfen": what went wrong is on the page afterwards.</summary>
    public Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => DoAsync(
        async () =>
        {
            if (await tasks.CheckAsync(ct) is null)
            {
                Flash(Text.T("tasks.CheckedOk"));
            }
        }, null, ct);

    /// <summary>The project the tasks go to: one of MatDo or a new one.</summary>
    public Task<IActionResult> OnPostProjectAsync(CancellationToken ct)
    {
        Choose = true;
        return DoAsync(() => ProjectId == NewProject ? tasks.CreateProjectAsync(ProjectName, ct) : tasks.SetProjectAsync(ProjectId, ct), "tasks.ProjectSaved", ct);
    }

    /// <summary>The switch for the tasks.</summary>
    public Task<IActionResult> OnPostPushAsync(CancellationToken ct) => DoAsync(() => tasks.SetPushAsync(Push, ct), Push ? "tasks.PushOn" : "tasks.PushOff", ct);

    /// <summary>"Trennen", after the question.</summary>
    public Task<IActionResult> OnPostDisconnectAsync(CancellationToken ct) => DoAsync(() => tasks.DisconnectAsync(ct), "tasks.Disconnected", ct);

    private async Task<IActionResult> DoAsync(Func<Task> work, string? done, CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        try
        {
            await work();
        }
        catch (BizException ex)
        {
            var (server, project, name) = (Server, ProjectId, ProjectName);
            await LoadAsync(ct);
            (Server, ProjectId, ProjectName) = (server ?? Server, project ?? ProjectId, name ?? ProjectName);

            // the field is on the page only while there is no connection; "Neu verbinden" has none, its problem stands above
            AddError(ex.Field switch
            {
                TaskSettings.Address when Status.State == TaskBoardState.NotConnected => nameof(Server),
                TaskSettings.ProjectId when Projects is not null => nameof(ProjectId),
                TaskSettings.Project when Projects is not null => nameof(ProjectName),
                _ => null,
            }, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        if (done is not null)
        {
            Flash(Text.T(done));
        }

        return Redirect(TaskBoardService.Page);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Status = await tasks.StatusAsync(ct);
        (Server, Push) = (Status.Address, Status.Push);
        if (Status.State != TaskBoardState.Connected || !(Status.NeedsProject || Choose))
        {
            return;
        }

        try
        {
            var projects = await tasks.ProjectsAsync(ct);
            Projects =
            [
                .. projects.Select(p => new Choice(p.Id, p.Team is null ? p.Name : Text.T("tasks.Project.OfTeam", p.Name, p.Team))),
                new(NewProject, Text.T("tasks.Project.New")),
            ];
            var usual = Status.Project ?? TaskSettings.DefaultProject;
            ProjectId = projects.FirstOrDefault(p => string.Equals(p.Name, usual, StringComparison.OrdinalIgnoreCase))?.Id ?? NewProject;
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
        }
    }
}
