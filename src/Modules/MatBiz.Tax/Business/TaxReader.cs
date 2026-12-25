using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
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

    /// <summary>What was written off with tax in it: whether and when it lowers the tax a person decides, it is named as missing.</summary>
    public required IReadOnlyList<VatEntry> WrittenOff { get; init; }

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
/// Reads what the tax of a period is made of through the contracts of the other modules, never their tables, with a fixed number of calls however many documents there are. Which day counts
/// is decided here and nowhere else: the last day of supply for a sale (the date of the document without one; a credit note has the days of its invoice), the day of arrival for a purchase, the day
/// of the payment for a cash discount.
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
        List<VatEntry> entries = [], others = [], writtenOff = [];
        List<VatEntry> Of(string documentCurrency) => string.Equals(documentCurrency, currency, StringComparison.OrdinalIgnoreCase) ? entries : others;

        var issued = await invoices.IssuedAsync(from, to, InvoiceDateKind.SupplyDate, ct);
        foreach (var document in issued)
        {
            var invoice = document.Invoice;
            Of(invoice.Currency).AddRange(invoice.Taxes.Select(t => Outgoing(document, t.TaxCase, t.Percent) with
            {
                Source = invoice.TypeId == InvoicingDocuments.CreditNote ? TaxEntrySource.CreditNote : TaxEntrySource.Invoice,
                Date = invoice.SupplyDateTo ?? invoice.SupplyDate ?? invoice.InvoiceDate,
                Net = t.Net,
                Tax = t.Tax,
                SelfAssessedTax = t.SelfAssessedTax,
            }));
        }

        var payments = await receivables.PaymentsAsync(from, to, ct);
        var taken = payments
            .SelectMany(p => p.Allocations.Where(a => a.Kind is AllocationKind.CashDiscount or AllocationKind.WriteOff && a.Taxes.Count > 0).Select(a => (Payment: p, Allocation: a)))
            .ToList();
        if (taken.Count > 0)
        {
            // the customer of the invoice (country, VAT ID): the invoice may lie in an earlier period
            var known = issued.ToDictionary(i => i.Invoice.AppId);
            foreach (var earlier in await invoices.FindAsync([.. taken.Select(t => t.Allocation.DocumentAppId).Distinct().Where(id => !known.ContainsKey(id))], ct))
            {
                known[earlier.Invoice.AppId] = earlier;
            }

            foreach (var (payment, allocation) in taken)
            {
                var list = allocation.Kind == AllocationKind.WriteOff ? writtenOff : Of(payment.Currency);
                list.AddRange(allocation.Taxes.Select(part =>
                {
                    var entry = known.TryGetValue(allocation.DocumentAppId, out var invoice)
                        ? Outgoing(invoice, part.TaxCase, part.Percent)
                        : new VatEntry
                        {
                            DocumentId = allocation.DocumentAppId, DocumentType = allocation.DocumentType, DocumentNumber = allocation.DocumentNumber, Partner = payment.ContactName,
                            Direction = TaxDirection.Output, TaxCase = part.TaxCase, Percent = part.Percent,
                        };
                    return Lowered(entry with { Source = TaxEntrySource.CashDiscount, Date = payment.Date }, part, profile);
                }));
            }
        }

        var approved = await purchases.ApprovedAsync(from, to, PurchaseInvoiceDate.Received, ct);
        foreach (var document in approved)
        {
            Of(document.Currency).AddRange(document.Taxes.Select(t => new VatEntry
            {
                DocumentId = document.Id,
                DocumentType = document.TypeId,
                DocumentNumber = document.Number,
                Source = document.TypeId == PurchasingDocuments.CreditNote ? TaxEntrySource.SupplierCreditNote : TaxEntrySource.SupplierInvoice,
                Date = document.ReceivedDate ?? document.InvoiceDate,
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

        return new TaxData
        {
            Entries = entries,
            OtherCurrency = others,
            WrittenOff = [.. writtenOff.Where(e => e.Tax != 0m)],
            Outgoing = issued.Count,
            EInvoices = issued.Count(i => i.EInvoiceFormat != EInvoiceFormat.None),
            Incoming = purchases.Available ? approved.Count : null,
            HasPayments = receivables.Available,
        };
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
