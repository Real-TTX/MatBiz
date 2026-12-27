using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Service;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Service.Pages.Orders;

/// <summary>The tab "Serviceaufträge" of a contact (<c>/service/Orders/Contact?id=</c>, K-13). 404 for a contact the one who acts does not see.</summary>
[RequireRight(ServiceModule.Read)]
public sealed class ContactModel(ServiceOrderService orders, IRecordLinks links, IRecordContributions contributions, IBizHost host) : ServicePageModel(host)
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public PageResult<ServiceOrderDto> Orders { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(ServiceTabs.ContactType, Id), ServiceTabs.ContactOrders, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Orders = await orders.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [OrderList.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
