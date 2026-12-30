using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Invoicing.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// <see cref="IInvoiceReader"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest). It reads as the system of the
/// company: the module that asks checks the right of its own (who may see the VAT return need not read invoices).
/// </summary>
internal sealed class InvoiceReader(IBizHost host, InvoicingDbContext db, IDocuments documents) : IInvoiceReader
{
    private static readonly string[] Both = [InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote];

    public bool Available => true;

    public async Task<IssuedInvoiceDto?> GetAsync(Guid appId, CancellationToken ct = default) =>
        (await ReadAsync(new IssuedDocumentQuery(Both, Ids: [appId]), ct)).FirstOrDefault();

    public async Task<IReadOnlyList<IssuedInvoiceDto>> FindAsync(IReadOnlyCollection<Guid> appIds, CancellationToken ct = default) =>
        appIds.Count == 0 ? [] : await ReadAsync(new IssuedDocumentQuery(Both, Ids: appIds), ct);

    public Task<IReadOnlyList<IssuedInvoiceDto>> IssuedAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default) =>
        ReadAsync(Period(from, to, by), ct);

    public async Task<IReadOnlyList<InvoiceTaxSumDto>> TaxesAsync(DateOnly from, DateOnly to, InvoiceDateKind by = InvoiceDateKind.InvoiceDate, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is not { } company)
        {
            return [];
        }

        using var system = host.RunAs(BizActor.System(company));
        return [.. (await documents.IssuedTaxesAsync(Period(from, to, by), ct)).Select(t => new InvoiceTaxSumDto(t.Currency, t.TaxCase, t.Percent, t.Net, t.Tax))];
    }

    public async Task<IReadOnlyList<IssuedInvoiceDto>> CreditNotesAsync(Guid invoiceId, CancellationToken ct = default)
    {
        if (host.Actor.CompanyId is not { } company)
        {
            return [];
        }

        List<Guid> notes;
        using (host.RunAs(BizActor.System(company)))
        {
            notes = await documents.GetAsync(invoiceId, ct) is { } invoice && invoice.TypeId == InvoicingDocuments.Invoice
                ? [.. (await documents.ChainAsync(invoiceId, ct)).Counters.Select(c => c.Id)]
                : [];
        }

        return notes.Count == 0 ? [] : await ReadAsync(new IssuedDocumentQuery([InvoicingDocuments.CreditNote], Ids: notes), ct);
    }

    public Task<IReadOnlyList<IssuedInvoiceDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) =>
        OpenAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice], To: asOf), ct);

    public Task<IReadOnlyList<IssuedInvoiceDto>> OpenOfContactAsync(Guid contactId, CancellationToken ct = default) =>
        OpenAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice]) { ContactId = contactId }, ct);

    private async Task<IReadOnlyList<IssuedInvoiceDto>> OpenAsync(IssuedDocumentQuery query, CancellationToken ct)
    {
        if (host.Actor.CompanyId is null)
        {
            return [];
        }

        var open = await db.InvoiceBalance.AsNoTracking().Where(b => b.OpenAmount != 0m).Select(b => b.InvoiceAppId).ToListAsync(ct);
        return open.Count == 0 ? [] : await ReadAsync(query with { Ids = open }, ct);
    }

    private static IssuedDocumentQuery Period(DateOnly from, DateOnly to, InvoiceDateKind by) =>
        new(Both, from, to, BySupply: by == InvoiceDateKind.SupplyDate, ByTaxDay: by == InvoiceDateKind.TaxDay);

    private async Task<IReadOnlyList<IssuedInvoiceDto>> ReadAsync(IssuedDocumentQuery query, CancellationToken ct)
    {
        if (host.Actor.CompanyId is not { } company)
        {
            return [];
        }

        using var system = host.RunAs(BizActor.System(company));
        var found = await documents.IssuedAsync(query, ct);
        if (found.Count == 0)
        {
            return [];
        }

        var ids = found.Select(d => d.Id).ToList();
        var origins = (await documents.OriginsAsync(ids, ct)).ToLookup(o => o.DocumentId);
        var balances = await db.InvoiceBalance.AsNoTracking().Where(b => ids.Contains(b.InvoiceAppId)).ToDictionaryAsync(b => b.InvoiceAppId, ct);
        return
        [
            .. found.Select(d => new IssuedInvoiceDto(
                InvoiceEvents.Of(d, origins[d.Id], reason: d.Phase == DocumentPhase.Cancelled ? d.StateReason : null),
                d.Phase,
                balances.GetValueOrDefault(d.Id) is { } balance ? InvoiceEvents.Dto(balance) : null)
            {
                TaxDay = TaxDay.OfSale(d.Kind, d.DocumentDate, d.SupplyDate, d.SupplyDateTo, origins[d.Id].FirstOrDefault(o => o.IsCountered)?.SupplyDay),
                CustomerVatId = d.Contact?.VatId,
                CustomerCountry = d.Contact?.Country,
                CustomerIsBusiness = d.Contact?.IsBusiness ?? false,
                EInvoiceFormat = d.EInvoiceFormat,
            }),
        ];
    }
}
