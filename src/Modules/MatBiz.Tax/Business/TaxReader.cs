using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>Everything the tax of some days is made of, read once.</summary>
internal sealed record TaxData
{
    /// <summary>The entries in the currency of the tax office.</summary>
    public required IReadOnlyList<VatEntry> Entries { get; init; }

    /// <summary>The entries of documents in another currency: nothing is converted, they are named as missing.</summary>
    public required IReadOnlyList<VatEntry> OtherCurrency { get; init; }

    /// <summary>
    /// What was written off with tax in it and not taken back in the same days: whether and when it lowers the tax a person decides. The invoice itself is in <see cref="Entries"/>.
    /// </summary>
    public required IReadOnlyList<VatEntry> WrittenOff { get; init; }

    /// <summary>What of an earlier write-off with tax in it was taken back in these days: it lowered no tax here, so it raises none.</summary>
    public required IReadOnlyList<VatEntry> WriteOffsTakenBack { get; init; }

    /// <summary>The documents that were cancelled completely and those that took them back: together they are nothing.</summary>
    public required IReadOnlySet<Guid> Withdrawn { get; init; }

    /// <summary>The invoices and credit notes issued, whatever their currency.</summary>
    public required int Outgoing { get; init; }

    /// <summary>Those that are e-invoices.</summary>
    public required int EInvoices { get; init; }

    /// <summary>The approved invoices and credit notes of suppliers; null while the module purchasing is off.</summary>
    public required int? Incoming { get; init; }

    /// <summary>Whether the module payments is on: without it cash discount of customers is missing.</summary>
    public required bool HasPayments { get; init; }

    /// <summary>The documents of the entries that are in the figures or were left out for their currency.</summary>
    public int Documents => Outgoing + (Incoming ?? 0);
}

/// <summary>
/// Reads what the tax of a period is made of through the contracts of the other modules, never their tables, with a fixed number of calls however many documents there are. Which day counts is
/// decided by <see cref="TaxDay"/> and nowhere else: the last day of supply for a sale (the date of the document without one), the day of arrival for a purchase, its own day for a credit note, the day
/// of the document it takes back for a cancellation. The readers filter by it and say it (<c>TaxDay</c>). For a cash discount it is the day of the payment.
/// </summary>
internal sealed class TaxReader(TaxScope scope)
{
    private readonly Dictionary<(long Company, DateOnly From, DateOnly To), TaxData> _read = [];

    /// <summary>What the days from <paramref name="from"/> to <paramref name="to"/> are made of.</summary>
    /// <param name="from">The first day.</param>
    /// <param name="to">The last day.</param>
    /// <param name="fresh">Reads again although this call read it already: before it is kept for good.</param>
    /// <param name="ct">Cancels.</param>
    public async Task<TaxData> ReadAsync(DateOnly from, DateOnly to, bool fresh = false, CancellationToken ct = default)
    {
        var key = (scope.RequireCompany(), from, to);
        if (!fresh && _read.TryGetValue(key, out var known))
        {
            return known;
        }

        return _read[key] = await LoadAsync(from, to, ct);
    }

    private async Task<TaxData> LoadAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var invoices = scope.Services.GetRequiredService<IInvoiceReader>();
        var purchases = scope.Services.GetRequiredService<IPurchaseInvoiceReader>();
        var receivables = scope.Services.GetRequiredService<IReceivablesReader>();
        var payables = scope.Services.GetRequiredService<IPayablesReader>();
        var profile = await scope.ProfileAsync(ct);
        var currency = await scope.CurrencyAsync(ct);
        List<VatEntry> entries = [], others = [];
        var writeOffs = new List<(VatEntry Entry, bool TakenBack)>();
        List<VatEntry> Of(string documentCurrency) => string.Equals(documentCurrency, currency, StringComparison.OrdinalIgnoreCase) ? entries : others;

        var issued = await invoices.IssuedAsync(from, to, InvoiceDateKind.TaxDay, ct);
        foreach (var document in issued)
        {
            var invoice = document.Invoice;
            Of(invoice.Currency).AddRange(invoice.Taxes.Select(t => Outgoing(document, t.TaxCase, t.Percent) with
            {
                Source = invoice.TypeId == InvoicingDocuments.CreditNote ? TaxEntrySource.CreditNote : TaxEntrySource.Invoice,
                Date = document.TaxDay,
                Net = t.Net,
                Tax = t.Tax,
                SelfAssessedTax = t.SelfAssessedTax,
            }));
        }

