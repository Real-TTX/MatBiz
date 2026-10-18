using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TaskStatus = MatBiz.Modules.Tasks.Data.TaskStatus;

namespace MatBiz.Modules.Tasks.Pages;

/// <summary>
/// The tasks of the tenant: by default the unfinished ones, the most urgent first (overdue, due soon, priority). Filters: who, status, priority,
/// overdue.
/// </summary>
[RequirePermission(TasksModule.Permissions.Read)]
public sealed class IndexModel(TaskService tasks, IPlatformContext platform, IUserDirectory users, IRecordLinks links, ICustomFields customFields, ILookups lookups) : PageModelBase
{
    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public TableModel Table { get; private set; } = null!;

    public bool CanWrite => platform.Has(TasksModule.Permissions.Write);

    public bool IsFirst { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        // Without any tool of the list: what is still to be done.
        if (Request.QueryString.Value is null or "")
        {
            return Redirect("/tasks?stand=offen");
        }

        Head("Aufgaben", platform.TenantName, ("Workflow", null), ("Aufgaben", null));
        var today = tasks.Today;
        var result = await ListBuilder.RunAsync(tasks.Query(), Request,
            await Spec(today).WithCustomFieldsAsync(TasksModule.Records.Task, t => t.CustomValues, customFields, lookups, HttpContext.RequestAborted), HttpContext.RequestAborted);
        Toolbar = result.Toolbar;
        Pager = result.Pager;
        IsFirst = result.Toolbar.Total == 0;
        var names = await users.NamesAsync(result.Items.Select(t => t.AssigneeUserId).OfType<long>(), HttpContext.RequestAborted);
        Table = TableModel.Of("task-table", "Aufgaben", result.Items,
        [
            (new TableColumn("Aufgabe"), t => Ui.NameWithSub(t.Title, $"/tasks/Details?id={t.Id}", t.ReferenceType is null ? "" : References.Describe(links, t.ReferenceType, t.ReferenceId, t.ReferenceLabel))),
            (new TableColumn("Fällig"), t => Due(t, today)),
            (new TableColumn("Priorität", HideOnPhone: true), t => t.Priority == TaskPriority.Normal ? Ui.Text("Normal") : Ui.Pill(Labels.Of(t.Priority), Labels.Tone(t.Priority))),
            (new TableColumn("Zuständig", HideOnPhone: true), t => Ui.Person(t.AssigneeUserId is { } a ? names.GetValueOrDefault(a) : null)),
            (new TableColumn("Status"), t => Ui.Pill(Labels.Of(t.Status), Labels.Tone(t.Status))),
        ],
        t => CanWrite
            ? [new RowAction("eye", "Öffnen", $"/tasks/Details?id={t.Id}"), new RowAction("edit", "Bearbeiten", $"/tasks/Edit?id={t.Id}")]
            : [new RowAction("eye", "Öffnen", $"/tasks/Details?id={t.Id}")]);
        Table = Table with { EmptyIcon = "check-square" };
        return Page();
    }

    private static IHtmlContent Due(TaskItem t, DateOnly today)
    {
        if (t.DueDate is null)
        {
            return Ui.None;
        }

        var text = Fmt.Due(t.DueDate, today);
        return TaskService.IsOverdue(t, today) ? Ui.Pill(text, "error") : t.DueDate == today && !TaskService.IsFinished(t.Status) ? Ui.Pill(text, "warn") : Ui.Text(text);
    }

    private ListSpec<TaskItem> Spec(DateOnly today)
    {
        var me = platform.UserId;
        return new ListSpec<TaskItem>
        {
            Id = "tasks",
            Action = "/tasks",
            Label = "Aufgaben",
            Noun = "Aufgaben",
            SearchPlaceholder = "Titel oder Bezug …",
            Search = (q, text) =>
            {
                var like = SqlLike.Contains(text);
                return q.Where(t => EF.Functions.ILike(t.Title, like) || (t.ReferenceLabel != null && EF.Functions.ILike(t.ReferenceLabel, like)));
            },
            Filters =
            [
                new FilterSpec<TaskItem>("wer", "Zuständig", [new("ich", "Ich"), new("niemand", "Niemand")],
                    (q, v) => v == "ich" ? q.Where(t => t.AssigneeUserId == me) : q.Where(t => t.AssigneeUserId == null)),
                new FilterSpec<TaskItem>("stand", "Stand", [new("offen", "Nicht erledigt"), new("ueberfaellig", "Überfällig"), new("erledigt", "Erledigt oder abgebrochen")],
                    (q, v) => v switch
                    {
                        "ueberfaellig" => q.Where(t => t.Status != TaskStatus.Done && t.Status != TaskStatus.Cancelled && t.DueDate < today),
                        "erledigt" => q.Where(t => t.Status == TaskStatus.Done || t.Status == TaskStatus.Cancelled),
                        _ => q.Where(t => t.Status != TaskStatus.Done && t.Status != TaskStatus.Cancelled),
                    }),
                new FilterSpec<TaskItem>("status", "Status", ListBuilder.EnumOptions<TaskStatus>(Labels.Of), (q, v) => q.Where(t => t.Status == Enum.Parse<TaskStatus>(v))),
                new FilterSpec<TaskItem>("prio", "Priorität", ListBuilder.EnumOptions<TaskPriority>(Labels.Of), (q, v) => q.Where(t => t.Priority == Enum.Parse<TaskPriority>(v))),
            ],
            Sorts = new Dictionary<string, (string, Func<IQueryable<TaskItem>, bool, IOrderedQueryable<TaskItem>>)>
            {
                ["due"] = ("Fälligkeit", (q, d) => d
                    ? q.OrderBy(t => t.DueDate == null).ThenByDescending(t => t.DueDate).ThenByDescending(t => t.Priority)
                    : q.OrderBy(t => t.DueDate == null).ThenBy(t => t.DueDate).ThenByDescending(t => t.Priority)),
                ["prio"] = ("Priorität", (q, d) => d ? q.OrderBy(t => t.Priority).ThenBy(t => t.DueDate) : q.OrderByDescending(t => t.Priority).ThenBy(t => t.DueDate)),
                ["created"] = ("Angelegt", (q, d) => d ? q.OrderBy(t => t.CreateDate) : q.OrderByDescending(t => t.CreateDate)),
            },
            DefaultSort = "due",
        };
    }
}
