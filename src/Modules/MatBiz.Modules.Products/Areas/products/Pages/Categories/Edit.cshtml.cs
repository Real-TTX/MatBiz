using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Products.Pages.Categories;

/// <summary>Creates, changes and deletes a category; deleting keeps its articles, without a category.</summary>
[RequirePermission(ProductsModule.Permissions.Write)]
public sealed class EditModel(ProductService products, IPlatformContext platform) : PageModelBase
{
    public sealed class InputModel
    {
        [Display(Name = "Name")]
        public string Name { get; set; } = "";

        [Display(Name = "Beschreibung")]
        public string? Description { get; set; }

        [Display(Name = "Reihenfolge")]
        public int SortOrder { get; set; }

        [Display(Name = "Übergeordnete Kategorie")]
        public long? ParentId { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public bool CanDelete => platform.Has(ProductsModule.Permissions.Delete);

    public string? ImageKey { get; private set; }

    public string? ImageError { get; private set; }

    /// <summary>The categories this one may be put below: not itself, not one of its own subcategories.</summary>
    public List<SelectListItem> Parents { get; private set; } = [];

    public override async Task OnPageHandlerExecutionAsync(Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutingContext context,
        Microsoft.AspNetCore.Mvc.Filters.PageHandlerExecutionDelegate next)
    {
        var tree = ProductService.Tree(await products.CategoriesAsync(HttpContext.RequestAborted));
        var below = new HashSet<long>();
        if (Id is { } self)
        {
            below.Add(self);
            var depth = -1;
            foreach (var (c, d) in tree)
            {
                if (c.Id == self)
                {
                    depth = d;
                }
                else if (depth >= 0 && d > depth)
                {
                    below.Add(c.Id);
                }
                else if (depth >= 0)
                {
                    depth = -1;
                }
            }
        }

        Parents = [.. tree.Where(t => !below.Contains(t.Category.Id))
            .Select(t => new SelectListItem(string.Concat(Enumerable.Repeat("– ", t.Depth)) + t.Category.Name, t.Category.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))];
        await next();
    }

    public async Task<IActionResult> OnPostImageAsync(IFormFile? image)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        if (image is null || image.Length == 0)
        {
            ImageError = "Bitte wähle ein Bild aus.";
        }
        else
        {
            await using var content = image.OpenReadStream();
            ImageError = await products.SetCategoryImageAsync(id, content, HttpContext.RequestAborted);
        }

        if (ImageError is null)
        {
            Flash("Das Bild ist gespeichert.");
            return Redirect($"/products/Categories/Edit?id={id}");
        }

        return await OnGetAsync();
    }

    public async Task<IActionResult> OnPostRemoveImageAsync()
    {
        if (Id is { } id)
        {
            await products.SetCategoryImageAsync(id, null, HttpContext.RequestAborted);
        }

        return Redirect($"/products/Categories/Edit?id={Id}");
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            var category = await products.FindCategoryAsync(id, HttpContext.RequestAborted);
            if (category is null)
            {
                return NotFound();
            }

            Input = new InputModel { Name = category.Name, Description = category.Description, SortOrder = category.SortOrder, ParentId = category.ParentId };
            ImageKey = category.ImageKey;
        }

        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await products.SaveCategoryAsync(Id, new CategoryInput(Input.Name, Input.Description, Input.SortOrder, Input.ParentId), HttpContext.RequestAborted);
        if (!result.Succeeded)
        {
            foreach (var (field, message) in result.Errors)
            {
                ModelState.AddModelError(field.Length == 0 ? string.Empty : "Input." + field, message);
            }

            Prepare();
            return Page();
        }

        Flash($"{result.Value!.Name} ist gespeichert.");
        return Redirect("/products/Categories");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanDelete)
        {
            return Forbid();
        }

        if (Id is { } id && await products.DeleteCategoryAsync(id, HttpContext.RequestAborted))
        {
            Flash("Die Kategorie ist gelöscht.");
        }

        return Redirect("/products/Categories");
    }

    private void Prepare()
    {
        var title = Id is null ? "Neue Kategorie" : Input.Name;
        Head(title, null, ("Artikel & Lager", null), ("Kategorien", "/products/Categories"), (title, null));
    }
}