        var payments = await receivables.PaymentsAsync(from, to, ct);
        var taken = payments
            .SelectMany(p => p.Allocations.Where(a => a.Kind is AllocationKind.CashDiscount or AllocationKind.WriteOff && a.Taxes.Count > 0).Select(a => (Payment: p, Allocation: a)))
            .ToList();

        // the customer of a discounted invoice (country, VAT ID) and whether the invoice of a credit note still stands: that invoice may lie in an earlier period
        var known = issued.ToDictionary(i => i.Invoice.AppId);
        var parts = issued.Where(i => i.Invoice.Kind == DocumentKind.Correction).Select(i => i.Invoice.CounterOfAppId).OfType<Guid>();
        foreach (var earlier in await invoices.FindAsync([.. taken.Select(t => t.Allocation.DocumentAppId).Concat(parts).Distinct().Where(id => !known.ContainsKey(id))], ct))
        {
            known[earlier.Invoice.AppId] = earlier;
        }

        foreach (var (payment, allocation) in taken)
        {
            var lowered = allocation.Taxes.Select(part =>
            {
                var entry = known.TryGetValue(allocation.DocumentAppId, out var invoice)
                    ? Outgoing(invoice, part.TaxCase, part.Percent)
                    : new VatEntry
                    {
                        DocumentId = allocation.DocumentAppId, DocumentType = allocation.DocumentType, DocumentNumber = allocation.DocumentNumber, Partner = payment.ContactName,
                        Direction = TaxDirection.Output, TaxCase = part.TaxCase, Percent = part.Percent,
                    };
                return Lowered(entry with { Source = TaxEntrySource.CashDiscount, Date = payment.Date }, part, profile);
            });
            if (allocation.Kind == AllocationKind.WriteOff)
            {
                // the booking was taken back by hand, or the invoice was cancelled and its write-off with it
                writeOffs.AddRange(lowered.Select(entry => (entry, payment.ReversesId is not null || payment.Kind == PaymentKind.Cancellation)));
            }
            else
            {
                Of(payment.Currency).AddRange(lowered);
            }
        }

        // one that was taken back in the same days is none; what is left of a document was written off here, or only taken back
        var standing = writeOffs.Where(w => w.Entry.Tax != 0m).GroupBy(w => (w.Entry.DocumentId, w.Entry.TaxCase, w.Entry.Percent))
            .Where(g => g.Sum(w => w.Entry.Net) != 0m || g.Sum(w => w.Entry.Tax) != 0m).SelectMany(g => g)
            .GroupBy(w => w.Entry.DocumentId).ToLookup(
                g => Math.Abs(g.Where(w => w.TakenBack).Sum(w => w.Entry.Net + w.Entry.Tax)) > Math.Abs(g.Where(w => !w.TakenBack).Sum(w => w.Entry.Net + w.Entry.Tax)),
                g => g.Select(w => w.Entry));

        var approved = await purchases.ApprovedAsync(from, to, PurchaseInvoiceDate.TaxDay, ct);
        foreach (var document in approved)
        {
            Of(document.Currency).AddRange(document.Taxes.Select(t => new VatEntry
            {
                DocumentId = document.Id,
                DocumentType = document.TypeId,
                DocumentNumber = document.Number,
                Source = document.TypeId == PurchasingDocuments.CreditNote ? TaxEntrySource.SupplierCreditNote : TaxEntrySource.SupplierInvoice,
                Date = document.TaxDay,
                Partner = document.SupplierName,
                PartnerVatId = document.SupplierVatId,
                PartnerCountry = document.SupplierCountry,
                Direction = TaxDirection.Input,
                TaxCase = t.TaxCase,
                Percent = t.Percent,
                Net = t.Net,
                Tax = t.Tax,
                SelfAssessedTax = t.SelfAssessedTax,
            }));
        }

