using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>The records of some days through the contracts of their modules.</summary>
internal sealed record DatevRecords(
    IReadOnlyList<IssuedInvoiceDto> Invoices, IReadOnlyList<ApprovedPurchaseInvoiceDto> Purchases, IReadOnlyList<ReceivedPaymentDto> Payments, IReadOnlyList<SupplierPaymentDto> SupplierPayments)
{
    public IReadOnlyCollection<Guid> Ids =>
        [.. Invoices.Select(i => i.Invoice.AppId).Concat(Purchases.Select(p => p.Id)).Concat(Payments.Select(p => p.Id)).Concat(SupplierPayments.Select(p => p.Id))];

    /// <summary>The records and whatever they take back, pay or use up: what may stand on an account already.</summary>
    public IEnumerable<Guid> Related =>
        Ids.Concat(Invoices.Select(i => i.Invoice.CounterOfAppId).Concat(Purchases.Select(p => p.CounterOfId)).Concat(Payments.SelectMany(p => new[] { p.ReversesId, p.OriginId })).Concat(SupplierPayments.SelectMany(p => new[] { p.ReversesId, p.OffsetWithId })).OfType<Guid>())
            .Concat(Payments.SelectMany(p => p.Allocations).Select(a => a.DocumentAppId)).Concat(SupplierPayments.Select(p => p.InvoiceId));
}

/// <summary>Something that is in no booking of the file.</summary>
/// <param name="Code">Why; <see cref="Transfer"/> for an amount that belongs from one personal account to another.</param>
/// <param name="RecordId">The record.</param>
/// <param name="Number">Its number, or those of the documents it joins.</param>
/// <param name="Date">Its day.</param>
/// <param name="Partner">The customer or supplier.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Currency">Its currency.</param>
/// <param name="Debit">Of a transfer: the account it goes to the debit of; null when the contact has none yet.</param>
/// <param name="Credit">Of a transfer: the account it goes to the credit of.</param>
internal sealed record DatevLeftOut(string Code, Guid RecordId, string? Number, DateOnly Date, string? Partner, decimal Amount, string Currency, string? Debit = null, string? Credit = null)
{
    /// <summary>Two personal accounts of one contact do not balance without somebody moving it.</summary>
    public const string Transfer = "transfer";

    /// <summary>The tax does not fit the rate.</summary>
    public const string Tax = "tax";
}

/// <summary>A paper that belongs to the file.</summary>
internal sealed record DatevPaper(string Name, Guid DocumentId, bool HasXml, Guid? FileId);

/// <summary>What the export makes of one record now.</summary>
internal sealed record DatevDecision(DatevSource Source, Guid Id, string? Number)
{
    public DatevOutcome Outcome { get; init; } = new([], [], []);

    /// <summary>An earlier export has all of it.</summary>
    public bool IsExported { get; init; }

    /// <summary>What it adds to the sum of its source.</summary>
    public decimal Total { get; init; }

    /// <summary>The document as it is booked; null for a payment and for a document that stays out.</summary>
    public DatevDocument? Document { get; init; }

    public DatevPaper? Paper { get; init; }

    /// <summary>Its paper should be there and is not.</summary>
    public bool WithoutPaper { get; init; }

    public IReadOnlyList<DatevLeftOut> LeftOut { get; init; } = [];

    /// <summary>What an export notes as taken.</summary>
    public IReadOnlyList<DatevRecordKind> Takes { get; init; } = [];

    /// <summary>The personal account it stands on; null for none of its own.</summary>
    public string? Party { get; init; }

    /// <summary>Whether there is something to export, or something missing for it.</summary>
    public bool IsWaiting => Outcome.Bookings.Count > 0 || Outcome.Gaps.Count > 0;
}

