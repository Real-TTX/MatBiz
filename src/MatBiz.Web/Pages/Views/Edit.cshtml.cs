using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Lists;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Views;

/// <summary>
/// A saved view (<c>/Views/Edit</c>, K-12): name, default view, the columns with their order (<c>data-reorder</c>). New with
/// <c>?list=&lt;id&gt;</c> and the state of the list in the address ("Ansicht speichern"); <c>?id=</c> changes one (with a state in the address the
/// view takes it over). Search, filters and sort travel as hidden fields; saving opens the list with the view.
/// </summary>
public sealed class EditModel(SavedViewService views, ListCatalog lists) : UiPageModel
{
    /// <summary>The view; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The list of a new view.</summary>
    [BindProperty(SupportsGet = true, Name = "list")]
    public string? ListId { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public bool IsDefault { get; set; }

    /// <summary>The chosen columns in their order (the order of the checks in the form).</summary>
    [BindProperty]
    public List<string> Columns { get; set; } = [];

    /// <summary>Search, filters and sort as names of the address.</summary>
    [BindProperty]
    public Dictionary<string, string> Query { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The name the view had when the form was shown (the heading); null for a new one.</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>What the list was about when it was left (<see cref="ListViews.AboutKey"/>): no part of the view, but saving and going back lead there.</summary>
    [BindProperty(SupportsGet = true)]
    public string? About { get; set; }

    /// <summary>Back to the list as it was.</summary>
    public string BackHref => ListViews.About(List.Href, About);

    /// <summary>The list of the view.</summary>
    public ListLink List { get; private set; } = null!;

    /// <summary>Every column of the list in the order of the form: the chosen ones first, in their order.</summary>
    public IReadOnlyList<(ColumnDefinitionDto Column, bool Chosen)> ColumnChoices { get; private set; } = [];

    /// <summary>What the view keeps besides the columns, as text: search, each filter, the sort.</summary>
    public IReadOnlyList<(string Label, string Value)> Keeps { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        IReadOnlyList<string>? columns = null;
        if (Id is { } id)
        {
            if (await views.GetAsync(id, ct) is not { } view)
            {
                return NotFound();
            }

            (ListId, Name, IsDefault, Shown, Query) = (view.ListId, view.Name, view.IsDefault, view.Name, new Dictionary<string, string>(view.Query, StringComparer.Ordinal));
            columns = view.Columns;
        }

        if (await lists.FindAsync(ListId, ct) is not { } list)
        {
            return NotFound();
        }

        List = list;
        var address = ListAddress.Read(Request.Query.ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal), list.Definition);
        if (Id is null || Request.Query.Keys.Any(k => k == ListAddress.Search || k == ListAddress.Sort || k == ListAddress.Columns || list.Definition.Filter(k) is not null))
        {
            Query = new Dictionary<string, string>(ListAddress.Query(address), StringComparer.Ordinal);
            columns = address.Columns ?? (Id is null ? null : columns);
        }

        Columns = [.. ListAddress.ColumnsOf(new ListRequest { Columns = columns }, list.Definition)];
        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        SavedViewDto saved;
        try
        {
            saved = await views.SaveAsync(new SavedViewInput(Id, List.Definition.Id, Name ?? string.Empty, Query, Columns, IsDefault), ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            Prepare();
            return Page();
        }

        Flash(Text.T(Id is null ? "lists.Views.Created" : "lists.Views.Saved", saved.Name));
        return Redirect(ListViews.About(IndexModel.Open(List, saved), About));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await views.DeleteAsync(id, ct);
        }
        catch (BizException ex)
        {
            if (await LoadAsync(ct) is { } refused)
            {
                return refused;
            }

            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            Prepare();
            return Page();
        }

        Flash(Text.T("lists.Views.Deleted"));
        return Redirect("/Views");
    }

    // the list of the posted view (a stored one keeps its list)
    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            if (await views.GetAsync(id, ct) is not { } view)
            {
                return NotFound();
            }

            ListId = view.ListId;
        }

        if (await lists.FindAsync(ListId, ct) is not { } list)
        {
            return NotFound();
        }

        List = list;
        return null;
    }

    private void Prepare()
    {
        var definition = List.Definition;
        var chosen = ListAddress.KnownColumns(Columns, definition) ?? definition.DefaultColumns;
        ColumnChoices = [.. chosen.Select(k => (definition.Columns.First(c => c.Key == k), true))
            .Concat(definition.Columns.Where(c => !chosen.Contains(c.Key)).Select(c => (c, false)))];

        var request = ListAddress.Read(Query.ToDictionary(p => p.Key, p => (string?)p.Value, StringComparer.Ordinal), definition);
        var keeps = new List<(string, string)>();
        if (!string.IsNullOrEmpty(request.Search))
        {
            keeps.Add((Text.T("lists.Views.Keeps.Search"), request.Search));
        }

        foreach (var filter in definition.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value))
            {
                keeps.Add((filter.Label, filter.Options.FirstOrDefault(o => o.Value == value)?.Label ?? value));
            }
        }

        if (definition.Sorts.FirstOrDefault(s => s.Name == ListAddress.SortOf(request, definition)) is { } sort)
        {
            var direction = Text.T(ListAddress.DescendingOf(request, definition) ? "lists.Views.Keeps.Descending" : "lists.Views.Keeps.Ascending");
            keeps.Add((Text.T("lists.Views.Keeps.Sort"), Text.T("lists.Views.Keeps.SortValue", sort.Label, direction)));
        }

        Keeps = keeps;
    }
}
