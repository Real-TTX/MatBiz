using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Lists;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>
/// The contacts as a list (K-12): the menu's "Kunden" (<c>?role=customer</c>) and "Lieferanten" (<c>?role=supplier</c>) are this list with its
/// filter; search, filters for role, kind, status and group, saved views. <c>?handler=Pick&amp;kind=person&amp;q=</c> answers the pickers of the
/// forms (MatUi FORM-25).
/// </summary>
[RequireRight(ContactsModule.Read)]
public sealed class IndexModel(ContactService contacts, SavedViewService views) : PageModel
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<ContactListItem> List { get; private set; } = null!;

    /// <summary>The role the list is filtered by (<c>customer</c>, <c>supplier</c>, <c>lead</c>); null for every contact.</summary>
    public string? Role { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        var definition = await contacts.ListDefinitionAsync(ct);
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        var result = await contacts.ListAsync(state.Request, ct);
        Role = state.Request.Filters.GetValueOrDefault("role");
        List = ListViews.Page(definition, state, result, "/contacts");
    }

    /// <summary>The contacts a picker offers: active ones and prospects of <paramref name="kind"/> (<c>company</c>, <c>person</c>) whose name, number, e-mail or city contains <paramref name="q"/>.</summary>
    public async Task<IActionResult> OnGetPickAsync(string? kind, string? q, CancellationToken ct)
    {
        ContactKind? only = kind switch
        {
            "company" => ContactKind.Company,
            "person" => ContactKind.Person,
            _ => null,
        };
        var hits = await contacts.PickAsync(q, only, 20, ct);
        return new JsonResult(new
        {
            items = hits.Select(h => new { value = h.Id.ToString("D"), name = h.Name, description = string.IsNullOrEmpty(h.City) ? h.Number : h.Number + " \u00b7 " + h.City }),
            more = false,
        });
    }
}
