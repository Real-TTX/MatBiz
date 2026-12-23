using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages;

/// <summary>
/// The tab "Offene Posten" of a contact (<c>/payments/Contact?id=</c>, K-13): what it owes, what the company owes it, money of it that belongs to no invoice yet,
/// and its dunning block. 404 for a contact the one who acts does not see.
/// </summary>
[RequireRight(PaymentsModule.Read)]
public sealed class ContactModel(OpenItemService items, PaymentService payments, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 50;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The open items.</summary>
    public PageResult<OpenItemDto> Items { get; private set; } = null!;

    /// <summary>Payments with something left.</summary>
    public IReadOnlyList<PaymentDto> Rests { get; private set; } = [];

    /// <summary>What is open, per currency.</summary>
    public OpenItemSummaryDto Summary { get; private set; } = null!;

    /// <summary>The block of the contact; null for none.</summary>
    public DunningBlockDto? Block { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!items.MayRead)
        {
            return Forbidden();
        }

        if (await RecordView.HeadAsync(links, contributions, new RecordRef(PaymentTabs.ContactType, Id), PaymentTabs.Contact, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        var contact = new Dictionary<string, string>(StringComparer.Ordinal) { [DocumentLists.ContactFilter] = Id.ToString("D") };
        Items = await items.ListAsync(new ListRequest { PageSize = Rows, Filters = contact }, ct);
        Rests = (await payments.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(contact, StringComparer.Ordinal) { [PaymentList.RestFilter] = PaymentList.Unallocated } }, ct)).Items;
        Summary = await items.SummaryAsync(Id, ct);
        Block = await items.ContactBlockAsync(Id, ct);
        return Page();
    }
}
