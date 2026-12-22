using MatBiz.Contracts;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Todos;

/// <summary>
/// "Aufgaben" (<c>/Todos</c>, K-17): the points of "Zu erledigen" the person sees, filtered by open, done or all and by "meine", with
/// "Neu" for an own point; a point is ticked off or opened again here (<c>?handler=Close</c>, <c>?handler=Reopen</c>, also from the partial
/// <c>_TodoList</c> of "Heute"). Without a company 404.
/// </summary>
public sealed class IndexModel(IBizHost host, ITodos todos) : UiPageModel
{
    /// <summary>The point to tick off or open again.</summary>
    [BindProperty]
    public Guid? Id { get; set; }

    /// <summary>Where to go afterwards (a local address); the list when empty.</summary>
    [BindProperty]
    public string? ReturnUrl { get; set; }

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public IReadOnlyList<TodoDto> Items { get; private set; } = [];

    /// <summary>The state shown: <c>open</c>, <c>done</c> or <c>all</c>.</summary>
    public string State { get; private set; } = TodoPages.Open;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        var state = ListQuery.Choice(Request, "state", [TodoPages.Done, TodoPages.All]);
        var who = ListQuery.Choice(Request, "who", [TodoPages.Mine]);
        State = state ?? TodoPages.Open;
        var query = new TodoQuery(
            State switch { TodoPages.Done => TodoState.Done, TodoPages.All => null, _ => TodoState.Open },
            who == TodoPages.Mine,
            ListQuery.Page(Request));
        var page = await todos.ListAsync(query, ct);
        Items = page.Items;
        Toolbar = new ToolbarModel
        {
            Id = "todos",
            Action = TodoPages.Href,
            Label = Text.T("todos.Title"),
            Noun = Text.T("todos.Noun"),
            NounOne = Text.T("todos.NounOne"),
            Total = page.Total,
            Matching = page.Matching,
            Filters =
            [
                new FilterField("state", Text.T("todos.Filter.State"), [new FilterOption(TodoPages.Done, Text.T("todos.Filter.Done")), new FilterOption(TodoPages.All, Text.T("todos.Filter.All"))], state),
                new FilterField("who", Text.T("todos.Filter.Who"), [new FilterOption(TodoPages.Mine, Text.T("todos.Filter.Mine"))], who),
            ],
        };
        Pager = new PagerModel { Page = page.Page, PageSize = page.PageSize, Total = page.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public Task<IActionResult> OnPostCloseAsync(CancellationToken ct) => ChangeAsync(id => todos.CloseAsync(id, ct), "todos.Closed");

    public Task<IActionResult> OnPostReopenAsync(CancellationToken ct) => ChangeAsync(id => todos.ReopenAsync(id, ct), "todos.Reopened");

    private async Task<IActionResult> ChangeAsync(Func<Guid, Task<TodoDto>> change, string doneKey)
    {
        if (host.Actor.CompanyId is null || Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            var todo = await change(id);
            Flash(Text.T(doneKey, todo.Title));
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }

        return Redirect(TodoRules.IsLocalPath(ReturnUrl) ? ReturnUrl! : TodoPages.Href);
    }
}

/// <summary>What the pages of "Aufgaben" share.</summary>
public static class TodoPages
{
    /// <summary>The address of the list.</summary>
    public const string Href = "/Todos";

    /// <summary>The values of the filters.</summary>
    public const string Open = "open";

    /// <summary>Only done points.</summary>
    public const string Done = "done";

    /// <summary>Open and done points.</summary>
    public const string All = "all";

    /// <summary>Only the person's points.</summary>
    public const string Mine = "mine";

    /// <summary>The tone of a point's tile: its severity, plain when it is done.</summary>
    public static string Tone(TodoDto todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        if (todo.State == TodoState.Done)
        {
            return "ok";
        }

        return todo.Severity switch
        {
            TodoSeverity.Urgent => "error",
            TodoSeverity.Warn => "warn",
            _ => todo.IsDue ? "warn" : "accent",
        };
    }

    /// <summary>The second line of a point: the module's line, else the note of an own point.</summary>
    public static string? LineOf(TodoDto todo)
    {
        ArgumentNullException.ThrowIfNull(todo);
        return todo.Line ?? todo.Note?.Split('\n', 2)[0].Trim();
    }
}
