using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>Adds a confirmed order to a site (<c>/site/Order?id=</c>); after the first one it is a change order.</summary>
[RequireRight(SiteModule.Write)]
public sealed class OrderModel(SiteService sites, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public Guid? OrderId { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    public SiteDto Site { get; private set; } = null!;

    /// <summary>The order that is chosen.</summary>
    public IReadOnlyList<Choice> Orders { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(() => ShowAsync(true, ct), BackTo(SiteView.Details(Id, SiteView.OrdersTab)));

    /// <summary>The orders the picker offers.</summary>
    public Task<IActionResult> OnGetOrdersAsync(string? q, CancellationToken ct) => TryAsync(
        async () => new JsonResult(new { items = (await sites.OrderChoicesAsync(Id, q, ct)).Select(o => new { value = o.Id.ToString("D"), name = Named(o), description = o.Subject }), more = false }),
        _ => Task.FromResult<IActionResult>(NotFound()));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (OrderId is not { } order)
            {
                AddError(nameof(OrderId), Text.T("site.Error.OrderRequired"));
                return await ShowAsync(false, ct);
            }

            Flash(Text.T("site.Flash.OrderAdded", (await sites.AddOrderAsync(Id, order, Revision, ct)).Number));
            return Redirect(SiteView.Details(Id, SiteView.OrdersTab));
        },
        ex =>
        {
            AddError(ex.Field, Said(ex));
            return ShowAsync(false, ct);
        });

    private static string Named(DocumentListItem order) => string.Join(" \u00b7 ", new[] { order.Number, order.ContactName }.Where(p => !string.IsNullOrEmpty(p)));

    private async Task<IActionResult> ShowAsync(bool fresh, CancellationToken ct)
    {
        if (await sites.FindAsync(Id, ct) is not { } site)
        {
            return NotFound();
        }

        Site = site;
        Revision = fresh ? site.Revision : Revision;
        var chosen = OrderId is { } order ? (await sites.OrderChoicesAsync(Id, null, ct)).FirstOrDefault(o => o.Id == order) : null;
        Orders = OrderId is { } id ? [new Choice(id.ToString("D"), chosen is null ? Text.T("site.Filter.Unknown") : Named(chosen))] : [];
        return Page();
    }
}
