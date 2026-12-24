using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>The list of the invoices and credit notes of suppliers, and its counts.</summary>
public sealed partial class IncomingInvoiceService
{
    /// <summary>Something is due when its day comes within so many days.</summary>
    public const int DueWithin = 7;

    /// <summary>Every invoice and every credit note.</summary>
    private static DocumentQuery Both => new(PurchasingDocuments.Invoice) { AlsoTypes = [PurchasingDocuments.CreditNote] };

    /// <summary>What the list offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return SupplierInvoiceList.Definition(_context.Actor.Language, contact);
    }

    /// <summary>A page of invoices and credit notes with what is open of each.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<PurchaseInvoiceListItem>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var definition = ListDefinition();
        var today = await _context.TodayAsync(ct);
        var query = SupplierInvoiceList.Query(request, definition, today);
        var page = await _context.Documents.ListAsync(query, ct);

        // "3 von 14": the whole list has both types, also when a filter asks for one
        var total = query.AlsoTypes.Count > 0 ? page.Total : (await _context.Documents.SummaryAsync(Both, ct)).Count;
        return new PageResult<PurchaseInvoiceListItem>(await WithOpenAsync(page.Items, today, ct), total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>The invoices and credit notes with lines for an order, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PurchaseInvoiceListItem>> OfOrderAsync(Guid orderId, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        var ids = await _context.Db.InvoiceLineMatch.AsNoTracking().Where(m => m.OrderId == orderId).Select(m => m.InvoiceAppId).Distinct().ToListAsync(ct);
        var found = new List<DocumentListItem>();
        foreach (var id in ids)
        {
            if (await FindAsync(id, ct) is { } d)
            {
                found.Add(new DocumentListItem
                {
                    Id = d.Id,
                    TypeId = d.TypeId,
                    Kind = d.Kind,
                    Phase = d.Phase,
                    State = d.State,
                    Number = d.Number,
                    DocumentDate = d.DocumentDate,
                    DueDate = d.DueDate,
                    ContactId = d.ContactId,
                    ContactName = d.Contact?.Name,
                    Subject = d.Subject,
                    PartnerNumber = PurchaseReader.TextOf(d.Fields, PurchasingDocuments.ExternalNumber),
                    NetTotal = d.Totals.Net,
                    GrossTotal = d.Totals.Gross,
                    Currency = d.Currency,
                    Revision = d.Revision,
                });
            }
        }

        return await WithOpenAsync([.. found.OrderByDescending(d => d.DocumentDate).ThenByDescending(d => d.Id)], await _context.TodayAsync(ct), ct);
    }

    /// <summary>The rows with what is open of each and how it came in.</summary>
    private async Task<IReadOnlyList<PurchaseInvoiceListItem>> WithOpenAsync(IReadOnlyList<DocumentListItem> items, DateOnly today, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var rows = await _context.Db.SupplierInvoice.AsNoTracking().Where(i => ids.Contains(i.DocumentAppId))
            .Select(i => new { i.DocumentAppId, i.Open, i.DueDate, i.ReceivedDate }).ToDictionaryAsync(i => i.DocumentAppId, ct);
        var sources = await _context.Db.InvoiceImport.AsNoTracking().Where(i => ids.Contains(i.DocumentAppId))
            .Select(i => new { i.DocumentAppId, i.Source }).ToDictionaryAsync(i => i.DocumentAppId, i => i.Source, ct);
        return
        [
            .. items.Select(i =>
            {
                var row = rows.GetValueOrDefault(i.Id);
                return new PurchaseInvoiceListItem(i)
                {
                    ExternalNumber = i.PartnerNumber,
                    ReceivedDate = row?.ReceivedDate,
                    Source = sources.GetValueOrDefault(i.Id),
                    Open = row?.Open ?? 0m,
                    Overdue = row is { Open: > 0m, DueDate: { } due } && due < today,
                };
            }),
        ];
    }

    /// <summary>Every row of the list <paramref name="request"/> selects, page by page (the CSV).</summary>
    internal async IAsyncEnumerable<PurchaseInvoiceListItem> AllAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        for (var page = 1; ; page++)
        {
            var found = await ListAsync(request with { Page = page, PageSize = ListRequest.MaxPageSize }, ct);
            foreach (var item in found.Items)
            {
                yield return item;
            }

            if (found.Items.Count == 0 || page * ListRequest.MaxPageSize >= found.Matching)
            {
                yield break;
            }
        }
    }

    /// <summary>How many invoices and credit notes are drafts.</summary>
    internal async Task<int> DraftCountAsync(CancellationToken ct) =>
        (await _context.Documents.SummaryAsync(Both with { Phase = Domain.Documents.DocumentPhase.Draft }, ct)).Count;

    /// <summary>The drafts that came in as a file and wait to be checked.</summary>
    internal async Task<IReadOnlyList<PurchaseInvoiceListItem>> InboxAsync(CancellationToken ct)
    {
        var drafts = new ListRequest { Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [SupplierInvoiceList.StatusFilter] = SupplierInvoiceList.Draft } };
        var waiting = new List<PurchaseInvoiceListItem>();
        await foreach (var item in AllAsync(drafts, ct))
        {
            if (item.Source is not null)
            {
                waiting.Add(item);
            }
        }

        return waiting;
    }

    /// <summary>How many are to be checked and what is open.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PurchaseInvoiceSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        var today = await _context.TodayAsync(ct);
        var soon = today.AddDays(DueWithin);
        var drafts = await DraftCountAsync(ct);

        // one without a due day is due at once; it is never late, for no day is over
        var sums = await _context.Db.SupplierInvoice.AsNoTracking()
            .Where(i => i.Open != 0m)
            .GroupBy(i => i.Currency)
            .Select(g => new
            {
                Currency = g.Key,
                Count = g.Count(),
                Open = g.Sum(i => i.Open),
                DueCount = g.Count(i => i.Open > 0m && (i.DueDate == null || i.DueDate <= soon)),
                Due = g.Sum(i => i.Open > 0m && (i.DueDate == null || i.DueDate <= soon) ? i.Open : 0m),
                OverdueCount = g.Count(i => i.Open > 0m && i.DueDate < today),
                Overdue = g.Sum(i => i.Open > 0m && i.DueDate < today ? i.Open : 0m),
            })
            .ToListAsync(ct);
        return new PurchaseInvoiceSummaryDto(
            drafts,
            sums.Sum(s => s.Count),
            sums.Sum(s => s.DueCount),
            sums.Sum(s => s.OverdueCount),
            [.. sums.OrderByDescending(s => s.Count).ThenBy(s => s.Currency, StringComparer.Ordinal).Select(s => new PayableSumDto(s.Currency, s.Open, s.Due, s.Overdue))]);
    }
}