/// <summary>
/// The one place that says what is still to be exported of a record, for the period of an export and for the days before it. What an earlier export has of a record is not booked again, and whatever
/// belongs to an exported document follows it to its personal account, whichever account the contact would get now.
/// </summary>
internal sealed class DatevJudge
{
    private readonly DatevBook _book;
    private readonly PartyBook _parties;
    private readonly string _currency;
    private readonly bool _again;
    private readonly DatevRecords _records;
    private readonly HashSet<(DatevRecordKind Kind, Guid Id)> _before;
    private readonly Dictionary<Guid, string> _accounts;
    private readonly Dictionary<Guid, DatevDestination> _destinations;
    private readonly Dictionary<(Guid Reversal, Guid Document), decimal> _late;

    private DatevJudge(
        DatevBook book, PartyBook parties, string currency, bool again, DatevRecords records, HashSet<(DatevRecordKind, Guid)> before, Dictionary<Guid, string> accounts, Dictionary<Guid, DatevDestination> destinations,
        Dictionary<(Guid, Guid), decimal> late) =>
        (_book, _parties, _currency, _again, _records, _before, _accounts, _destinations, _late) = (book, parties, currency, again, records, before, accounts, destinations, late);

    /// <summary>Whether an earlier export has this of a record.</summary>
    public bool Has(DatevRecordKind kind, Guid id) => _before.Contains((kind, id));

    /// <param name="scope">The module.</param>
    /// <param name="book">The settings and accounts.</param>
    /// <param name="parties">The personal accounts of now.</param>
    /// <param name="records">The records.</param>
    /// <param name="again">Take what was exported once more.</param>
    /// <param name="ct">The cancellation.</param>
    public static async Task<DatevJudge> CreateAsync(TaxScope scope, DatevBook book, PartyBook parties, DatevRecords records, bool again, CancellationToken ct)
    {
        var ids = records.Ids;
        HashSet<(DatevRecordKind, Guid)> before = ids.Count == 0
            ? []
            : [.. (await scope.Db.DatevExportItem.AsNoTracking().Where(i => !i.Repeat && ids.Contains(i.RecordAppId)).Select(i => new { i.Kind, i.RecordAppId }).ToListAsync(ct)).Select(i => (i.Kind, i.RecordAppId))];
        return new DatevJudge(
            book, parties, (await scope.CompanyAsync(ct)).Currency, again, records, before, await AccountsAsync(scope, book, records, ct), await DestinationsAsync(scope, records, ct), await LateAsync(scope, records, ct));
    }

    /// <summary>The records one after another, documents before payments.</summary>
    public IEnumerable<DatevDecision> Decide() =>
        _records.Invoices.Select(Invoice).Concat(_records.Purchases.Select(Purchase)).Concat(_records.Payments.Select(Payment)).Concat(_records.SupplierPayments.Select(SupplierPayment));

    // ------------------------------------------------------------------------------------------------------------- documents

    private DatevDecision Invoice(IssuedInvoiceDto issued)
    {
        var invoice = issued.Invoice;
        var decision = new DatevDecision(DatevSource.Invoices, invoice.AppId, invoice.Number);
        if (!_again && Has(DatevRecordKind.Invoice, invoice.AppId))
        {
            return decision with { IsExported = true };
        }

        if (!Own(invoice.Currency))
        {
            return decision with { LeftOut = [new DatevLeftOut("currency", invoice.AppId, invoice.Number, invoice.InvoiceDate, invoice.ContactName, invoice.Payable, invoice.Currency)] };
        }

        var document = new DatevDocument
        {
            Id = invoice.AppId, Kind = DatevRecordKind.Invoice, Number = invoice.Number ?? string.Empty, CounterOf = invoice.CounterOfNumber, Date = invoice.InvoiceDate,
            TaxDay = _book.Setting.TaxDayColumns ? issued.TaxDay : invoice.InvoiceDate, PartyDay = invoice.CounterOfDate ?? invoice.InvoiceDate, Text = invoice.ContactName, Currency = invoice.Currency, Total = invoice.Payable, Rounding = invoice.Rounding,
            Amounts = [.. invoice.Taxes.Select(t => new DatevAmount(t.TaxCase, t.Percent, t.Gross, Tax: t.Tax, Lines: invoice.Lines.Count(l => l.TaxCase == t.TaxCase && l.TaxPercent == t.Percent)))],
            Destination = new DatevDestination(issued.CustomerCountry, issued.CustomerVatId),
        };
        return Book(
            decision, document, () => AccountOf(invoice.AppId, invoice.CounterOfAppId) ?? _parties.Of(invoice.ContactAppId, DatevRole.Debtor, invoice.ContactName), invoice.ContactName,
            new DatevPaper(DatevText.Reference(document.Number), document.Id, issued.EInvoiceFormat != EInvoiceFormat.None, null), false);
    }

