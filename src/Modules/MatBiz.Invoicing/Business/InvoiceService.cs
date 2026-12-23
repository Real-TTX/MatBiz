using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Data;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// The list of invoices and credit notes, what is open, and the way payments tell an invoice what was paid. Writing, issuing, cancelling, credit notes
/// and the invoice from an order are the document core's: <see cref="IDocuments"/> with the types of <see cref="InvoicingDocuments"/>.
/// </summary>
public sealed class InvoiceService
{
    private readonly IServiceProvider _services;
    private readonly IBizHost _host;
    private readonly InvoicingDbContext _db;
    private readonly IDocuments _documents;
    private readonly ICompanyClock _clock;

    internal InvoiceService(IServiceProvider services, InvoicingDbContext db)
    {
        _services = services;
        _db = db;
        _host = services.GetRequiredService<IBizHost>();
        _documents = services.GetRequiredService<IDocuments>();
        _clock = services.GetRequiredService<ICompanyClock>();
    }

    /// <summary>What the list offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        _host.Actor.Demand(InvoicingModule.Read);
        return InvoiceList.Definition(_host.Actor.Language, contact);
    }

    /// <summary>Every invoice and every credit note.</summary>
    private static DocumentQuery Both => new(InvoicingDocuments.Invoice) { AlsoTypes = [InvoicingDocuments.CreditNote] };

    /// <summary>A page of invoices and credit notes with what is open of each.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<InvoiceListItem>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var definition = ListDefinition();
        var today = await _clock.TodayAsync(ct);
        var query = InvoiceList.Query(request, definition, today);
        var page = await _documents.ListAsync(query, ct);

        // "3 von 14": the whole list has both types, also when a status asks for invoices only
        var total = query.AlsoTypes.Count > 0 ? page.Total : (await _documents.SummaryAsync(Both, ct)).Count;
        var ids = page.Items.Where(i => i.TypeId == InvoicingDocuments.Invoice && i.Phase != DocumentPhase.Draft).Select(i => i.Id).ToList();
        var balances = ids.Count == 0
            ? []
            : await _db.InvoiceBalance.AsNoTracking().Where(b => ids.Contains(b.InvoiceAppId)).ToDictionaryAsync(b => b.InvoiceAppId, ct);
        var levels = balances.Values.Any(b => b.DunningLevel > 0) ? await _services.GetRequiredService<IReceivablesReader>().DunningNamesAsync(ct) : null;
        return new PageResult<InvoiceListItem>(
            [
                .. page.Items.Select(i => balances.GetValueOrDefault(i.Id) is { } balance
                    ? new InvoiceListItem(i)
                    {
                        Open = balance.OpenAmount,
                        Paid = balance.PaidAmount,
                        Overdue = InvoiceEvents.Dto(balance).IsOverdue(today),
                        DunningLevel = balance.DunningLevel,
                        DunningName = balance.OpenAmount > 0m ? levels?.GetValueOrDefault(balance.DunningLevel) : null,
                    }
                    : new InvoiceListItem(i)),
            ],
            total,
            page.Matching,
            page.Page,
            page.PageSize);
    }

    /// <summary>Every row of the list <paramref name="request"/> selects, page by page (the CSV).</summary>
    internal async IAsyncEnumerable<InvoiceListItem> AllAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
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

    /// <summary>The counts of the fixed views of the list and what is open.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<InvoiceSummaryDto> SummaryAsync(CancellationToken ct = default)
    {
        var sums = await OpenSumsAsync(ct);
        return new InvoiceSummaryDto(
            (await _documents.SummaryAsync(Both, ct)).Count,
            sums.Sum(s => s.OpenCount),
            sums.Sum(s => s.OverdueCount),
            (await _documents.SummaryAsync(Both with { Phase = DocumentPhase.Draft }, ct)).Count,
            (await _documents.SummaryAsync(new DocumentQuery(InvoicingDocuments.Invoice, State: InvoiceStates.Paid), ct)).Count,
            sums);
    }

    /// <summary>What is open and what of it is overdue, per currency (one query: the tile and the badge of the menu).</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<InvoiceSumDto>> OpenSumsAsync(CancellationToken ct = default)
    {
        _host.Actor.Demand(InvoicingModule.Read);
        var today = await _clock.TodayAsync(ct);
        var sums = await _db.InvoiceBalance.AsNoTracking()
            .Where(b => b.OpenAmount > 0m)
            .GroupBy(b => b.Currency)
            .Select(g => new
            {
                Currency = g.Key,
                Count = g.Count(),
                Open = g.Sum(b => b.OpenAmount),
                OverdueCount = g.Count(b => b.DueDate < today),
                Overdue = g.Sum(b => b.DueDate < today ? b.OpenAmount : 0m),
            })
            .ToListAsync(ct);
        return [.. sums.OrderByDescending(s => s.Count).ThenBy(s => s.Currency, StringComparer.Ordinal).Select(s => new InvoiceSumDto(s.Currency, s.Count, s.Open, s.OverdueCount, s.Overdue))];
    }

    /// <summary>What is open of an issued invoice; null for a draft, a credit note and one that does not exist.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<InvoiceBalanceDto?> BalanceAsync(Guid invoiceId, CancellationToken ct = default)
    {
        _host.Actor.Demand(InvoicingModule.Read);
        return await StoredAsync(invoiceId, ct);
    }

    /// <summary>
    /// Takes over what the payments know about an invoice (V-10 calls it for <c>payments.item.changed</c>): paid and settled amounts, dunning level, and
    /// the state that follows; <see cref="InvoicingEvents.InvoicePaid"/> when nothing is open any more. A balance that is not newer than the last one
    /// (<see cref="BalanceInput.Sequence"/>) changes nothing, so events may come twice or out of order. The credit notes of the invoice are counted by
    /// the module itself and must not be in it. Runs as the system: whoever books a payment need not write invoices, and no page and no API leads here.
    /// </summary>
    /// <returns>The balance afterwards; null when <paramref name="invoiceId"/> is no issued invoice of the company.</returns>
    public async Task<InvoiceBalanceDto?> ApplyBalanceAsync(Guid invoiceId, BalanceInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfNegative(input.DunningLevel);
        using var system = _host.RunAs(BizActor.System(_host.Actor.CompanyId));
        var before = await StoredAsync(invoiceId, ct);
        if (before is null || input.Sequence <= before.Sequence)
        {
            return before;
        }

        var today = await _clock.TodayAsync(ct);
        await _documents.FollowAsync(
            invoiceId,
            async (context, token) =>
            {
                await using var db = await _services.JoinAsync<InvoicingDbContext>(context.Connection, context.Transaction, token);
                var balance = await db.InvoiceBalance.SingleAsync(b => b.InvoiceAppId == invoiceId, token);

                // asked again now that the invoice is held: a newer one may have come in between
                if (input.Sequence <= balance.Sequence)
                {
                    return;
                }

                balance.PaidAmount = Rounding.Commercial(input.Paid);
                balance.Settled = Rounding.Commercial(input.Settled);
                balance.DunningLevel = input.DunningLevel;
                balance.Sequence = input.Sequence;
                balance.Settle(input.PaidDate ?? today);
                await db.SaveChangesAsync(token);
                context.Touch();

                // a cancelled invoice stays cancelled: only its amounts say what is to be given back
                var state = InvoicingHandler.StateOf(balance);
                if (context.Document.Phase != DocumentPhase.Issued || state == context.Document.State)
                {
                    return;
                }

                context.MoveTo(state);
                if (state == InvoiceStates.Paid)
                {
                    context.Publish(
                        InvoicingEvents.InvoicePaid,
                        InvoiceEvents.Of(context.Document with { State = state }, await _documents.OriginsAsync([invoiceId], token)));
                }
            },
            ct);
        return await StoredAsync(invoiceId, ct);
    }

    private async Task<InvoiceBalanceDto?> StoredAsync(Guid invoiceId, CancellationToken ct) =>
        await _db.InvoiceBalance.AsNoTracking().FirstOrDefaultAsync(b => b.InvoiceAppId == invoiceId, ct) is { } balance ? InvoiceEvents.Dto(balance) : null;
}
