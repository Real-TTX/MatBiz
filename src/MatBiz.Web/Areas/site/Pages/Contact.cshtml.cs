using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages;

/// <summary>The tab "Baustellen" of a contact (<c>/site/Contact?id=</c>, K-13). 404 for a contact the one who acts does not see.</summary>
[RequireRight(SiteModule.Read)]
public sealed class ContactModel(SiteService sites, IRecordLinks links, IRecordContributions contributions, IBizHost host) : SitePageModel(host)
{
    /// <summary>The kind of record of a contact.</summary>
    public const string ContactType = "contacts.contact";

    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public PageResult<SiteDto> Sites { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(ContactType, Id), SiteModule.ContactTab, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Sites = await sites.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [SiteList.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