    private DatevDecision Purchase(ApprovedPurchaseInvoiceDto invoice)
    {
        var decision = new DatevDecision(DatevSource.SupplierInvoices, invoice.Id, invoice.Number);
        if (!_again && Has(DatevRecordKind.SupplierInvoice, invoice.Id))
        {
            return decision with { IsExported = true };
        }

        if (!Own(invoice.Currency))
        {
            return decision with { LeftOut = [new DatevLeftOut("currency", invoice.Id, invoice.Number, invoice.InvoiceDate, invoice.SupplierName, invoice.Payable, invoice.Currency)] };
        }

        var document = new DatevDocument
        {
            Id = invoice.Id, Kind = DatevRecordKind.SupplierInvoice, Number = invoice.Number ?? string.Empty, CounterOf = invoice.CounterOfNumber, Date = invoice.InvoiceDate,
            TaxDay = _book.Setting.TaxDayColumns ? invoice.TaxDay : invoice.InvoiceDate, PartyDay = invoice.CounterOfDate ?? invoice.InvoiceDate, InputTax = _book.InputTax(invoice.TaxDay), Text = string.Join(' ', invoice.ExternalNumber, invoice.SupplierName), Currency = invoice.Currency,

            // what was paid before the invoice came is no part of it: the invoice is owed whole
            Total = invoice.Gross + invoice.Rounding, Rounding = invoice.Rounding,
            Amounts =
            [
                .. invoice.Costs.Select(c => new DatevAmount(
                    c.TaxCase, c.Percent, c.Gross, c.CostCategory ?? string.Empty, c.Tax, invoice.Lines.Count(l => l.TaxCase == c.TaxCase && l.TaxPercent == c.Percent && l.CostCategory == c.CostCategory))),
            ],
        };

        // written by hand it has no paper; what the company itself takes back never has one
        var paper = invoice.OriginalFileId is { } original ? new DatevPaper(DatevText.Reference(document.Number), document.Id, false, original) : null;
        decision = Book(
            decision, document, () => AccountOf(invoice.Id, invoice.CounterOfId) ?? _parties.Of(invoice.SupplierId, DatevRole.Creditor, invoice.SupplierName), invoice.SupplierName, paper,
            paper is null && invoice.CounterOfDate is null);
        return invoice.Prepaid == 0m || decision.Document is null ? decision
            : decision with { LeftOut = [new DatevLeftOut("prepaid", invoice.Id, invoice.Number, invoice.InvoiceDate, invoice.SupplierName, invoice.Prepaid, invoice.Currency)] };
    }

    /// <summary>Books a document. The account is asked for only when there is something to book: a contact gets its number for good.</summary>
    private DatevDecision Book(DatevDecision decision, DatevDocument document, Func<string> party, string? partner, DatevPaper? paper, bool withoutPaper)
    {
        var outcome = DatevRules.Document(document, _book.Plan);
        if (outcome.LeftOut.Count > 0)
        {
            // booked by hand, so not exported: neither its account nor its paper is of this file
            return decision with { LeftOut = [new DatevLeftOut(DatevLeftOut.Tax, document.Id, document.Number, document.Date, partner, document.Total, document.Currency)] };
        }

        if (outcome.Gaps.Count > 0)
        {
            document = document with { Party = party() };
            outcome = DatevRules.Document(document, _book.Plan);
            if (document.Party.Length > 0)
            {
                _accounts[document.Id] = document.Party;
            }
        }

        return decision with
        {
            Outcome = outcome, Total = document.Total, Document = document, Paper = paper, WithoutPaper = withoutPaper, Takes = [document.Kind], Party = document.Party.Length > 0 ? document.Party : null,
        };
    }

