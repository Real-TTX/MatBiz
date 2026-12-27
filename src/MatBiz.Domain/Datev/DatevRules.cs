using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Datev;

/// <summary>A file of the export: the bookings of one month.</summary>
/// <param name="From">The first day.</param>
/// <param name="To">The last day.</param>
/// <param name="FiscalYearStart">The first day of the fiscal year they are in.</param>
/// <param name="Part">Which file of the month it is, from 1.</param>
/// <param name="Bookings">The bookings.</param>
public sealed record DatevBatch(DateOnly From, DateOnly To, DateOnly FiscalYearStart, int Part, IReadOnlyList<DatevBooking> Bookings);

/// <summary>
/// Which bookings a document or a payment gives. The personal account of the customer or supplier stands first and the other account beside it, so the tax key belongs to the account it is about. An
/// amount below zero is booked the other way round, never with a sign. What the rules cannot book for certain is a gap, never a guess; the bookings of a record add up to it to the cent.
/// </summary>
public static class DatevRules
{
    /// <summary>The bookings of an issued or approved document: one per tax case and rate, at a purchase per cost category too, and one for a rounding of the amount to pay.</summary>
    public static DatevOutcome Document(DatevDocument document, DatevAccountPlan plan)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(plan);
        var purchase = document.Kind == DatevRecordKind.SupplierInvoice;
        List<DatevBooking> bookings = [];
        List<DatevGap> gaps = [];
        void Gap(DatevGapCode code, DatevSlot? slot) => gaps.Add(new DatevGap(code, slot, document.Id, document.Kind, document.Number));

        var purpose = purchase ? DatevPurpose.Expense : DatevPurpose.Revenue;
        if (plan.TaxDifferences(document.Amounts, document.InputTax).Any(d => !d.IsRounding))
        {
            // an account or key would take another tax out of the amount than the document states: somebody has to book it by hand
            return new DatevOutcome([], [], [(purpose, document.Total)]);
        }

        if (document.Party.Length == 0 && (document.Rounding != 0m || document.Amounts.Any(a => a.Gross != 0m)))
        {
            Gap(DatevGapCode.AccountMissing, new DatevSlot(purchase ? DatevPurpose.CreditorCollective : DatevPurpose.DebtorCollective));
        }

        foreach (var amount in document.Amounts.Where(a => a.Gross != 0m))
        {
            if (plan.Find(purpose, amount.TaxCase, amount.Percent, amount.CostCategory, document.InputTax, out var gap) is { } target)
            {
                Add(purpose, amount.Gross, target, amount.TaxCase, amount.Percent);
            }
            else
            {
                Gap(gap.Code, gap.Slot);
            }
        }

        if (document.Rounding != 0m)
        {
            if (plan.Plain(DatevPurpose.Rounding) is { } account)
            {
                Add(DatevPurpose.Rounding, document.Rounding, new DatevTarget(account, string.Empty), null, 0m);
            }
            else
            {
                Gap(DatevGapCode.AccountMissing, new DatevSlot(DatevPurpose.Rounding));
            }
        }

        // what a missing account keeps out is said already
        if (gaps.Count == 0 && (bookings.Sum(b => b.Signed) != (purchase ? -document.Total : document.Total) || bookings.Any(b => !Fits(b.Amount))))
        {
            Gap(DatevGapCode.SumDiffers, null);
        }

        return new DatevOutcome(gaps.Count == 0 ? bookings : [], gaps, []);

