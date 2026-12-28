using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>The tab "Mietverträge" of a contact (<c>/rental/Contracts/Contact?id=</c>, K-13). 404 for a contact the one who acts does not see.</summary>
[RequireRight(RentalModule.Read)]
public sealed class ContactModel(RentalContractService contracts, IRecordLinks links, IRecordContributions contributions, IBizHost host) : RentalPageModel(host)
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    public PageResult<RentalContractDto> Contracts { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(RentalTabs.ContactType, Id), RentalTabs.Contact, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Contracts = await contracts.ListAsync(new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [ContractList.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
