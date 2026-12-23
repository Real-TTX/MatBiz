using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages;

/// <summary>
/// The tab "Zahlungen" of an invoice or a credit note (<c>/payments/Document?id=</c>, K-13): what is open of it, everything booked on it and on its credit notes,
/// its letters, and what can be done with the rest.
/// </summary>
[RequireRight(PaymentsModule.Read)]
public sealed class DocumentModel(OpenItemService items, IRecordLinks links, IRecordContributions contributions, ILookups lookups, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The item, its family and everything booked on them.</summary>
    public OpenItemDetailDto Detail { get; private set; } = null!;

    /// <summary>The names of the methods, by key.</summary>
    public IReadOnlyDictionary<string, string> Methods { get; private set; } = new Dictionary<string, string>();

    /// <summary>The credit of the invoice and its credit notes: money to give back or to offset; null for none.</summary>
    public OpenItemDto? Credit => Detail.Family.FirstOrDefault(i => i.Open < 0m);

    /// <summary>The invoice was cancelled and money had come in: it is to be given back.</summary>
    public bool IsMoneyBack => Detail.Family[0].Cancelled && Detail.Open < 0m;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!items.MayRead)
        {
            return Forbidden();
        }

        if (await items.ForDocumentAsync(Id, ct) is not { } detail
            || await RecordView.HeadAsync(links, contributions, new RecordRef(detail.Item.DocumentType, Id), PaymentTabs.Document, ct) is not { } head)
        {
            return NotFound();
        }

        Detail = detail;
        Head = head;
        Methods = (await lookups.ValuesAsync(PaymentsNames.MethodLookup, true, ct)).ToDictionary(m => m.Key, m => m.Label, StringComparer.Ordinal);
        return Page();
    }

    /// <summary>The number of the document a booking went to.</summary>
    public string? NumberOf(Guid item) => Detail.Family.FirstOrDefault(i => i.Id == item)?.DocumentNumber;
}