    // ------------------------------------------------------------------------------------------------------------- payments

    private DatevDecision Payment(ReceivedPaymentDto payment)
    {
        var number = payment.Allocations.Select(a => a.DocumentNumber).FirstOrDefault(n => n is not null);
        var decision = new DatevDecision(DatevSource.Payments, payment.Id, number);
        var writesOff = payment.Allocations.Any(a => a.Kind == AllocationKind.WriteOff && a.Amount != 0m);
        var (paid, wrote) = (!_again && Has(DatevRecordKind.Payment, payment.Id), !_again && Has(DatevRecordKind.WriteOff, payment.Id));
        if (paid && (!writesOff || wrote))
        {
            return decision with { IsExported = true };
        }

        if (!Own(payment.Currency))
        {
            return payment.Amount == 0m ? decision
                : decision with { LeftOut = [new DatevLeftOut("currency", payment.Id, number, payment.Date, payment.ContactName, payment.Amount, payment.Currency)] };
        }

        // what a payment took with it that had gone to a document later came in with its rest: the money goes back from that account
        var rest = AccountOf(payment.OriginId ?? payment.ReversesId) ?? _parties.Now(payment.ContactAppId, DatevRole.Debtor);
        List<DatevPaymentLine> lines = [];
        foreach (var a in payment.Allocations.Where(a => a.Kind != AllocationKind.Offset && (a.Kind == AllocationKind.WriteOff ? !wrote : !paid)))
        {
            var line = new DatevPaymentLine(
                a.Kind switch { AllocationKind.Payment => DatevPaymentPart.Money, AllocationKind.WriteOff => DatevPaymentPart.WriteOff, _ => DatevPaymentPart.Discount },
                a.DocumentNumber, a.Amount, a.Taxes, _destinations.GetValueOrDefault(a.DocumentAppId), AccountOf(a.DocumentAppId));
            if (a.Kind == AllocationKind.Payment && rest is not null && rest != line.Party && _late.TryGetValue((payment.Id, a.DocumentAppId), out var late))
            {
                lines.Add(line with { Amount = -late, Party = rest });
                line = line with { Amount = a.Amount + late };
            }

            lines.Add(line);
        }

        // a rest that was written off goes out when there is an account for it, maybe later than the payment itself
        var (outcome, party) = Pay(
            new DatevPayment
            {
                Id = payment.Id, Kind = DatevRecordKind.Payment, Date = payment.Date, Amount = paid ? 0m : payment.Amount, Fee = paid ? 0m : payment.Fee, Method = payment.Method ?? string.Empty,
                Text = string.Join(' ', payment.ContactName, payment.Reference), PaidOn = payment.PaidOn, Currency = payment.Currency,
                Lines = lines,
            },
            AccountOf(payment.Id, payment.ReversesId, payment.OriginId), payment.ContactAppId, payment.ContactName);
        if (party is not null)
        {
            _accounts[payment.Id] = party;
        }

        List<DatevRecordKind> takes = [];

        // whatever is in the file never goes out again; a fee nothing was booked of waits for its account, a cash discount alone for its document
        if (!paid && (outcome.Bookings.Any(b => b.Kind == DatevRecordKind.Payment) || outcome.LeftOut.All(l => l.Purpose == DatevPurpose.WriteOff)))
        {
            takes.Add(DatevRecordKind.Payment);
        }

        if (writesOff && !wrote && outcome.LeftOut.All(l => l.Purpose != DatevPurpose.WriteOff))
        {
            takes.Add(DatevRecordKind.WriteOff);
        }

        return decision with
        {
            Outcome = outcome, Total = paid ? 0m : payment.Amount, Takes = takes, Party = party,
            LeftOut =
            [
                .. outcome.LeftOut.Select(l => new DatevLeftOut(CodeOf(l.Purpose), payment.Id, number, payment.Date, payment.ContactName, l.Amount, payment.Currency)),
                .. paid ? [] : Transfers(MovesOf(payment, rest), payment.Id, payment.Date, payment.ContactName, payment.Currency),
            ],
        };
    }