        void Add(DatevPurpose of, decimal amount, DatevTarget target, string? taxCase, decimal percent)
        {
            var (destination, rate) = taxCase is null ? (string.Empty, null) : DestinationOf(document.Destination, taxCase, percent);
            bookings.Add(new DatevBooking
            {
                RecordId = document.Id, Kind = document.Kind, Purpose = of, Amount = Math.Abs(amount), Debit = amount > 0m != purchase, Currency = document.Currency, Account = document.Party,
                Contra = target.Account, TaxKey = target.TaxKey, Date = document.Date, Reference = DatevText.Reference(document.Number), CounterOf = DatevText.Reference(document.CounterOf),
                Text = DatevText.Fit(document.Text, DatevText.BookingTextLength), Destination = destination, DestinationPercent = rate, TaxDay = document.TaxDay == document.Date ? null : document.TaxDay,
            });
        }
    }

    /// <summary>
    /// The bookings of a payment: the money per document and what of it belongs to none, cash discount and write-offs per tax case and rate, a dunning fee. What only moves an open amount from one document
    /// to another (an offset, the rest of an earlier payment) moves no money and is no booking.
    /// </summary>
    public static DatevOutcome Payment(DatevPayment payment, DatevAccountPlan plan)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(plan);
        var supplier = payment.Kind == DatevRecordKind.SupplierPayment;
        List<DatevBooking> bookings = [];
        List<DatevGap> gaps = [];
        List<(DatevPurpose, decimal)> left = [];
        var first = payment.Lines.Select(l => l.Number).FirstOrDefault(n => !string.IsNullOrEmpty(n));
        void Gap(DatevGapCode code, DatevSlot? slot) => gaps.Add(new DatevGap(code, slot, payment.Id, payment.Kind, first));

        if (payment.Amount != 0m)
        {
            if (plan.Plain(DatevPurpose.Money, payment.Method) is { } money)
            {
                var allocated = payment.Lines.Where(l => l.Part == DatevPaymentPart.Money).ToList();
                foreach (var line in allocated.Where(l => l.Amount != 0m))
                {
                    Money(money, line.Amount, line.Number, line.Party);
                }

                // money that belongs to no document yet, or came back from it
                Money(money, payment.Amount - allocated.Sum(l => l.Amount), null, null);
                if (bookings.Sum(b => b.Signed) != (supplier ? -payment.Amount : payment.Amount))
                {
                    Gap(DatevGapCode.SumDiffers, null);
                }
            }
            else
            {
                Gap(DatevGapCode.AccountMissing, new DatevSlot(DatevPurpose.Money, PaymentMethod: payment.Method));
            }
        }

        foreach (var line in payment.Lines.Where(l => l.Part != DatevPaymentPart.Money && l.Amount != 0m))
        {
            if (line.Taxes.Sum(t => t.Gross) != line.Amount)
            {
                Gap(DatevGapCode.SumDiffers, null);
                continue;
            }

            var purpose = line.Part == DatevPaymentPart.WriteOff ? DatevPurpose.WriteOff : supplier ? DatevPurpose.DiscountReceived : DatevPurpose.DiscountGranted;
            if (purpose != DatevPurpose.WriteOff && plan.TaxDifferences(line.Taxes.Select(t => new DatevAmount(t.TaxCase, t.Percent, t.Gross, Tax: t.Tax)), payment.InputTax).Any(d => !d.IsRounding))
            {
                // the cash discount of a document whose tax does not fit its rate
                left.Add((purpose, line.Amount));
                continue;
            }

            foreach (var part in line.Taxes.Where(t => t.Gross != 0m))
            {
                if (plan.Find(purpose, part.TaxCase, part.Percent, null, payment.InputTax, out var gap) is { } target)
                {
                    var (destination, rate) = supplier ? (string.Empty, null) : DestinationOf(line.Destination, part.TaxCase, part.Percent);
                    Add(purpose, line.Party ?? payment.Party, target.Account, part.Gross > 0m == supplier, part.Gross, line.Number, target.TaxKey, destination, rate);
                }
                else if (purpose == DatevPurpose.WriteOff && gap.Code == DatevGapCode.AccountMissing)
                {
                    left.Add((purpose, part.Gross));
                }
                else
                {
                    Gap(gap.Code, gap.Slot);
                }
            }
        }

        if (left.Any(l => l.Item1 == DatevPurpose.WriteOff))
        {
            // a write-off goes out whole or not at all: it is exported once
            bookings.RemoveAll(b => b.Kind == DatevRecordKind.WriteOff);
            left = [.. left.Where(l => l.Item1 != DatevPurpose.WriteOff), (DatevPurpose.WriteOff, payment.Lines.Where(l => l.Part == DatevPaymentPart.WriteOff).Sum(l => l.Amount))];
        }

        if (payment.Fee != 0m)
        {
            // the money came in with the payment it belongs to and is owed to the customer until the fee takes it
            if (plan.Plain(DatevPurpose.Fee) is { } fee)
            {
                Add(DatevPurpose.Fee, payment.Party, fee, payment.Fee > 0m, payment.Fee, null, string.Empty, string.Empty, null);
            }
            else
            {
                left.Add((DatevPurpose.Fee, payment.Fee));
            }
        }

        if (bookings.Any(b => b.Account.Length == 0 || b.Contra.Length == 0))
        {
            Gap(DatevGapCode.AccountMissing, new DatevSlot(supplier ? DatevPurpose.CreditorCollective : DatevPurpose.DebtorCollective));
        }

        if (gaps.Count == 0 && bookings.Any(b => !Fits(b.Amount)))
        {
            Gap(DatevGapCode.SumDiffers, null);
        }

        return new DatevOutcome(gaps.Count == 0 ? bookings : [], gaps, left);

        void Money(string account, decimal amount, string? number, string? party)
        {
            if (amount != 0m)
            {
                Add(DatevPurpose.Money, account, party ?? payment.Party, amount > 0m != supplier, amount, number, string.Empty, string.Empty, null);
            }
        }

        void Add(DatevPurpose purpose, string account, string contra, bool debit, decimal amount, string? number, string key, string destination, decimal? rate) => bookings.Add(new DatevBooking
        {
            RecordId = payment.Id, Kind = purpose == DatevPurpose.WriteOff ? DatevRecordKind.WriteOff : payment.Kind, Purpose = purpose, Amount = Math.Abs(amount), Debit = debit, Currency = payment.Currency,
            Account = account, Contra = contra, TaxKey = key, Date = payment.Date, Reference = DatevText.Reference(number), Text = DatevText.Fit(payment.PaidOn is { } paid ? DatevText.Paid(paid) + " " + payment.Text : payment.Text, DatevText.BookingTextLength),
            Destination = destination, DestinationPercent = rate,
        });
    }

    /// <summary>The documents that would have the same number in the file as another one although their own differ.</summary>
    public static IReadOnlyList<DatevGap> SameNumbers(IEnumerable<DatevDocument> documents) =>
    [
        .. documents.GroupBy(d => (d.Kind, DatevText.Reference(d.Number).ToUpperInvariant())).Where(g => g.Skip(1).Any())
            .SelectMany(g => g).Select(d => new DatevGap(DatevGapCode.NumberTwice, null, d.Id, d.Kind, d.Number)),
    ];

    /// <summary>
    /// The files of an export: a month each, as DATEV advises (https://developer.datev.de/de/file-formats/details/datev-format/format-description). So a file never lies in two fiscal years, and the
    /// day of a booking, which has no year, is clear. A month with more bookings than a file holds has several.
    /// </summary>
    /// <param name="bookings">The bookings of the period.</param>
    /// <param name="from">The first day of the period.</param>
    /// <param name="to">The last day.</param>
    /// <param name="fiscalYearStartMonth">The month the fiscal year starts in, 1 to 12.</param>
    /// <param name="max">The most bookings of a file.</param>
    public static IReadOnlyList<DatevBatch> Batches(IEnumerable<DatevBooking> bookings, DateOnly from, DateOnly to, int fiscalYearStartMonth, int max = ExtfWriter.MaxBookings)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        return
        [
            .. bookings.GroupBy(b => new DateOnly(b.Date.Year, b.Date.Month, 1)).OrderBy(g => g.Key).SelectMany(month =>
            {
                var last = month.Key.AddMonths(1).AddDays(-1);
                return month.Chunk(max).Select((part, index) => new DatevBatch(
                    month.Key < from ? from : month.Key, last > to ? to : last, FiscalYearStart(month.Key, fiscalYearStartMonth), index + 1, part));
            }),
        ];
    }

    /// <summary>The first day of the fiscal year <paramref name="day"/> is in.</summary>
    /// <param name="day">The day.</param>
    /// <param name="startMonth">The month it starts in, 1 to 12.</param>
    public static DateOnly FiscalYearStart(DateOnly day, int startMonth) => new(day.Month >= startMonth ? day.Year : day.Year - 1, startMonth, 1);

    private static bool Fits(decimal amount) => amount <= ExtfWriter.MaxAmount && decimal.Round(amount, 2) == amount;

    /// <summary>
    /// The columns of the EU: country and VAT ID of the customer for what goes into the recapitulative statement, country and rate for a distance sale taxed where it goes.
    /// </summary>
    private static (string Destination, decimal? Percent) DestinationOf(DatevDestination? destination, string taxCase, decimal percent) => taxCase switch
    {
        TaxCaseKeys.IntraEuSupply or TaxCaseKeys.EuService when ExtfWriter.VatIdOf(destination?.VatId) is { } vat => (vat.Country + vat.Number, null),
        TaxCaseKeys.Oss when destination?.Country is { Length: 2 } country => (country.ToUpperInvariant() is "GR" ? "EL" : country.ToUpperInvariant(), percent),
        _ => (string.Empty, null),
    };
}
