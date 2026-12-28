using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The tab "Buchungen" of an invoice (<c>/accounting/Document?type=&amp;id=</c>): its entries, and what of it is not booked. 404 for a document the one who acts does not see.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class DocumentModel(JournalService journal, UnpostedService unposted, IRecordLinks links, IRecordContributions contributions, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    private static readonly string[] Types = [InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote, PurchasingDocuments.Invoice, PurchasingDocuments.CreditNote];

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>What the document is.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Type { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The entries, the first one first.</summary>
    public IReadOnlyList<JournalEntryDto> Entries { get; private set; } = [];

    /// <summary>What of it is not booked.</summary>
    public IReadOnlyList<UnpostedDto> Unposted { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await ReadyAsync(ct);
        if (Type is not { } type || !Types.Contains(type) || await RecordView.HeadAsync(links, contributions, new RecordRef(type, Id), AccountingModule.DocumentTab, ct) is not { } head)
        {
            return NotFound();
        }

        (Head, Entries, Unposted) = (head, await journal.OfRecordAsync(Id, ct), await unposted.OfRecordAsync(Id, ct));
        return Page();
    }
}
