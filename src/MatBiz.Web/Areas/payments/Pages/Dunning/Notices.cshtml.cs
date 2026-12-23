using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Dunning;

/// <summary>Every dunning letter (<c>/payments/Dunning/Notices</c>), the newest first, with where its mail stands.</summary>
[RequireRight(PaymentsModule.Read)]
public sealed class NoticesModel(DunningService dunning, SavedViewService views, IContactReader contacts, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>What the page draws: views, toolbar, rows, pager.</summary>
    public ListPage<DunningNoticeDto> List { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!dunning.MayRead)
        {
            return Forbidden();
        }

        var definition = dunning.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        definition = await ContactNames.OfferAsync(definition, state, contacts, May(ContactNames.Read), dunning.ListDefinition, ct);
        List = ListViews.Page(definition, state, await dunning.NoticesAsync(state.Request, ct), PaymentsModule.NoticePages);
        return Page();
    }
}
