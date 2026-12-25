using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>Everything the tax of some days is made of, read once.</summary>
internal sealed record TaxData
{
    /// <summary>
    /// The entries in the currency of the tax office. Under the margin scheme they are the margins (<see cref="IMarginReader"/>), never the lines of the documents: those are in
    /// <see cref="MarginSales"/>. A margin without tax in it (of a small business) is none.
    /// </summary>
    public required IReadOnlyList<VatEntry> Entries { get; init; }

    /// <summary>The lines of the documents under the margin scheme, and the cash discounts on them: what the customers pay. They are in no field; the turnover of a small business counts them.</summary>
    public required IReadOnlyList<VatEntry> MarginSales { get; init; }

    /// <summary>The invoices with a margin nobody knows yet of which something counts in these days: its tax is missing.</summary>
    public required IReadOnlyList<VatEntry> MarginMissing { get; init; }

    /// <summary>Whether the module used is on: without it no margin is known.</summary>
    public required bool HasMargins { get; init; }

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

    /// <summary>The entries with what the customers pay in place of the margins: for a turnover.</summary>
    public IEnumerable<VatEntry> Sales => Entries.Where(e => e.TaxCase != TaxCaseKeys.Margin).Concat(MarginSales);
}

/// <summary>
/// Reads what the tax of a period is made of through the contracts of the other modules, never their tables, with a fixed number of calls however many documents there are. Which day counts is
/// decided by <see cref="TaxDay"/> and nowhere else: the last day of supply for a sale (the date of the document without one), the day of arrival for a purchase, its own day for a credit note, the day
/// of the document it takes back for a cancellation. The readers filter by it and say it (<c>TaxDay</c>). For a cash discount it is the day of the payment. The
/// margins come from the module used, by the same day and with their credit notes and cash discounts in them, rounded there once per sale: the figures are the sums of <c>/used/Margins</c> to the cent.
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
        List<VatEntry> entries = [], others = [], marginSales = [];
        var writeOffs = new List<(VatEntry Entry, bool TakenBack)>();
        void Add(string of, IEnumerable<VatEntry> added)
        {
            foreach (var entry in added)
            {
                (!string.Equals(of, currency, StringComparison.OrdinalIgnoreCase) ? others : entry.TaxCase == TaxCaseKeys.Margin ? marginSales : entries).Add(entry);
            }
        }

        var issued = await invoices.IssuedAsync(from, to, InvoiceDateKind.TaxDay, ct);
        foreach (var document in issued)
        {
            var invoice = document.Invoice;
            Add(invoice.Currency, invoice.Taxes.Select(t => Outgoing(document, t.TaxCase, t.Percent) with
            {
                Source = invoice.TypeId == InvoicingDocuments.CreditNote ? TaxEntrySource.CreditNote : TaxEntrySource.Invoice,
                Date = document.TaxDay,
                Net = t.Net,
                Tax = t.Tax,
                SelfAssessedTax = t.SelfAssessedTax,
            }));
        }

        // the margins are in the currency of the company; where the tax office counts in another one the documents themselves are among those in another currency
        var used = scope.Services.GetRequiredService<IMarginReader>();
        var company = await scope.CompanyAsync(ct);
        var counted = string.Equals(company.Currency, currency, StringComparison.OrdinalIgnoreCase);
        var margins = counted ? await used.EntriesAsync(from, to, InvoiceDateKind.TaxDay, ct) : [];
        var gaps = counted ? (await used.TotalsAsync(from, to, InvoiceDateKind.TaxDay, ct)).Missing : [];

        var payments = await receivables.PaymentsAsync(from, to, ct);
        var taken = payments
            .SelectMany(p => p.Allocations.Where(a => a.Kind is AllocationKind.CashDiscount or AllocationKind.WriteOff && a.Taxes.Count > 0).Select(a => (Payment: p, Allocation: a)))
            .ToList();

        // the customer of a discounted invoice (country, VAT ID) and whether the invoice of a credit note still stands: that invoice may lie in an earlier period
        var known = issued.ToDictionary(i => i.Invoice.AppId);
        var parts = issued.Where(i => i.Invoice.Kind == DocumentKind.Correction).Select(i => i.Invoice.CounterOfAppId).OfType<Guid>();
        foreach (var earlier in await invoices.FindAsync([.. taken.Select(t => t.Allocation.DocumentAppId).Concat(parts).Concat(margins.Select(m => m.DocumentId)).Concat(gaps.Select(g => g.DocumentId)).Distinct().Where(id => !known.ContainsKey(id))], ct))
        {
            known[earlier.Invoice.AppId] = earlier;
        }

        // what a document or a booking changed at the margins, per rate; a margin has the sums of its lines
        entries.AddRange(margins.Where(m => m.RatePercent != 0m).GroupBy(m => (m.DocumentId, m.PaymentId, m.Kind, m.RatePercent)).Select(g => g.First() is var margin && known.TryGetValue(margin.DocumentId, out var document)
            ? Outgoing(document, TaxCaseKeys.Margin, margin.RatePercent) with { Source = SourceOf(margin.Kind), Date = margin.TaxDay, Net = g.Sum(m => m.MarginNet), Tax = g.Sum(m => m.MarginVat) }
            : new VatEntry
            {
                DocumentId = margin.DocumentId, DocumentType = margin.DocumentType, DocumentNumber = margin.DocumentNumber, Direction = TaxDirection.Output, TaxCase = TaxCaseKeys.Margin,
                Percent = margin.RatePercent, Source = SourceOf(margin.Kind), Date = margin.TaxDay, Net = g.Sum(m => m.MarginNet), Tax = g.Sum(m => m.MarginVat),
            }));

        // a document in another currency is named as such already
        var foreign = others.Select(e => e.DocumentId).ToHashSet();
        var missing = gaps.Where(g => g.RatePercent != 0m && !foreign.Contains(g.DocumentId)).DistinctBy(g => g.DocumentId).Select(g => new VatEntry
        {
            DocumentId = g.DocumentId, DocumentType = InvoicingDocuments.Invoice, DocumentNumber = g.DocumentNumber, Partner = known.GetValueOrDefault(g.DocumentId)?.Invoice.ContactName, Date = g.TaxDay,
            Direction = TaxDirection.Output, TaxCase = TaxCaseKeys.Margin,
        }).ToList();
        var owing = await WrittenOffMarginsAsync(used, taken.Where(t => t.Allocation.Kind == AllocationKind.WriteOff).Select(t => t.Allocation), known, company.SmallBusiness, ct);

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
                Add(payment.Currency, lowered);
            }
        }

        // one that was taken back in the same days is none; what is left of a document was written off here, or only taken back
        var standing = writeOffs.Where(w => w.Entry.Tax != 0m || (w.Entry.TaxCase == TaxCaseKeys.Margin && owing.Contains(w.Entry.DocumentId))).GroupBy(w => (w.Entry.DocumentId, w.Entry.TaxCase, w.Entry.Percent))
            .Where(g => g.Sum(w => w.Entry.Net) != 0m || g.Sum(w => w.Entry.Tax) != 0m).SelectMany(g => g)
            .GroupBy(w => w.Entry.DocumentId).ToLookup(
                g => Math.Abs(g.Where(w => w.TakenBack).Sum(w => w.Entry.Net + w.Entry.Tax)) > Math.Abs(g.Where(w => !w.TakenBack).Sum(w => w.Entry.Net + w.Entry.Tax)),
                g => g.Select(w => w.Entry));

        var approved = await purchases.ApprovedAsync(from, to, PurchaseInvoiceDate.TaxDay, ct);
        foreach (var document in approved)
        {
            Add(document.Currency, document.Taxes.Select(t => new VatEntry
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
            Add(payment.Currency, payment.DiscountTaxes.Select(part => Lowered(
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
            MarginSales = marginSales,
            MarginMissing = missing,
            HasMargins = used.Available,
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
    /// The written-off documents under the margin scheme with tax in the margin, or perhaps: a document states no tax, so its lines do not tell. What the customer never paid lowers the margin as it lowers
    /// a price, so a person has to decide about it as about every other write-off.
    /// </summary>
    private static async Task<HashSet<Guid>> WrittenOffMarginsAsync(
        IMarginReader used, IEnumerable<AllocationDto> writeOffs, Dictionary<Guid, IssuedInvoiceDto> known, bool smallBusiness, CancellationToken ct)
    {
        var invoices = writeOffs.Where(a => a.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin)).Select(a => a.DocumentAppId).Distinct()
            .ToDictionary(id => id, id => known.GetValueOrDefault(id)?.Invoice.CounterOfAppId ?? id);
        if (invoices.Count == 0)
        {
            return [];
        }

        if (!used.Available)
        {
            return smallBusiness ? [] : [.. invoices.Keys];
        }

        var owing = (await used.TaxesOfAsync([.. invoices.Values.Distinct()], ct)).Where(t => t.Tax != 0m).Select(t => t.InvoiceId).ToHashSet();
        return [.. invoices.Where(i => owing.Contains(i.Value)).Select(i => i.Key)];
    }

    private static TaxEntrySource SourceOf(MarginRecordKind kind) => kind switch
    {
        MarginRecordKind.CreditNote => TaxEntrySource.CreditNote,
        MarginRecordKind.CashDiscount => TaxEntrySource.CashDiscount,
        _ => TaxEntrySource.Invoice,
    };

    /// <summary>
    /// The sales of some days in the currency of the tax office for a turnover alone: the same documents, days and cash discounts as <see cref="ReadAsync"/>, added up per tax case and rate, without a
    /// document, a customer or a purchase. Under the margin scheme it is what the customers pay (<see cref="TaxData.Sales"/>).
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