    /// <summary>What a payment does to personal accounts beside its money: an amount is what the account is credited with.</summary>
    private IEnumerable<(string? Account, decimal Amount, string? Number)> MovesOf(ReceivedPaymentDto payment, string? rest)
    {
        var now = _parties.Now(payment.ContactAppId, DatevRole.Debtor);
        foreach (var a in payment.Allocations)
        {
            var account = AccountOf(a.DocumentAppId) ?? now;
            if (a.Kind == AllocationKind.Offset)
            {
                yield return (account, a.Amount, a.DocumentNumber);
            }
            else if (a.Kind == AllocationKind.Payment)
            {
                // from the rest of an earlier payment to the document, or back
                var moved = payment.Amount == 0m ? a.Amount : -_late.GetValueOrDefault((payment.Id, a.DocumentAppId));
                yield return (account, moved, a.DocumentNumber);
                yield return (rest, -moved, a.DocumentNumber);
            }
        }
    }

    /// <summary>
    /// What somebody has to move so that the accounts agree with MatBiz: one line per pair of accounts, none while everything stands on the same one. It is not booked: a new account of an old
    /// customer is a matter between the company and its tax adviser.
    /// </summary>
    private static IEnumerable<DatevLeftOut> Transfers(IEnumerable<(string? Account, decimal Amount, string? Number)> moves, Guid id, DateOnly date, string? partner, string currency)
    {
        var accounts = moves.GroupBy(m => m.Account ?? string.Empty, StringComparer.Ordinal).Select(g => (Account: g.Key, Open: g.Sum(m => m.Amount), Numbers: g.Select(m => m.Number).OfType<string>().ToList()))
            .Where(g => g.Open != 0m).OrderBy(g => g.Account, StringComparer.Ordinal).ToList();
        var credits = new Queue<(string Account, decimal Open, List<string> Numbers)>(accounts.Where(a => a.Open > 0m));
        foreach (var debit in accounts.Where(a => a.Open < 0m))
        {
            for (var open = -debit.Open; open > 0m && credits.TryDequeue(out var credit);)
            {
                var amount = Math.Min(open, credit.Open);
                yield return new DatevLeftOut(DatevLeftOut.Transfer, id, string.Join(" / ", debit.Numbers.Intersect(credit.Numbers) is var both && both.Any() ? both : debit.Numbers.Concat(credit.Numbers).Distinct()),
                    date, partner, amount, currency, debit.Account.Length > 0 ? debit.Account : null, credit.Account.Length > 0 ? credit.Account : null);
                open -= amount;
                if (credit.Open > amount)
                {
                    credits.Enqueue(credit with { Open = credit.Open - amount });
                }
            }
        }
    }

