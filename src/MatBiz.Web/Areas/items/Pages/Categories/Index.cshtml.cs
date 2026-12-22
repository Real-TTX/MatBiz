using MatBiz.Contracts.Items;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Items.Pages.Categories;

/// <summary>The categories of items as a list in the order of the tree.</summary>
[RequireRight(ItemsModule.Read)]
public sealed class IndexModel(CategoryService categories, ItemService items) : PageModel
{
    public IReadOnlyList<CategoryDto> Tree { get; private set; } = [];

    public bool CanWrite => items.CanWrite;

    public async Task OnGetAsync(CancellationToken ct) => Tree = await categories.TreeAsync(ct);
}
