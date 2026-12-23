using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Areas.Invoicing.Pages;

/// <summary>
/// The tab "Rechnungen" of a contact (<c>/invoicing/Contact?id=</c>, K-13): its newest invoices and credit notes, with the way to all of them. 404 for a
/// contact the one who acts does not see.
/// </summary>
[RequireRight(InvoicingModule.Read)]
public sealed class ContactModel(IDocuments documents, InvoiceService invoices, IRecordLinks links, IRecordContributions contributions, IBizHost host) : PageModel
{
    /// <summary>How many the tab shows.</summary>
    public const int Rows = 10;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The types of the rows, for the names of their states.</summary>
    public IReadOnlyDictionary<string, DocumentTypeDto> Types { get; private set; } = new Dictionary<string, DocumentTypeDto>();

    /// <summary>The newest ones.</summary>
    public PageResult<InvoiceListItem> Items { get; private set; } = null!;

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(ContactInvoices.ContactType, Id), ContactInvoices.Key, ct) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Types = (await documents.TypesAsync(ct)).Where(t => t.Id is InvoicingDocuments.Invoice or InvoicingDocuments.CreditNote).ToDictionary(t => t.Id);
        Items = await invoices.ListAsync(
            new ListRequest { PageSize = Rows, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [DocumentLists.ContactFilter] = Id.ToString("D") } }, ct);
        return Page();
    }
}
