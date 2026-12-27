using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Documents;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// <see cref="IPurchaseInvoiceReader"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest): the register of the module says which
/// documents belong to the period, the core has their amounts.
/// </summary>
internal sealed class PurchaseInvoiceReader(PurchasingContext context, InvoiceMatching matching) : IPurchaseInvoiceReader
{
    public bool Available => true;

    public async Task<IReadOnlyList<ApprovedPurchaseInvoiceDto>> ApprovedAsync(
        DateOnly from, DateOnly to, PurchaseInvoiceDate by = PurchaseInvoiceDate.Invoice, CancellationToken ct = default)
    {
        if (context.Actor.CompanyId is null || from > to)
        {
            return [];
        }

        var all = context.Db.SupplierInvoice.AsNoTracking();
        var period = by switch
        {
            PurchaseInvoiceDate.Received => all.Where(i => (i.ReceivedDate ?? i.InvoiceDate) >= from && (i.ReceivedDate ?? i.InvoiceDate) <= to),

            // the rule of TaxDay.OfPurchase in SQL
            PurchaseInvoiceDate.TaxDay => all
                .Select(i => new
                {
                    Invoice = i,
                    Day = (i.Kind == DocumentKind.Cancellation
                        ? all.Where(o => o.DocumentAppId == i.CounterOfAppId).Select(o => (DateOnly?)(o.BookedDate ?? o.ReceivedDate ?? o.InvoiceDate)).FirstOrDefault()
                        : null) ?? i.BookedDate ?? i.ReceivedDate ?? i.InvoiceDate,
                })
                .Where(i => i.Day >= from && i.Day <= to)
                .Select(i => i.Invoice),
            PurchaseInvoiceDate.Supply => all.Where(i => i.SupplyDay >= from && i.SupplyDay <= to),
            _ => all.Where(i => i.InvoiceDate >= from && i.InvoiceDate <= to),
        };
        var rows = await period.OrderBy(i => i.Id).Select(i => new { i.DocumentAppId, i.SupplierId }).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        using var rights = context.With(PurchasingRights.InvoicesRead);
        var categories = await context.CostCategoriesAsync(ct);
        var found = new List<ApprovedPurchaseInvoiceDto>(rows.Count);
        foreach (var chunk in rows.Chunk(200))
        {
            var ids = chunk.Select(r => r.DocumentAppId).ToList();
            var documents = (await context.Documents.IssuedAsync(new IssuedDocumentQuery(SupplierInvoiceTypes.Ids, Ids: ids), ct)).ToDictionary(d => d.Id);
            var corrected = await CorrectedAsync([.. documents.Values], ct);
            var papers = ids.Where(documents.ContainsKey).Select(id => Of(documents[id], categories, corrected.GetValueOrDefault(id))).ToList();
            found.AddRange(await WithLinesAsync(papers, documents, categories, ct));
        }

        return found;
    }

    /// <summary>The lines of each document as its event said them: with the line of the order they were matched to, and its item.</summary>
    private async Task<IEnumerable<ApprovedPurchaseInvoiceDto>> WithLinesAsync(
        IReadOnlyList<ApprovedPurchaseInvoiceDto> papers, IReadOnlyDictionary<Guid, DocumentDto> documents, IReadOnlyDictionary<string, string> categories, CancellationToken ct)
    {
        var ids = papers.Select(p => p.Id).ToList();
        var rows = await context.Db.InvoiceLineMatch.AsNoTracking()
            .Where(m => ids.Contains(m.InvoiceAppId) && m.OrderId != null && m.OrderLineId != null)
            .Select(m => new { m.InvoiceAppId, m.InvoiceLineId, OrderId = m.OrderId!.Value, OrderLineId = m.OrderLineId!.Value })
            .ToListAsync(ct);
        var matched = rows.ToLookup(r => r.InvoiceAppId);
        var lines = papers.ToDictionary(p => p.Id, p => SupplierInvoiceFigures.Lines(documents[p.Id], matched[p.Id].ToDictionary(r => r.InvoiceLineId, r => r.OrderLineId), categories));

        // all of them at once: one question for the orders, not one per invoice
        var matches = rows.DistinctBy(r => r.InvoiceLineId).ToDictionary(r => r.InvoiceLineId, r => new OrderLineRef(r.OrderId, r.OrderLineId));
        var all = await matching.WithItemsAsync([.. papers.SelectMany(p => lines[p.Id])], matches, ct);
        var at = 0;
        return
        [
            .. papers.Select(p =>
            {
                var count = lines[p.Id].Count;
                at += count;
                return p with { Lines = [.. all.Skip(at - count).Take(count)] };
            }),
        ];
    }

