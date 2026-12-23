using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing;
using MatBiz.Invoicing.Business;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Transfer;
using MatBiz.Web.Documents;
using MatBiz.Web.Hosting;
using MatBiz.Web.Lists;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Invoicing.Pages.Invoices;

/// <summary>
/// Invoices and credit notes in one list (<c>/invoicing/Invoices</c>, mockup 03): the fixed views "Offen", "Überfällig", "Entwürfe" and "Bezahlt" with
/// their counts before the saved ones, and what is open in the line under the title. The preview of an invoice is its view (<c>…/Details</c>) until
/// MatUi has <c>mat-split</c> (U-03): then it stands beside this list.
/// </summary>
[RequireRight(InvoicingModule.Read)]
public sealed class IndexModel(IServiceProvider services, InvoiceService invoices, SavedViewService views, ITransfers transfers) : DocumentPageModel(services)
{
    private IReadOnlyDictionary<(string Type, string State), DocumentStateDto> _states = new Dictionary<(string, string), DocumentStateDto>();

    protected override string TypeId => InvoicingDocuments.Invoice;

    /// <summary>What the page draws: toolbar, rows, pager.</summary>
    public ListPage<InvoiceListItem> List { get; private set; } = null!;

    /// <summary>The row of views: "Alle", the fixed ones and the saved ones.</summary>
    public ViewsModel Views { get; private set; } = null!;

    /// <summary>What is open, for the line under the title.</summary>
    public string Sub { get; private set; } = string.Empty;

    /// <summary>Whether the person may write an invoice.</summary>
    public bool CanWrite { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await TypeAsync(ct) is not { } type)
        {
            return RefuseType();
        }

        CanWrite = type.CanWrite;
        _states = (await Documents.TypesAsync(ct))
            .Where(t => t.Id is InvoicingDocuments.Invoice or InvoicingDocuments.CreditNote)
            .SelectMany(t => t.States.Select(s => (t.Id, State: s)))
            .ToDictionary(s => (s.Id, s.State.Key), s => s.State);

        // the contact of the address or of the saved view filters, also one nobody knows (then nothing is found); its name is offered
        var definition = invoices.ListDefinition();
        var state = await views.ApplyAsync(ListRequests.Read(Request, definition), definition, ct);
        if (Guid.TryParse(state.Request.Filters.GetValueOrDefault(DocumentLists.ContactFilter), out var chosen))
        {
            var found = Service<IContactReader>().Available ? await Service<IContactReader>().FindAsync(chosen, ct) : null;
            definition = invoices.ListDefinition((chosen, found?.Name ?? T("doc.List.UnknownContact")));
        }
        else
        {
            // without a contact the toolbar offers no empty choice of one
            definition = definition with { Filters = [.. definition.Filters.Where(f => f.Options.Count > 0)] };
        }

        var result = await invoices.ListAsync(state.Request, ct);
        List = ListViews.Page(definition, state, result, InvoicingModule.InvoicePages, await ListExport.HrefAsync(transfers, InvoiceList.Id, state.Request, ct));
        var summary = await invoices.SummaryAsync(ct);
        Views = List.Views with { Tabs = Tabs(List.Views.Tabs, state, summary) };
        Sub = SubOf(summary);
        return Page();
    }

    /// <summary>The page of a row: a draft opens in its editor for whoever may write it, everything else in its view.</summary>
    public string Open(InvoiceListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var pages = item.TypeId == InvoicingDocuments.CreditNote ? InvoicingModule.CreditNotePages : InvoicingModule.InvoicePages;
        return pages + (item.Phase == DocumentPhase.Draft && CanWrite ? "/Edit?id=" : "/Details?id=") + item.Id;
    }

    /// <summary>The number of a row; a draft says what it will be, for a credit note stands among the invoices.</summary>
    public string Name(InvoiceListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Number ?? (item.TypeId == InvoicingDocuments.CreditNote ? T("invoicing.CreditNote") + " " + T("doc.Editor.Draft") : T("doc.Editor.Draft"));
    }

    /// <summary>The state of a row as a person reads it (the dunning level, then "Überfällig", go before what the document says) and its pill.</summary>
    public (string Label, string Css) State(InvoiceListItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.DunningName is { } dunning)
        {
            return (dunning, DocumentFormat.Pill(DocumentTone.Danger));
        }

        if (item.Overdue)
        {
            return (T("invoicing.Panel.Overdue"), DocumentFormat.Pill(DocumentTone.Danger));
        }

        // V-11: of an invoice nobody has paid anything on yet, that it went out says more than that it was issued
        if (item.State == InvoiceStates.Issued && item.LastSentDate is not null)
        {
            return (T("dispatch.State.Sent"), DocumentFormat.Pill(DocumentTone.Info));
        }

        return _states.TryGetValue((item.TypeId, item.State), out var state)
            ? (state.Label, DocumentFormat.Pill(state.Tone))
            : (item.State, DocumentFormat.Pill(DocumentTone.Neutral));
    }

    private List<ViewTab> Tabs(IReadOnlyList<ViewTab> tabs, ListViewState state, InvoiceSummaryDto summary)
    {
        var request = state.Request;
        var only = state.Active is null && string.IsNullOrWhiteSpace(request.Search) && request.Filters.Count == 1 ? request.Filters.GetValueOrDefault(InvoiceList.StatusFilter) : null;
        const string byDue = "&sort=" + DocumentSorts.Due + "&dir=asc";
        ViewTab Fixed(string status, int count, string order = "", bool alert = false) => new(
            T("invoicing.List.Status." + status),
            $"{InvoicingModule.InvoicePages}?{InvoiceList.StatusFilter}={status}{order}&{ListAddress.View}={ListAddress.NoView}",
            only == status,
            Count: count,
            Alert: alert);
        return
        [
            tabs[0] with { Count = summary.All },
            Fixed(InvoiceList.Open, summary.Open, byDue),
            Fixed(InvoiceList.Overdue, summary.Overdue, byDue, alert: true),
            Fixed(InvoiceList.Draft, summary.Drafts),
            Fixed(InvoiceList.Paid, summary.Paid),
            .. tabs.Skip(1),
        ];
    }

    private string SubOf(InvoiceSummaryDto summary)
    {
        if (summary.Open == 0)
        {
            return T("invoicing.List.Sub.None");
        }

        string Sums(Func<InvoiceSumDto, decimal> amount) =>
            string.Join(" + ", summary.Sums.Where(s => amount(s) != 0m).Select(s => DocumentFormat.Money(amount(s), s.Currency, Language)));
        var open = T("invoicing.List.Sub.Open", summary.Open, Sums(s => s.Open));
        return summary.Overdue == 0 ? open : open + " \u00b7 " + T("invoicing.List.Sub.Overdue", summary.Overdue, Sums(s => s.Overdue));
    }
}
