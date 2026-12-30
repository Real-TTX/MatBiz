using System.Globalization;
using MatBiz.Accounting.Models;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Home;

namespace MatBiz.Accounting.Business;

/// <summary>What a record is booked with.</summary>
/// <param name="Rules">The rules with the accounts of now.</param>
/// <param name="Accounts">The accounts of DATEV.</param>
/// <param name="PartyOf">The account a document or payment stands on (<see cref="LedgerSource.Key"/>); null while it is not booked.</param>
internal sealed record BookingKit(LedgerRules Rules, DatevAccountSet Accounts, Func<string, string?> PartyOf);

/// <summary>A record, or the part of one that is booked for itself.</summary>
internal sealed record LedgerSource
{
    /// <summary>What keeps it from being booked twice.</summary>
    public required string Key { get; init; }

    /// <summary>What it is, in the language of the company.</summary>
    public required string Text { get; init; }

    public string? ReferenceType { get; init; }

    public Guid? ReferenceId { get; init; }

    public string? Label { get; init; }

    /// <summary>The day of the document: that is where it is booked, as DATEV does.</summary>
    public required DateOnly Date { get; init; }

    /// <summary>The day its tax counts.</summary>
    public DateOnly TaxDay { get; init; }

    /// <summary>What it is about, for the list of what is not booked.</summary>
    public decimal Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>Whose account it needs; null for none.</summary>
    public DatevRole? Role { get; init; }

    public Guid? Contact { get; init; }

    public string? ContactName { get; init; }

    /// <summary>The records whose account it takes before the one the contact has now, the first one that is booked.</summary>
    public IReadOnlyList<string> StandsOn { get; init; } = [];

    /// <summary>Every record <see cref="Book"/> asks the account of.</summary>
    public IReadOnlyList<string> Related { get; init; } = [];

    /// <summary>Whether it has sales under the margin scheme.</summary>
    public bool HasMargin { get; init; }

    /// <summary>The lines with the account of the customer or supplier.</summary>
    public required Func<BookingKit, string, LedgerOutcome> Book { get; init; }
}