    private static ApprovedPurchaseInvoiceDto Of(DocumentDto document, IReadOnlyDictionary<string, string> categories, CorrectedInvoice? corrected)
    {
        var totals = document.Totals;
        var received = PurchaseReader.Day(document.Fields, PurchasingDocuments.ReceivedDate);
        var booked = PurchaseReader.Day(document.Fields, PurchasingDocuments.BookedDate);
        return new ApprovedPurchaseInvoiceDto
        {
            Id = document.Id,
            TypeId = document.TypeId,
            Kind = document.Kind,
            State = document.State,
            Number = document.Number,
            ExternalNumber = document.Kind == DocumentKind.Regular ? PurchaseReader.TextOf(document.Fields, PurchasingDocuments.ExternalNumber) : null,
            SupplierId = document.ContactId,
            SupplierNumber = document.Contact?.Number,
            SupplierName = document.Contact?.Name,
            SupplierVatId = document.Contact?.VatId,
            SupplierCountry = document.Contact?.Country ?? document.BillingAddress?.Country,
            InvoiceDate = document.DocumentDate,
            ReceivedDate = received,
            BookedDate = booked,
            TaxDay = TaxDay.OfPurchase(document.Kind, document.DocumentDate, booked ?? received, document.CounterOfId is null ? null : corrected?.Received),
            SupplyDate = document.SupplyDate,
            SupplyDateTo = document.SupplyDateTo,
            DueDate = document.DueDate,
            ApprovedAt = document.IssuedAt,
            Currency = document.Currency,
            Net = totals.Net,
            Tax = totals.Tax,
            Gross = totals.Gross,
            Rounding = totals.Rounding,
            Prepaid = totals.Prepaid,
            Payable = totals.Payable,
            Taxes = SupplierInvoiceFigures.Taxes(document),
            Costs = SupplierInvoiceFigures.Costs(document, categories),
            CounterOfId = corrected?.Id,
            CounterOfNumber = corrected?.Number,
            CounterOfDate = document.CounterOfId is null ? null : corrected?.Date,
            OriginalFileId = SupplierInvoiceFigures.FileOf(document),
        };
    }

    /// <summary>The invoice each credit note corrects: the one it takes back, or the one whose number the supplier names.</summary>
    private async Task<Dictionary<Guid, CorrectedInvoice>> CorrectedAsync(IReadOnlyList<DocumentDto> documents, CancellationToken ct)
    {
        var taken = documents.Where(d => d.CounterOfId is not null).ToDictionary(d => d.Id, d => d.CounterOfId!.Value);
        var named = documents.Where(d => d is { Kind: DocumentKind.Regular, TypeId: PurchasingDocuments.CreditNote, ContactId: not null })
            .Select(d => (d.Id, Supplier: d.ContactId!.Value, Key: SupplierNumber.Key(PurchaseReader.TextOf(d.Fields, PurchasingDocuments.InvoiceReference))))
            .Where(d => d.Key is not null).ToList();
        if (taken.Count == 0 && named.Count == 0)
        {
            return [];
        }

        var ids = taken.Values.Distinct().ToList();
        var suppliers = named.Select(n => n.Supplier).Distinct().ToList();
        var keys = named.Select(n => n.Key).Distinct().ToList();
        var rows = await context.Db.SupplierInvoice.AsNoTracking()
            .Where(i => ids.Contains(i.DocumentAppId) || (i.TypeId == PurchasingDocuments.Invoice && suppliers.Contains(i.SupplierId) && keys.Contains(i.NumberKey)))
            .OrderBy(i => i.Cancelled).ThenBy(i => i.Id)
            .Select(i => new { i.DocumentAppId, i.SupplierId, i.NumberKey, i.Number, i.InvoiceDate, Received = i.BookedDate ?? i.ReceivedDate ?? i.InvoiceDate })
            .ToListAsync(ct);
        var found = new Dictionary<Guid, CorrectedInvoice>();
        foreach (var (id, original) in taken)
        {
            var row = rows.FirstOrDefault(r => r.DocumentAppId == original);
            found[id] = new CorrectedInvoice(original, row?.Number, row?.InvoiceDate, row?.Received);
        }

        foreach (var (id, supplier, key) in named)
        {
            if (rows.FirstOrDefault(r => r.SupplierId == supplier && r.NumberKey == key) is { } row)
            {
                found[id] = new CorrectedInvoice(row.DocumentAppId, row.Number, row.InvoiceDate, row.Received);
            }
        }

        return found;
    }

    private sealed record CorrectedInvoice(Guid Id, string? Number, DateOnly? Date, DateOnly? Received);
}

/// <summary><see cref="IPayablesReader"/> while the module is on.</summary>
internal sealed class PayablesReader(PurchasingContext context, PayablesService payables) : IPayablesReader
{
    public bool Available => true;

    public async Task<IReadOnlyList<SupplierPaymentDto>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        context.Actor.CompanyId is null ? [] : await payables.PaymentsOfAsync(from, to, ct);

    public async Task<IReadOnlyList<PayableDto>> OpenAsync(DateOnly? asOf = null, CancellationToken ct = default) =>
        context.Actor.CompanyId is null ? [] : await payables.OpenOfAsync(asOf, null, ct);
}

/// <summary><see cref="IPayablesBooking"/> while the module is on: the payment of a source under the id it chose, once.</summary>
internal sealed class PayablesBooking(PayablesService payables) : IPayablesBooking
{
    public bool Available => true;

    public Task<SupplierPaymentDto> PayAsync(string source, Guid invoiceId, SupplierPaymentInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // a wrong name is a mistake of the module that calls, not of a person
        return string.IsNullOrWhiteSpace(source) || source.Length > InvoicePayment.SourceLength
            ? throw new ArgumentException($"A source has 1 to {InvoicePayment.SourceLength} characters.", nameof(source))
            : payables.PayAsync(source, invoiceId, input, ct);
    }

    public Task<SupplierPaymentDto> ReverseAsync(Guid paymentId, string reason, CancellationToken ct = default) => payables.ReverseAsync(paymentId, new ReverseInput(reason), true, ct);
}
