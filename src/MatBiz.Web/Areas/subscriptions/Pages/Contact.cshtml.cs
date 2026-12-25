using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Subscriptions;
using MatBiz.Subscriptions.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Subscriptions.Pages;

/// <summary>The tab "Abos" of a contact (<c>/subscriptions/Contact?id=</c>, K-13). 404 for a contact the one who acts does not see.</summary>
[RequireRight(SubscriptionsModule.Read)]
public sealed class ContactModel(SubscriptionService subscriptions, IRecordLinks links, IRecordContributions contributions, IBizHost host) : SubscriptionPageModel(host)
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public PageResult<SubscriptionDto> Items { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(SubscriptionTabs.ContactType, Id), SubscriptionTabs.Contact, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Items = await subscriptions.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [SubscriptionList.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