/// <summary>
/// The records of the other modules as the journal books them, read through their contracts. Whatever is a matter of its own (a rest that was written off, a dunning fee, cash of a till) is a part of its
/// own: it waits alone when nobody can book it for certain, and the money is booked meanwhile.
/// </summary>
internal sealed class LedgerSources(AccountingScope scope)
{
    /// <summary>Everything dated in a time, both days included, in the order of its days.</summary>
    public async Task<IReadOnlyList<LedgerSource>> OfAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        List<LedgerSource> all =
        [
            .. (await scope.Service<IInvoiceReader>().IssuedAsync(from, to, InvoiceDateKind.InvoiceDate, ct)).Select(i => Invoice(i, words)),
            .. (await scope.Service<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.Invoice, ct)).SelectMany(p => Purchase(p, words)),
            .. await PaymentsAsync(from, to, ct),
            .. await SupplierPaymentsAsync(from, to, ct),
            .. await ShiftsAsync(from, to, ct),
        ];

        // the sort keeps the order of what has the same day: documents before what pays them
        return [.. all.OrderBy(s => s.Date)];
    }

    /// <summary>Invoices and credit notes.</summary>
    public async Task<IReadOnlyList<LedgerSource>> InvoicesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        return [.. (await scope.Service<IInvoiceReader>().FindAsync(ids, ct)).Select(i => Invoice(i, words))];
    }

    /// <summary>Supplier invoices and credit notes of a day.</summary>
    public async Task<IReadOnlyList<LedgerSource>> PurchasesAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        return [.. (await scope.Service<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.Invoice, ct)).SelectMany(p => Purchase(p, words))];
    }

    /// <summary>What customers paid.</summary>
    public async Task<IReadOnlyList<LedgerSource>> PaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        return [.. (await scope.Service<IReceivablesReader>().PaymentsAsync(from, to, ct)).SelectMany(p => Payment(p, words))];
    }

    /// <summary>What was paid to suppliers.</summary>
    public async Task<IReadOnlyList<LedgerSource>> SupplierPaymentsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        return [.. (await scope.Service<IPayablesReader>().PaymentsAsync(from, to, ct)).Select(p => SupplierPayment(p, words))];
    }

    /// <summary>The closed shifts of the tills, by the day of the company they were closed on.</summary>
    public async Task<IReadOnlyList<LedgerSource>> ShiftsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        var shifts = await scope.Service<IShiftReader>().ClosedAsync(HomeClock.StartOfDayUtc(from, words.Zone).UtcDateTime, HomeClock.StartOfDayUtc(to.AddDays(1), words.Zone).UtcDateTime, ct);
        return [.. shifts.SelectMany(s => Shift(s, words))];
    }

    /// <summary>One closed shift.</summary>
    public async Task<IReadOnlyList<LedgerSource>> ShiftAsync(Guid id, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        return await scope.Service<IShiftReader>().FindClosedAsync(id, ct) is { } shift ? [.. Shift(shift, words)] : [];
    }

    /// <summary>The record a key names, and what else is read with it; nothing when its module is off.</summary>
    public async Task<IReadOnlyList<LedgerSource>> AroundAsync(string key, Guid? record, DateOnly day, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key[..key.IndexOf(':', StringComparison.Ordinal)] switch
        {
            "invoice" when record is { } invoice => await InvoicesAsync([invoice], ct),
            "purchase" or "prepaid" => await PurchasesAsync(day, day, ct),
            "payment" or "write-off" or "fee" => await PaymentsAsync(day, day, ct),
            "supplier-payment" => await SupplierPaymentsAsync(day, day, ct),
            "shift" or "shift-cash" when record is { } shift => await ShiftAsync(shift, ct),
            _ => [],
        };
    }

    // ------------------------------------------------------------------------------------------------------------- keys

    public static string InvoiceKey(Guid id) => "invoice:" + id.ToString("N");

    public static string PurchaseKey(Guid id) => "purchase:" + id.ToString("N");

    public static string PaymentKey(Guid id) => "payment:" + id.ToString("N");

    public static string WriteOffKey(Guid id) => "write-off:" + id.ToString("N");

    public static string FeeKey(Guid id) => "fee:" + id.ToString("N");

    public static string SupplierPaymentKey(Guid id) => "supplier-payment:" + id.ToString("N");

    public static string ShiftKey(Guid id) => "shift:" + id.ToString("N");

    /// <summary>The reminder of a month with sales under the margin scheme.</summary>
    public static string MarginKey(DateOnly day) => "margin:" + day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------------------------------------------------- documents

    private static LedgerSource Invoice(IssuedInvoiceDto issued, Words words)
    {
        var invoice = issued.Invoice;
        var credit = invoice.TypeId == InvoicingDocuments.CreditNote;
        return new LedgerSource
        {
            Key = InvoiceKey(invoice.AppId), Text = words.Named(credit ? "CreditNote" : "Invoice", invoice.Number, invoice.ContactName), ReferenceType = invoice.TypeId, ReferenceId = invoice.AppId,
            Label = invoice.Number, Date = invoice.InvoiceDate, TaxDay = issued.TaxDay, Amount = invoice.Payable, Currency = invoice.Currency, Role = DatevRole.Debtor, Contact = invoice.ContactAppId,
            ContactName = invoice.ContactName, HasMargin = invoice.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin && t.Net != 0m),

            // a credit note stands where its invoice stands
            StandsOn = invoice.CounterOfAppId is { } original ? [InvoiceKey(original)] : [],
            Book = (kit, party) => kit.Rules.Document(new LedgerDocument
            {
                Party = party, Total = invoice.Payable, Rounding = invoice.Rounding, Amounts = [.. invoice.Taxes.Select(t => new LedgerAmount(t.TaxCase, t.Percent, t.Net, t.Tax))],
            }),
        };
    }

    private static IEnumerable<LedgerSource> Purchase(ApprovedPurchaseInvoiceDto invoice, Words words)
    {
        var credit = invoice.TypeId == PurchasingDocuments.CreditNote;
        var source = new LedgerSource
        {
            Key = PurchaseKey(invoice.Id), Text = words.Named(credit ? "SupplierCreditNote" : "SupplierInvoice", invoice.ExternalNumber ?? invoice.Number, invoice.SupplierName), ReferenceType = invoice.TypeId,
            ReferenceId = invoice.Id, Label = invoice.Number, Date = invoice.InvoiceDate, TaxDay = invoice.TaxDay, Amount = invoice.Gross + invoice.Rounding, Currency = invoice.Currency, Role = DatevRole.Creditor,
            Contact = invoice.SupplierId, ContactName = invoice.SupplierName, StandsOn = invoice.CounterOfId is { } original ? [PurchaseKey(original)] : [],

            // what was paid before the invoice came is no part of it: the invoice is owed whole
            Book = (kit, party) => kit.Rules.Document(new LedgerDocument
            {
                Purchase = true, Party = party, Total = invoice.Gross + invoice.Rounding, Rounding = invoice.Rounding, InputTax = kit.Accounts.InputTax(invoice.TaxDay),
                Amounts = [.. invoice.Costs.Select(c => new LedgerAmount(c.TaxCase, c.Percent, c.Net, c.Tax, c.SelfAssessedTax, c.CostCategory))],
            }),
        };
        yield return source;
        if (invoice.Prepaid != 0m)
        {
            yield return source with
            {
                Key = "prepaid:" + invoice.Id.ToString("N"), Text = words.Named("Prepaid", invoice.ExternalNumber ?? invoice.Number, invoice.SupplierName), Amount = invoice.Prepaid, Role = null,
                Book = (_, _) => LedgerOutcome.Of(LedgerGapCode.Prepaid),
            };
        }
    }

    // ------------------------------------------------------------------------------------------------------------- payments

    private static IEnumerable<LedgerSource> Payment(ReceivedPaymentDto payment, Words words)
    {
        var documents = payment.Allocations.Select(a => a.DocumentNumber).OfType<string>().Distinct().ToList();
        var first = payment.Allocations.Count > 0 ? payment.Allocations[0] : null;
        var kind = payment.ReversesId is not null ? "PaymentBack" : payment.Kind switch
        {
            PaymentKind.Refund => "Refund",
            PaymentKind.Allocation or PaymentKind.Offset or PaymentKind.Cancellation => "Settled",
            _ => "Payment",
        };
        var source = new LedgerSource
        {
            Key = PaymentKey(payment.Id), Text = words.Named(kind, documents.Count > 0 ? string.Join(", ", documents) : payment.Reference, payment.ContactName), ReferenceType = first?.DocumentType,
            ReferenceId = first?.DocumentAppId, Label = first?.DocumentNumber, Date = payment.Date, TaxDay = payment.Date, Amount = payment.Amount, Currency = payment.Currency, Role = DatevRole.Debtor,
            Contact = payment.ContactAppId, ContactName = payment.ContactName,

            // the rest of a payment stays where the payment stands
            StandsOn = [.. new[] { payment.OriginId, payment.ReversesId }.OfType<Guid>().Select(PaymentKey)],
            Related = [.. payment.Allocations.Select(a => InvoiceKey(a.DocumentAppId)).Distinct()],
            Book = (kit, party) => kit.Rules.Payment(new LedgerPayment
            {
                Amount = payment.Amount, Method = payment.Method ?? string.Empty, Party = party,
                Lines =
                [
                    .. payment.Allocations.Where(a => a.Kind != AllocationKind.WriteOff && a.Amount != 0m).Select(a => new LedgerPaymentLine(
                        a.Kind switch { AllocationKind.Payment => LedgerPaymentPart.Money, AllocationKind.Offset => LedgerPaymentPart.Offset, _ => LedgerPaymentPart.Discount },
                        kit.PartyOf(InvoiceKey(a.DocumentAppId)) ?? party, a.Amount, a.Kind == AllocationKind.CashDiscount ? a.Taxes : null)),
                ],
            }),
        };
        yield return source;

        var written = payment.Allocations.Where(a => a.Kind == AllocationKind.WriteOff && a.Amount != 0m).ToList();
        if (written.Count > 0)
        {
            yield return source with
            {
                Key = WriteOffKey(payment.Id), Text = words.Named("WriteOff", string.Join(", ", written.Select(a => a.DocumentNumber).OfType<string>().Distinct()), payment.ContactName), Amount = written.Sum(a => a.Amount),
                StandsOn = [InvoiceKey(written[0].DocumentAppId)],
                Book = (kit, party) =>
                {
                    var parts = written.Select(a => kit.Rules.WriteOff(kit.PartyOf(InvoiceKey(a.DocumentAppId)) ?? party, [.. a.Taxes])).ToList();
                    return new LedgerOutcome(
                        parts.Exists(p => p.Gaps.Count > 0) ? [] : [.. parts.SelectMany(p => p.Lines)], [.. parts.SelectMany(p => p.Gaps).Distinct()]);
                },
            };
        }

        if (payment.Fee != 0m)
        {
            yield return source with
            {
                Key = FeeKey(payment.Id), Text = words.Named("Fee", payment.Reference, payment.ContactName), Amount = payment.Fee, Book = (kit, party) => kit.Rules.Fee(party, payment.Fee),
            };
        }
    }

    private static LedgerSource SupplierPayment(SupplierPaymentDto payment, Words words)
    {
        var kind = payment.ReversesId is not null ? "SupplierPaymentBack" : payment.Kind switch
        {
            SupplierPaymentKind.Refund => "SupplierRefund",
            SupplierPaymentKind.Offset or SupplierPaymentKind.Cancellation => "Settled",
            _ => "SupplierPayment",
        };

        // an offset has a booking at each of its two documents: the one with the smaller id speaks for both
        var other = payment.Offset != 0m && payment.OffsetWithId is { } with && payment.InvoiceId.CompareTo(with) < 0 ? with : (Guid?)null;
        return new LedgerSource
        {
            Key = SupplierPaymentKey(payment.Id), Text = words.Named(kind, payment.ExternalNumber ?? payment.InvoiceNumber, payment.SupplierName), ReferenceType = payment.TypeId, ReferenceId = payment.InvoiceId,
            Label = payment.InvoiceNumber, Date = payment.Date, TaxDay = payment.Date, Amount = payment.Amount, Currency = payment.Currency, Role = DatevRole.Creditor, Contact = payment.SupplierId,
            ContactName = payment.SupplierName, StandsOn = [PurchaseKey(payment.InvoiceId)], Related = other is { } id ? [PurchaseKey(id)] : [],
            Book = (kit, party) => kit.Rules.Payment(new LedgerPayment
            {
                Supplier = true, Amount = payment.Amount, Method = payment.Method ?? string.Empty, Party = party, InputTax = kit.Accounts.InputTax(payment.Date),
                Lines =
                [
                    new LedgerPaymentLine(LedgerPaymentPart.Money, party, payment.Amount),
                    .. payment.CashDiscount == 0m ? [] : new[] { new LedgerPaymentLine(LedgerPaymentPart.Discount, party, payment.CashDiscount, payment.DiscountTaxes) },
                    .. other is not { } second ? [] : new[]
                    {
                        new LedgerPaymentLine(LedgerPaymentPart.Offset, party, payment.Offset),
                        new LedgerPaymentLine(LedgerPaymentPart.Offset, kit.PartyOf(PurchaseKey(second)) ?? party, -payment.Offset),
                    },
                ],
            }),
        };
    }

    // ------------------------------------------------------------------------------------------------------------- tills

    private static IEnumerable<LedgerSource> Shift(PosShiftReportDto report, Words words)
    {
        var shift = report.Shift;
        var day = DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(shift.ClosedAt!.Value, DateTimeKind.Utc)), words.Zone));
        var number = shift.ClosingNumber?.ToString(CultureInfo.InvariantCulture);
        var source = new LedgerSource
        {
            Key = ShiftKey(shift.Id), Text = words.Named("Shift", number, shift.RegisterName), ReferenceType = PosNames.Shift, ReferenceId = shift.Id, Label = shift.RegisterName + " " + number, Date = day, TaxDay = day,
            Amount = report.Total, Currency = shift.Currency, HasMargin = !report.IsTraining && report.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin && t.Net != 0m),
            Book = (kit, _) => report.IsTraining ? LedgerOutcome.Of(LedgerGapCode.Practice)
                : report.Payments.Any(p => p.Kind == TenderKind.Voucher && p.Amount != 0m) ? LedgerOutcome.Of(LedgerGapCode.TillVoucher)
                : kit.Rules.Till(new LedgerTill([.. report.Payments.Select(p => (Method(p.Kind), p.Amount))], [.. report.Taxes.Select(t => new LedgerAmount(t.TaxCase, t.Percent, t.Net, t.Tax))], report.Rounding)),
        };
        yield return source;

        // where cash came from and went, and why some is missing, no till knows
        var moved = report.Deposits - report.Withdrawals + (shift.Difference ?? 0m);
        if (!report.IsTraining && (report.Deposits != 0m || report.Withdrawals != 0m || shift.Difference is not (null or 0m)))
        {
            yield return source with
            {
                Key = "shift-cash:" + shift.Id.ToString("N"), Text = words.Named("ShiftCash", number, shift.RegisterName), Amount = moved, HasMargin = false, Book = (_, _) => LedgerOutcome.Of(LedgerGapCode.TillCash),
            };
        }
    }

    /// <summary>The methods of the DATEV accounts a till pays in; anything else is a payment nobody named a method of.</summary>
    private static string Method(TenderKind kind) => kind switch { TenderKind.Cash => "cash", TenderKind.Card => "card", _ => string.Empty };

    // ------------------------------------------------------------------------------------------------------------- words

    private async Task<Words> WordsAsync(CancellationToken ct)
    {
        var company = await scope.CompanyAsync(ct);
        return new Words(company.Language, company.TimeZone);
    }

    /// <summary>The journal has one language, whoever looks: the one of the company.</summary>
    private sealed record Words(string Language, string Zone)
    {
        public string Named(string kind, string? number, string? name) => AccountingScope.Cut(
            string.Join(" \u00b7 ", new[] { (Kernel.Texts.Text.In(Language, "accounting.Entry." + kind) + " " + number).Trim(), name }.Where(p => !string.IsNullOrWhiteSpace(p))), JournalEntry.TextLength);
    }
}
