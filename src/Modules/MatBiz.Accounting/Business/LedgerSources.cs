using System.Globalization;
using MatBiz.Accounting.Models;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Documents;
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

/// <summary>A record that has a part in it when it was booked before the parts were told apart.</summary>
/// <param name="Key">Its key.</param>
/// <param name="Sales">What was sold with tax in all of it: an entry over that much has every part.</param>
/// <param name="Amount">What all of it is about, as something that waited says it.</param>
internal sealed record LedgerWhole(string Key, decimal Sales, decimal Amount);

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

    /// <summary>What it is a part of, when that can be booked as a whole already; null for a record of its own.</summary>
    public LedgerWhole? Whole { get; init; }

    /// <summary>Whether it has sales under the margin scheme, or cash discount on one.</summary>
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
        var issued = await scope.Service<IInvoiceReader>().IssuedAsync(from, to, InvoiceDateKind.InvoiceDate, ct);
        List<LedgerSource> all =
        [
            .. issued.Select(i => Invoice(i, words)),
            .. (await RoundingsAsync(issued, words, ct)).Where(r => r.Date >= from && r.Date <= to),
            .. (await scope.Service<IPurchaseInvoiceReader>().ApprovedAsync(from, to, PurchaseInvoiceDate.Invoice, ct)).SelectMany(p => Purchase(p, words)),
            .. await PaymentsAsync(from, to, ct),
            .. await SupplierPaymentsAsync(from, to, ct),
            .. await ShiftsAsync(from, to, ct),
        ];

        // the sort keeps the order of what has the same day: documents before what pays them
        return [.. all.OrderBy(s => s.Date)];
    }

    /// <summary>Invoices and credit notes, and what rounding left of those that are taken back.</summary>
    public async Task<IReadOnlyList<LedgerSource>> InvoicesAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        var issued = await scope.Service<IInvoiceReader>().FindAsync(ids, ct);
        return [.. issued.Select(i => Invoice(i, words)), .. await RoundingsAsync(issued, words, ct)];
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

    /// <summary>The closed shifts of the tills: each month has what was sold in it, the one of the closing also the cash.</summary>
    public async Task<IReadOnlyList<LedgerSource>> ShiftsAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var words = await WordsAsync(ct);
        var shifts = await scope.Service<IShiftReader>().ClosedAsync(HomeClock.StartOfDayUtc(from, words.Zone).UtcDateTime, HomeClock.StartOfDayUtc(to.AddDays(1), words.Zone).UtcDateTime, ct);
        return [.. shifts.SelectMany(s => Shift(s, words)).Where(s => s.Date >= from && s.Date <= to)];
    }

    /// <summary>One closed shift, with all its months.</summary>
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
            "invoice" or "rounding" when record is { } invoice => await InvoicesAsync([invoice], ct),
            "purchase" or "prepaid" => await PurchasesAsync(day, day, ct),
            "payment" or "write-off" or "fee" => await PaymentsAsync(day, day, ct),
            "supplier-payment" => await SupplierPaymentsAsync(day, day, ct),
            "shift" or "shift-cash" when record is { } shift => await ShiftAsync(shift, ct),
            _ => [],
        };
    }

    /// <summary>Whether the module a key comes from is on: while it is off, its records are there but cannot be read.</summary>
    public bool CanRead(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key[..key.IndexOf(':', StringComparison.Ordinal)] switch
        {
            "purchase" or "prepaid" => scope.Service<IPurchaseInvoiceReader>().Available,
            "payment" or "write-off" or "fee" => scope.Service<IReceivablesReader>().Available,
            "supplier-payment" => scope.Service<IPayablesReader>().Available,
            "shift" or "shift-cash" => scope.Service<IShiftReader>().Available,
            _ => scope.Service<IInvoiceReader>().Available,
        };
    }

    // ------------------------------------------------------------------------------------------------------------- keys

    public static string InvoiceKey(Guid id) => "invoice:" + id.ToString("N");

    /// <summary>What rounding left of an invoice that is taken back.</summary>
    public static string RoundingKey(Guid id) => "rounding:" + id.ToString("N");

    public static string PurchaseKey(Guid id) => "purchase:" + id.ToString("N");

    public static string PaymentKey(Guid id) => "payment:" + id.ToString("N");

    public static string WriteOffKey(Guid id) => "write-off:" + id.ToString("N");

    public static string FeeKey(Guid id) => "fee:" + id.ToString("N");

    public static string SupplierPaymentKey(Guid id) => "supplier-payment:" + id.ToString("N");

    public static string ShiftKey(Guid id) => "shift:" + id.ToString("N");

    /// <summary>What a shift sold in a month before the one it was closed in; the month of the closing keeps the key of the shift.</summary>
    public static string ShiftKey(Guid id, DateOnly day) => ShiftKey(id) + ":" + day.ToString("yyyy-MM", CultureInfo.InvariantCulture);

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

    /// <summary>
    /// What is left of invoices that several credit notes took back completely: each document is rounded for itself (in Switzerland to 0.05), so together they can miss zero by some cents, and the open
    /// items owe nothing any more. The entries of the documents stay as they are; the rest is one of its own, on the day of the last credit note.
    /// </summary>
    private async Task<IReadOnlyList<LedgerSource>> RoundingsAsync(IReadOnlyList<IssuedInvoiceDto> issued, Words words, CancellationToken ct)
    {
        var reader = scope.Service<IInvoiceReader>();
        var known = issued.ToDictionary(i => i.Invoice.AppId);
        var named = issued.Select(i => i.Invoice.CounterOfAppId).OfType<Guid>().Distinct().Where(id => !known.ContainsKey(id)).ToList();
        var taken = issued.Concat(named.Count == 0 ? [] : await reader.FindAsync(named, ct)).Where(i => i.Phase == DocumentPhase.Cancelled && i.Invoice.TypeId == InvoicingDocuments.Invoice).ToList();
        List<LedgerSource> rests = [];
        foreach (var invoice in taken.Select(i => i.Invoice))
        {
            // one credit note over all of it leaves nothing
            if (issued.Any(i => i.Invoice.CounterOfAppId == invoice.AppId && i.Invoice.Payable == -invoice.Payable))
            {
                continue;
            }

            var notes = await reader.CreditNotesAsync(invoice.AppId, ct);
            var rest = invoice.Payable + notes.Sum(n => n.Invoice.Payable);
            if (rest == 0m || notes.Count == 0)
            {
                continue;
            }

            var day = notes.Max(n => n.Invoice.InvoiceDate);
            rests.Add(new LedgerSource
            {
                Key = RoundingKey(invoice.AppId), Text = words.Named("Rounding", invoice.Number, invoice.ContactName), ReferenceType = invoice.TypeId, ReferenceId = invoice.AppId, Label = invoice.Number,
                Date = day, TaxDay = day, Amount = rest, Currency = invoice.Currency, Role = DatevRole.Debtor, Contact = invoice.ContactAppId, ContactName = invoice.ContactName, StandsOn = [InvoiceKey(invoice.AppId)],

                // more than rounding gives is no rounding
                Book = (kit, party) => Math.Abs(rest) > 0.05m * (notes.Count + 1) ? LedgerOutcome.Of(LedgerGapCode.SumDiffers) : kit.Rules.Rest(party, rest),
            });
        }

        return rests;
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

            // cash discount on a sale under the margin scheme lowers the margin, and so its tax, in the month of the payment
            HasMargin = payment.Allocations.Any(a => a.Kind == AllocationKind.CashDiscount && a.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin && t.Gross != 0m)),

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
                StandsOn = [InvoiceKey(written[0].DocumentAppId)], HasMargin = false,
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
                Key = FeeKey(payment.Id), Text = words.Named("Fee", payment.Reference, payment.ContactName), Amount = payment.Fee, HasMargin = false, Book = (kit, party) => kit.Rules.Fee(party, payment.Fee),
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
            ContactName = payment.SupplierName,

            // what is taken back is taken back where it stands, wherever the invoice was booked meanwhile
            StandsOn = [.. payment.ReversesId is { } reversed ? new[] { SupplierPaymentKey(reversed) } : [], PurchaseKey(payment.InvoiceId)], Related = other is { } id ? [PurchaseKey(id)] : [],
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

    /// <summary>
    /// A shift is one part, unless it sold in another month than it was closed in: tax and revenue belong to the month of the sale. The month of the closing keeps the key of the shift, so one that was
    /// booked whole is never booked again.
    /// </summary>
    private static IEnumerable<LedgerSource> Shift(PosClosedShiftDto closed, Words words)
    {
        var (report, shift) = (closed.Report, closed.Report.Shift);
        var day = DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(shift.ClosedAt!.Value, DateTimeKind.Utc)), words.Zone));
        var number = shift.ClosingNumber?.ToString(CultureInfo.InvariantCulture);
        var whole = new PosShiftMonthDto(day, report.Total, report.Rounding, report.Payments, report.Taxes);

        // a shift with practice receipts is booked by hand as a whole
        var months = report.IsTraining ? [] : closed.Months;
        var last = months.Count == 0 ? whole : months.FirstOrDefault(IsLast) ?? new PosShiftMonthDto(day, 0m, 0m, [], []);
        bool IsLast(PosShiftMonthDto month) => (month.LastSale.Year, month.LastSale.Month) == (day.Year, day.Month);
        LedgerSource Part(string key, PosShiftMonthDto sold, DateOnly on, LedgerWhole? of) => new()
        {
            Key = key, Text = words.Named("Shift", months.Count == 0 ? number : number + " \u00b7 " + words.Month(on), shift.RegisterName), ReferenceType = PosNames.Shift, ReferenceId = shift.Id,
            Label = shift.RegisterName + " " + number, Date = on, TaxDay = on, Amount = sold.Total, Currency = shift.Currency, Whole = of,
            HasMargin = !report.IsTraining && sold.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin && t.Net != 0m),
            Book = (kit, _) => report.IsTraining ? LedgerOutcome.Of(LedgerGapCode.Practice)
                : sold.Payments.Any(p => p.Kind == TenderKind.Voucher && p.Amount != 0m) ? LedgerOutcome.Of(LedgerGapCode.TillVoucher)
                : kit.Rules.Till(new LedgerTill([.. sold.Payments.Select(p => (Method(p.Kind), p.Amount))], [.. sold.Taxes.Select(t => new LedgerAmount(t.TaxCase, t.Percent, t.Net, t.Tax))], sold.Rounding)),
        };

        // an entry over all of the shift has the earlier months in it; one over as much as the last month alone does not tell
        var (all, own) = (whole.Taxes.Sum(t => t.Gross), last.Taxes.Sum(t => t.Gross));
        var booked = all != own && whole.Total != last.Total ? new LedgerWhole(ShiftKey(shift.Id), all, whole.Total) : null;
        foreach (var month in months.Where(m => !IsLast(m)))
        {
            yield return Part(ShiftKey(shift.Id, month.LastSale), month, month.LastSale, booked);
        }

        // by hand it is one entry for all of it: it waits in the first month it sold in, so that none is closed without it
        var source = Part(ShiftKey(shift.Id), last, report.IsTraining && closed.Months.Count > 0 ? closed.Months.Min(m => m.LastSale) : day, null);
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
        public string Month(DateOnly day) => day.ToString("MMMM yyyy", HomeClock.CultureOf(Language));

        public string Named(string kind, string? number, string? name) => AccountingScope.Cut(
            string.Join(" \u00b7 ", new[] { (Kernel.Texts.Text.In(Language, "accounting.Entry." + kind) + " " + number).Trim(), name }.Where(p => !string.IsNullOrWhiteSpace(p))), JournalEntry.TextLength);
    }
}