        foreach (var payment in await payables.PaymentsAsync(from, to, ct))
        {
            Of(payment.Currency).AddRange(payment.DiscountTaxes.Select(part => Lowered(
                new VatEntry
                {
                    DocumentId = payment.InvoiceId,
                    DocumentType = payment.TypeId,
                    DocumentNumber = payment.InvoiceNumber,
                    Source = TaxEntrySource.SupplierCashDiscount,
                    Date = payment.Date,
                    Partner = payment.SupplierName,
                    Direction = TaxDirection.Input,
                    TaxCase = part.TaxCase,
                    Percent = part.Percent,
                },
                part,
                profile)));
        }

        var cancelled = known.Values.Where(i => i.Phase == DocumentPhase.Cancelled).Select(i => i.Invoice.AppId)
            .Concat(approved.Where(a => a.State == PurchaseInvoiceStates.Cancelled).Select(a => a.Id)).ToHashSet();
        return new TaxData
        {
            Entries = entries,
            OtherCurrency = others,
            WrittenOff = [.. standing[false].SelectMany(e => e)],
            WriteOffsTakenBack = [.. standing[true].SelectMany(e => e)],
            Withdrawn = new HashSet<Guid>(
            [
                .. cancelled,
                .. issued.Where(i => i.Invoice.Kind == DocumentKind.Cancellation || (i.Invoice.CounterOfAppId is { } of && cancelled.Contains(of))).Select(i => i.Invoice.AppId),
                .. approved.Where(a => a.Kind == DocumentKind.Cancellation || (a.Kind == DocumentKind.Correction && a.CounterOfId is { } of && cancelled.Contains(of))).Select(a => a.Id),
            ]),
            Outgoing = issued.Count,
            EInvoices = issued.Count(i => i.EInvoiceFormat != EInvoiceFormat.None),
            Incoming = purchases.Available ? approved.Count : null,
            HasPayments = receivables.Available,
        };
    }

    /// <summary>
    /// The sales of some days in the currency of the tax office for a turnover alone: the same documents, days and cash discounts as <see cref="ReadAsync"/>, added up per tax case and rate, without a
    /// document, a customer or a purchase.
    /// </summary>
    public async Task<IReadOnlyList<VatEntry>> SalesAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var profile = await scope.ProfileAsync(ct);
        var currency = await scope.CurrencyAsync(ct);
        bool Counts(string of) => string.Equals(of, currency, StringComparison.OrdinalIgnoreCase);
        VatEntry Entry(string taxCase, decimal percent) => new() { DocumentId = Guid.Empty, Direction = TaxDirection.Output, TaxCase = taxCase, Percent = percent, Date = to };

        var sums = await scope.Services.GetRequiredService<IInvoiceReader>().TaxesAsync(from, to, InvoiceDateKind.TaxDay, ct);
        var payments = await scope.Services.GetRequiredService<IReceivablesReader>().PaymentsAsync(from, to, ct);
        return
        [
            .. sums.Where(s => Counts(s.Currency)).Select(s => Entry(s.TaxCase, s.Percent) with { Net = s.Net, Tax = s.Tax }),
            .. payments.Where(p => Counts(p.Currency)).SelectMany(p => p.Allocations).Where(a => a.Kind == AllocationKind.CashDiscount).SelectMany(a => a.Taxes)
                .Select(part => Lowered(Entry(part.TaxCase, part.Percent) with { Source = TaxEntrySource.CashDiscount }, part, profile)),
        ];
    }

    private static VatEntry Outgoing(IssuedInvoiceDto document, string taxCase, decimal percent) => new()
    {
        DocumentId = document.Invoice.AppId,
        DocumentType = document.Invoice.TypeId,
        DocumentNumber = document.Invoice.Number,
        Partner = document.Invoice.ContactName,
        PartnerVatId = document.CustomerVatId,
        PartnerCountry = document.CustomerCountry,
        PartnerIsBusiness = document.CustomerIsBusiness,
        Direction = TaxDirection.Output,
        TaxCase = taxCase,
        Percent = percent,
    };

    private static VatEntry Lowered(VatEntry entry, TaxPart part, TaxProfile profile)
    {
        var (net, tax, self) = VatReturnMath.Discount(part, profile.Case(part.TaxCase));
        return entry with { Net = net, Tax = tax, SelfAssessedTax = self };
    }
}