    private DatevDecision SupplierPayment(SupplierPaymentDto payment)
    {
        var decision = new DatevDecision(DatevSource.SupplierPayments, payment.Id, payment.InvoiceNumber);
        if (!_again && Has(DatevRecordKind.SupplierPayment, payment.Id))
        {
            return decision with { IsExported = true };
        }

        if (!Own(payment.Currency))
        {
            return payment.Amount == 0m ? decision
                : decision with { LeftOut = [new DatevLeftOut("currency", payment.Id, payment.InvoiceNumber, payment.Date, payment.SupplierName, payment.Amount, payment.Currency)] };
        }

        var account = AccountOf(payment.InvoiceId);
        var (outcome, party) = Pay(
            new DatevPayment
            {
                Id = payment.Id, Kind = DatevRecordKind.SupplierPayment, Date = payment.Date, Amount = payment.Amount, Method = payment.Method ?? string.Empty, InputTax = _book.InputTax(payment.Date),
                Text = string.Join(' ', payment.ExternalNumber, payment.SupplierName), PaidOn = payment.PaidOn, Currency = payment.Currency,
                Lines =
                [
                    new DatevPaymentLine(DatevPaymentPart.Money, payment.InvoiceNumber, payment.Amount, [], Party: account),
                    new DatevPaymentLine(DatevPaymentPart.Discount, payment.InvoiceNumber, payment.CashDiscount, payment.DiscountTaxes, Party: account),
                ],
            },
            AccountOf(payment.Id, payment.ReversesId), payment.SupplierId, payment.SupplierName);
        return decision with
        {
            Outcome = outcome, Total = payment.Amount, Takes = outcome.Bookings.Count > 0 || outcome.LeftOut.Count == 0 ? [DatevRecordKind.SupplierPayment] : [], Party = party,
            LeftOut =
            [
                .. outcome.LeftOut.Select(l => new DatevLeftOut(CodeOf(l.Purpose), payment.Id, payment.InvoiceNumber, payment.Date, payment.SupplierName, l.Amount, payment.Currency)),
                .. Transfers(MovesOf(payment), payment.Id, payment.Date, payment.SupplierName, payment.Currency),
            ],
        };
    }

    /// <summary>An offset with a supplier has a record at each of its documents: the one with the smaller id speaks for both.</summary>
    private IEnumerable<(string? Account, decimal Amount, string? Number)> MovesOf(SupplierPaymentDto payment)
    {
        if (payment.Offset == 0m || payment.OffsetWithId is not { } other || payment.InvoiceId.CompareTo(other) > 0)
        {
            return [];
        }

        var now = _parties.Now(payment.SupplierId, DatevRole.Creditor);
        return
        [
            (AccountOf(payment.InvoiceId) ?? now, -payment.Offset, payment.InvoiceNumber),
            (AccountOf(other) ?? now, payment.Offset, _records.SupplierPayments.FirstOrDefault(p => p.InvoiceId == other)?.InvoiceNumber),
        ];
    }

    /// <summary>
    /// Books a payment. What is booked of it decides whether the contact needs an account of its own: an offset alone moves nothing, and a payment of exported documents stands on theirs.
    /// </summary>
    private (DatevOutcome Outcome, string? Party) Pay(DatevPayment payment, string? known, Guid? contact, string? name)
    {
        var (role, purpose) = payment.Kind == DatevRecordKind.Payment ? (DatevRole.Debtor, DatevPurpose.DebtorCollective) : (DatevRole.Creditor, DatevPurpose.CreditorCollective);
        var outcome = DatevRules.Payment(payment, _book.Plan);
        if (outcome.Gaps.All(g => g.Slot?.Purpose != purpose))
        {
            return (outcome, null);
        }

        var party = known ?? _parties.Of(contact, role, name);
        return (DatevRules.Payment(payment with { Party = party }, _book.Plan), party.Length > 0 ? party : null);
    }

    private static string CodeOf(DatevPurpose purpose) => purpose switch { DatevPurpose.WriteOff => "write_off", DatevPurpose.Fee => "fee", _ => DatevLeftOut.Tax };

    private bool Own(string of) => string.Equals(of, _currency, StringComparison.OrdinalIgnoreCase);

