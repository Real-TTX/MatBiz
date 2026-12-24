using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Purchasing;
using MatBiz.Purchasing.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Purchasing.Pages;

/// <summary>The tab "Eingangsrechnungen" of a supplier (<c>/purchasing/SupplierInvoices?id=</c>, W-04): what is open and its newest invoices. 404 for a contact that is no supplier.</summary>
[RequireRight(PurchasingRights.InvoicesRead)]
public sealed class SupplierInvoicesModel(
    IncomingInvoiceService invoices, PayablesService payables, IContactReader contacts, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PurchasingPage(host)
{
    /// <summary>How many invoices the tab shows.</summary>
    public const int Rows = 10;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The head of the contact with its tabs; null for whoever may read invoices but no contacts.</summary>
    public RecordHeadModel? Head { get; private set; }

    public ContactRef Contact { get; private set; } = null!;

    /// <summary>What is open, per currency.</summary>
    public IReadOnlyList<PayableSumDto> Open { get; private set; } = [];

    /// <summary>The newest invoices and credit notes.</summary>
    public IReadOnlyList<PurchaseInvoiceListItem> Invoices { get; private set; } = [];

    /// <summary>How many there are.</summary>
    public int Count { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contacts.FindAsync(Id, ct) is not { IsSupplier: true } contact)
        {
            return NotFound();
        }

        Contact = contact;
        Head = await RecordView.HeadAsync(links, contributions, new RecordRef(PurchasingModule.ContactType, Id), PurchasingTabs.SupplierInvoices, ct);
        var page = await invoices.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [DocumentLists.ContactFilter] = Id.ToString("D") } }, ct);
        (Invoices, Count) = (page.Items, page.Matching);
        Open =
        [
            .. (await payables.OpenAsync(supplier: Id, ct: ct)).GroupBy(i => i.Currency)
                .Select(g => new PayableSumDto(g.Key, g.Sum(i => i.Open), 0m, g.Where(i => i.Overdue).Sum(i => i.Open))),
        ];
        return Page();
    }
}
