using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Todos;

/// <summary>
/// A point of "Zu erledigen" (<c>/Todos/Edit</c>, K-17): an own point is written here (title, due date, note, assignee) and deleted; a
/// module's point is shown with its button and can be ticked off or opened again on the list. Without a company 404.
/// </summary>
public sealed class EditModel(IBizHost host, ITodos todos, IPeopleReader people) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    /// <summary>The due date as the date field posts it (<c>yyyy-MM-dd</c>).</summary>
    [BindProperty]
    public string? DueDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>The person's key, empty for nobody.</summary>
    [BindProperty]
    public string? Assignee { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The point as it is stored; null for a new one.</summary>
    public TodoDto? Todo { get; private set; }

    /// <summary>The members of the company to give the point to, "nobody" first.</summary>
    public IReadOnlyList<Choice> Members { get; private set; } = [];

    /// <summary>Whether the form edits (new or own point); a module's point is only shown.</summary>
    public bool Editable => Todo is null || Todo.IsOwn;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        if (Id is { } id)
        {
            if (await todos.GetAsync(id, ct) is not { } todo)
            {
                return NotFound();
            }

            Show(todo);
        }

        await PrepareAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        DateOnly? due = null;
        if (!string.IsNullOrWhiteSpace(DueDate))
        {
            if (!DateOnly.TryParseExact(DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                AddError(nameof(DueDate), Text.T("todos.Error.DateInvalid"));
                return await AgainAsync(ct);
            }

            due = parsed;
        }

        long? assignee = long.TryParse(Assignee, NumberStyles.Integer, CultureInfo.InvariantCulture, out var person) ? person : null;
        var input = new TodoInput(Title, due, Note, assignee);
        try
        {
            if (Id is { } id)
            {
                await todos.UpdateAsync(id, input, Revision, ct);
            }
            else
            {
                await todos.CreateAsync(input, ct);
            }
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            return await AgainAsync(ct);
        }

        Flash(Text.T("todos.Saved"));
        return Redirect(TodoPages.Href);
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await todos.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex)
        {
            AddError(string.Empty, Text.T(ex.TextKey, [.. ex.Args]));
            return await AgainAsync(ct);
        }

        Flash(Text.T("todos.Deleted"));
        return Redirect(TodoPages.Href);
    }

    private async Task<IActionResult> AgainAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            Todo = await todos.GetAsync(id, ct);
            if (Todo is null)
            {
                return NotFound();
            }
        }

        await PrepareAsync(ct);
        return Page();
    }

    private void Show(TodoDto todo)
    {
        Todo = todo;
        Title = todo.Title;
        DueDate = todo.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Note = todo.Note;
        Assignee = todo.AssigneePersonId?.ToString(CultureInfo.InvariantCulture);
        Revision = todo.Revision;
    }

    private static string? FieldOf(string? field) => field switch
    {
        nameof(TodoInput.AssigneePersonId) => nameof(Assignee),
        nameof(TodoInput.DueDate) => nameof(DueDate),
        _ => field,
    };

    private async Task PrepareAsync(CancellationToken ct)
    {
        var members = await people.MembersAsync(ct);
        Members = [new Choice(string.Empty, Text.T("todos.Field.Nobody")), .. members.Select(m => new Choice(m.PersonId.ToString(CultureInfo.InvariantCulture), m.Name))];
    }
}
