using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Items.Pages.Categories;

/// <summary>A category as a page of its own: new, change, delete (its items stay, without a category).</summary>
[RequireRight(ItemsModule.Write)]
public sealed class EditModel(CategoryService categories, ItemService items) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Shown { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? ParentId { get; set; }

    [BindProperty]
    public int SortOrder { get; set; }

    public IReadOnlyList<Choice> Parents { get; private set; } = [];

    public bool CanDelete => Id is not null && items.CanDelete;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is { } id)
        {
            if (await categories.GetAsync(id, ct) is not { } category)
            {
                return NotFound();
            }

            (Revision, Shown, Name, Description, ParentId, SortOrder) =
                (category.Revision, category.Name, category.Name, category.Description, category.ParentId?.ToString("D"), category.SortOrder);
        }

        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await categories.SaveAsync(new CategoryInput(Id, Name, Description, Guid.TryParse(ParentId, out var parent) ? parent : null, SortOrder), Revision, ct: ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(ct);
            return Page();
        }

        Flash(Text.T(Id is null ? "items.Categories.Created" : "items.Categories.Saved"));
        return Redirect("/items/Categories");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await categories.DeleteAsync(id, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(ct);
            return Page();
        }

        Flash(Text.T("items.Categories.Deleted"));
        return Redirect("/items/Categories");
    }

    /// <summary>The categories it can stand below: not itself and none below it.</summary>
    private async Task LoadAsync(CancellationToken ct)
    {
        var tree = await categories.TreeAsync(ct);
        var below = new HashSet<Guid>();
        if (Id is { } id)
        {
            below.Add(id);
            foreach (var category in tree)
            {
                if (category.ParentId is { } parent && below.Contains(parent))
                {
                    below.Add(category.Id);
                }
            }
        }

        Parents = [new Choice(string.Empty, Text.T("items.Categories.Root")), .. tree.Where(c => !below.Contains(c.Id)).Select(c => new Choice(c.Id.ToString("D"), new string('\u00a0', c.Depth * 2) + c.Name))];
    }
}
