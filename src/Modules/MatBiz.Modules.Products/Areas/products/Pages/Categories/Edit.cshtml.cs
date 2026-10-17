using System.ComponentModel.DataAnnotations;
using MatBiz.Modules.Products.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;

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
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new();

    public bool CanDelete => platform.Has(ProductsModule.Permissions.Delete);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            var category = await products.FindCategoryAsync(id, HttpContext.RequestAborted);
            if (category is null)
            {
                return NotFound();
            }

            Input = new InputModel { Name = category.Name, Description = category.Description, SortOrder = category.SortOrder };
        }

        Prepare();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await products.SaveCategoryAsync(Id, new CategoryInput(Input.Name, Input.Description, Input.SortOrder), HttpContext.RequestAborted);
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
