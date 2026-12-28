using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Pricelists;
using MatBiz.Pricelists.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pricelists.Pages;

/// <summary>The tab "Kreditlimit" of a contact (<c>/pricelists/ContactCredit?id=</c>, K-13).</summary>
[RequireRight(PricelistRights.Credit)]
public sealed class ContactCreditModel(CreditService credits, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PricelistsPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the contact with its tabs; null for whoever may see credits but no contacts.</summary>
    public RecordHeadModel? Head { get; private set; }

    public CreditStateDto Credit { get; private set; } = null!;

    public string PageLanguage => Language;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await credits.FindAsync(Id, ct) is not { } credit)
        {
            return NotFound();
        }

        Credit = credit;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(PricelistsModule.ContactType, Id), PricelistTabs.ContactCredit, ct);
        return Page();
    }
}