    /// <summary>The account the first of these records stands on that has one.</summary>
    private string? AccountOf(params ReadOnlySpan<Guid?> records)
    {
        foreach (var record in records)
        {
            if (record is { } id && _accounts.TryGetValue(id, out var account))
            {
                return account;
            }
        }

        return null;
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>The personal accounts the records, and what they belong to, were exported on. A credit note that is not exported yet stands where its invoice stands.</summary>
    private static async Task<Dictionary<Guid, string>> AccountsAsync(TaxScope scope, DatevBook book, DatevRecords records, CancellationToken ct)
    {
        var digits = book.Setting.AccountLength + 1;
        var accounts = await ReadAsync([.. records.Related.Distinct()]);
        var known = records.Ids.ToHashSet();
        List<Guid> credits =
        [
            .. records.Payments.SelectMany(p => p.Allocations).Where(a => a.DocumentType == InvoicingDocuments.CreditNote).Select(a => a.DocumentAppId)
                .Concat(records.SupplierPayments.Where(p => p.TypeId == PurchasingDocuments.CreditNote).Select(p => p.InvoiceId)).Distinct().Where(id => !accounts.ContainsKey(id) && !known.Contains(id)),
        ];
        if (credits.Count > 0)
        {
            var originals = (await scope.Documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.CreditNote, PurchasingDocuments.CreditNote], Ids: credits), ct))
                .Where(d => d.CounterOfId is not null).ToDictionary(d => d.Id, d => d.CounterOfId!.Value);
            var theirs = await ReadAsync([.. originals.Values.Distinct()]);
            foreach (var (credit, original) in originals)
            {
                if (theirs.TryGetValue(original, out var account))
                {
                    accounts[credit] = account;
                }
            }
        }

        return accounts;

        async Task<Dictionary<Guid, string>> ReadAsync(List<Guid> ids)
        {
            Dictionary<Guid, string> read = [];
            if (ids.Count > 0)
            {
                foreach (var item in await scope.Db.DatevExportItem.AsNoTracking().Where(i => !i.Repeat && i.Account != null && ids.Contains(i.RecordAppId)).Select(i => new { i.RecordAppId, i.Account }).ToListAsync(ct))
                {
                    // the accounts may have become longer since: DATEV adds the zeros too
                    if (DatevAccountPlan.Fit(item.Account!, digits) is { } account)
                    {
                        read[item.RecordAppId] = account;
                    }
                }
            }

            return read;
        }
    }

    /// <summary>What a reversal takes back that did not come with the payment but went to a document later, out of its rest: the reversal names both as one.</summary>
    private static async Task<Dictionary<(Guid Reversal, Guid Document), decimal>> LateAsync(TaxScope scope, DatevRecords records, CancellationToken ct)
    {
        var reversals = records.Payments.Where(p => p.ReversesId is not null && p.Amount != 0m).ToList();
        var documents = reversals.SelectMany(p => p.Allocations).Where(a => a.Kind == AllocationKind.Payment).Select(a => a.DocumentAppId).Distinct().ToList();
        if (documents.Count == 0)
        {
            return [];
        }

        var all = await scope.Services.GetRequiredService<IReceivablesReader>().PaymentsOfAsync(documents, ct);
        var back = all.Select(p => p.ReversesId).OfType<Guid>().ToHashSet();
        var later = all.Where(p => p.Kind == PaymentKind.Allocation && p.OriginId is not null && p.ReversesId is null && !back.Contains(p.Id)).ToLookup(p => p.OriginId!.Value);
        return reversals.SelectMany(r => later[r.ReversesId!.Value].SelectMany(p => p.Allocations).Where(a => a.Kind == AllocationKind.Payment).Select(a => (Key: (r.Id, a.DocumentAppId), a.Amount)))
            .GroupBy(a => a.Key).ToDictionary(g => g.Key, g => g.Sum(a => a.Amount));
    }

    /// <summary>Where the invoices went whose cash discount belongs into the columns of the EU; the invoice itself may lie in another month.</summary>
    private static async Task<Dictionary<Guid, DatevDestination>> DestinationsAsync(TaxScope scope, DatevRecords records, CancellationToken ct)
    {
        var ids = records.Payments.SelectMany(p => p.Allocations).Where(a => a.Taxes.Any(t => t.TaxCase is TaxCaseKeys.IntraEuSupply or TaxCaseKeys.EuService or TaxCaseKeys.Oss)).Select(a => a.DocumentAppId).Distinct().ToList();
        return ids.Count == 0 ? [] : (await scope.Services.GetRequiredService<IInvoiceReader>().FindAsync(ids, ct)).ToDictionary(i => i.Invoice.AppId, i => new DatevDestination(i.CustomerCountry, i.CustomerVatId));
    }
}
