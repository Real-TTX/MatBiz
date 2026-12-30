using System.Text.Json.Serialization;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Accounting;

/// <summary>Why a record, or a part of it, is not booked. Stored and sent as text; an older record keeps its reason, so none is ever renamed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LedgerGapCode>))]
public enum LedgerGapCode
{
    /// <summary>There is no account for something; the key is a <see cref="DatevSlot"/>.</summary>
    AccountMissing,

    /// <summary>There is no account for a tax; the key is a <see cref="LedgerTax"/>.</summary>
    TaxAccountMissing,

    /// <summary>The account of DATEV has no tax key; the key is a <see cref="DatevSlot"/>.</summary>
    KeyMissing,

    /// <summary>The company is a small business now, and nobody kept whether it took input tax off then.</summary>
    InputTaxUnclear,

    /// <summary>The amounts of the record do not add up.</summary>
    SumDiffers,

    /// <summary>The record is in another currency than the books.</summary>
    Currency,

    /// <summary>A rest with tax in it was written off: whether the tax falls is decided by a person.</summary>
    WriteOffTax,

    /// <summary>Something was paid before the supplier invoice came: nobody says from which account.</summary>
    Prepaid,

    /// <summary>Sales under the margin scheme: their tax is in the margin, not on the invoice.</summary>
    MarginTax,

    /// <summary>A shift with practice receipts.</summary>
    Practice,

    /// <summary>Cash that was put into a till or taken out, or that differs from what was counted.</summary>
    TillCash,

    /// <summary>Something was paid at a till with a voucher: whether it was sold there or given away decides the account.</summary>
    TillVoucher,

    /// <summary>The accounts for DATEV go by another chart than the books: the same number means something else there.</summary>
    ChartDiffers,

    /// <summary>The account is switched off or was deleted; the key is its number.</summary>
    AccountClosed,

    /// <summary>A person undid the entry.</summary>
    Reversed,

    /// <summary>The company books by hand, and its month was to be closed.</summary>
    AutoPostOff,
}

/// <summary>What keeps a part of a record out of the journal.</summary>
/// <param name="Code">Why.</param>
/// <param name="Key">What is missing: a place of the accounts or a number; null for something else.</param>
public sealed record LedgerGap(LedgerGapCode Code, string? Key = null);

/// <summary>A line an entry will have.</summary>
/// <param name="Account">The number of the account.</param>
/// <param name="Amount">The amount with a sign: above zero on the debit side.</param>
/// <param name="Type">What the account is when the chart does not have it yet.</param>
/// <param name="Tax">The VAT the amount belongs to; null for none.</param>
/// <param name="IsParty">Whether it is the account of the customer or supplier.</param>
/// <param name="Slot">The place of the accounts the number comes from; null for an account of a tax.</param>
public sealed record LedgerPosting(string Account, decimal Amount, LedgerAccountType Type, LedgerTax? Tax = null, bool IsParty = false, DatevSlot? Slot = null);

/// <summary>What the rules made of a record or a part of it: lines that come to zero together, or what is missing. Neither means that there is nothing to book.</summary>
public sealed record LedgerOutcome(IReadOnlyList<LedgerPosting> Lines, IReadOnlyList<LedgerGap> Gaps)
{
    /// <summary>Nothing to book.</summary>
    public static LedgerOutcome Nothing { get; } = new([], []);

    /// <summary>One reason.</summary>
    public static LedgerOutcome Of(LedgerGapCode code, string? key = null) => new([], [new LedgerGap(code, key)]);
}

/// <summary>An amount of a document at one tax case and rate, at a purchase per cost category too, with its sign.</summary>
public sealed record LedgerAmount(string TaxCase, decimal Percent, decimal Net, decimal Tax, decimal SelfAssessedTax = 0m, string? CostCategory = null);

/// <summary>An issued or approved document as the rules take it; one that takes another one back has amounts below zero.</summary>
public sealed record LedgerDocument
{
    /// <summary>Whether a supplier billed it.</summary>
    public bool Purchase { get; init; }

    /// <summary>The account of the customer or supplier.</summary>
    public string Party { get; init; } = string.Empty;

    /// <summary>What it adds up to.</summary>
    public decimal Total { get; init; }

    /// <summary>What of it is the rounding of the amount to pay.</summary>
    public decimal Rounding { get; init; }

    /// <summary>Whether the tax on a purchase is taken off.</summary>
    public DatevInputTax InputTax { get; init; }

    public IReadOnlyList<LedgerAmount> Amounts { get; init; } = [];
}

/// <summary>What a line of a payment is.</summary>
public enum LedgerPaymentPart
{
    /// <summary>Money for a document, or a rest of an earlier payment that goes to it.</summary>
    Money,

    /// <summary>Cash discount.</summary>
    Discount,

    /// <summary>An amount that goes against another document.</summary>
    Offset,
}

/// <summary>What a payment did to one document.</summary>
/// <param name="Part">What.</param>
/// <param name="Party">The account the document is booked on.</param>
/// <param name="Amount">How much of the document it settles, with its sign.</param>
/// <param name="Taxes">Cash discount per tax case and rate.</param>
public sealed record LedgerPaymentLine(LedgerPaymentPart Part, string Party, decimal Amount, IReadOnlyList<TaxPart>? Taxes = null);

/// <summary>A payment of a customer or to a supplier as the rules take it.</summary>
public sealed record LedgerPayment
{
    /// <summary>Whether a supplier is paid.</summary>
    public bool Supplier { get; init; }

    /// <summary>The money: above zero when a customer paid or a supplier was paid, below when it went back, zero when none moved.</summary>
    public decimal Amount { get; init; }

    /// <summary>The method; empty for none.</summary>
    public string Method { get; init; } = string.Empty;

    /// <summary>The account for what belongs to no document.</summary>
    public string Party { get; init; } = string.Empty;

    /// <summary>Whether the tax in a cash discount of a supplier was taken off.</summary>
    public DatevInputTax InputTax { get; init; }

    public IReadOnlyList<LedgerPaymentLine> Lines { get; init; } = [];
}

/// <summary>A closed shift of a till as the rules take it.</summary>
/// <param name="Money">What was paid per method.</param>
/// <param name="Amounts">What was sold per tax case and rate.</param>
/// <param name="Rounding">What rounding to the coins of the country added.</param>
public sealed record LedgerTill(IReadOnlyList<(string Method, decimal Amount)> Money, IReadOnlyList<LedgerAmount> Amounts, decimal Rounding);

/// <summary>
/// Which lines a record gives in the journal (E-11). The accounts are those of DATEV (S-02), found by the same rows and the same rules, so journal and export name the same ones; only the accounts of the
/// taxes are the journal's own, for DATEV works the tax out itself. The tax is the one that stands on the document, never worked out again. What cannot be booked for certain is a gap, never a guess, and
/// the lines of a record always come to zero together.
/// </summary>
/// <param name="accounts">The accounts of DATEV.</param>
/// <param name="profile">The tax cases of the company.</param>
/// <param name="taxAccount">The account of a tax; null for none.</param>
public sealed class LedgerRules(DatevAccountPlan accounts, TaxProfile profile, Func<LedgerTax, string?> taxAccount)
{
    /// <summary>The lines of an invoice or credit note of either side.</summary>
    public LedgerOutcome Document(LedgerDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var lines = new Lines();
        lines.Party(document.Party, document.Purchase, document.Purchase ? -document.Total : document.Total);
        foreach (var amount in document.Amounts)
        {
            if (document.Purchase)
            {
                Cost(lines, amount, document.InputTax);
            }
            else
            {
                Sale(lines, amount);
            }
        }

        Round(lines, document.Purchase ? document.Rounding : -document.Rounding);
        return lines.Outcome();
    }

    /// <summary>
    /// The lines of a payment without what it wrote off and without a dunning fee (<see cref="WriteOff"/>, <see cref="Fee"/>). What belongs to no document stays with the customer or supplier; what
    /// only goes from one document to another gives no lines while both are booked on the same account.
    /// </summary>
    public LedgerOutcome Payment(LedgerPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        var lines = new Lines();

        // a customer who pays owes less, a supplier who is paid is owed less
        var owed = payment.Supplier ? 1m : -1m;
        if (payment.Amount != 0m)
        {
            var slot = new DatevSlot(DatevPurpose.Money, PaymentMethod: payment.Method);
            lines.Add(accounts.Plain(DatevPurpose.Money, payment.Method), slot, LedgerAccountType.Asset, -owed * payment.Amount);
        }

        foreach (var line in payment.Lines.Where(l => l.Part != LedgerPaymentPart.Discount))
        {
            lines.Party(line.Party, payment.Supplier, owed * line.Amount);
        }

        lines.Party(payment.Party, payment.Supplier, owed * (payment.Amount - payment.Lines.Where(l => l.Part == LedgerPaymentPart.Money).Sum(l => l.Amount)));
        foreach (var line in payment.Lines.Where(l => l.Part == LedgerPaymentPart.Discount))
        {
            lines.Party(line.Party, payment.Supplier, owed * line.Amount);
            foreach (var part in line.Taxes ?? [])
            {
                if (payment.Supplier)
                {
                    DiscountReceived(lines, part, payment.InputTax);
                }
                else
                {
                    DiscountGranted(lines, part);
                }
            }
        }

        return lines.Outcome();
    }

    /// <summary>
    /// The lines of a rest that was written off. One with tax in it is not booked: whether and when the tax falls is decided by a person, as in the VAT return (S-01). Under the margin scheme the tax is
    /// in the margin, and no document states it.
    /// </summary>
    /// <param name="party">The account of the customer.</param>
    /// <param name="parts">The rest per tax case and rate, with its sign.</param>
    public LedgerOutcome WriteOff(string party, IReadOnlyList<TaxPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Any(p => p.Tax != 0m || (p.TaxCase == TaxCaseKeys.Margin && p.Gross != 0m)))
        {
            return LedgerOutcome.Of(LedgerGapCode.WriteOffTax);
        }

        var lines = new Lines();
        foreach (var part in parts)
        {
            lines.Party(party, false, -part.Gross);
            Find(lines, DatevPurpose.WriteOff, part.TaxCase, part.Percent, null, DatevInputTax.Deducted, LedgerAccountType.Expense, part.Gross, null);
        }

        return lines.Outcome();
    }

    /// <summary>The lines of the cents that are left when several credit notes, each of them rounded for itself, took an invoice back: nobody owes them.</summary>
    /// <param name="party">The account of the customer.</param>
    /// <param name="rest">What the invoice and its credit notes come to together.</param>
    public LedgerOutcome Rest(string party, decimal rest)
    {
        var lines = new Lines();
        lines.Party(party, false, -rest);
        Round(lines, rest);
        return lines.Outcome();
    }

    /// <summary>The lines of a dunning fee: its money came in with a payment and is owed to the customer until the fee takes it.</summary>
    public LedgerOutcome Fee(string party, decimal fee)
    {
        var lines = new Lines();
        lines.Party(party, false, fee);
        lines.Add(accounts.Plain(DatevPurpose.Fee), new DatevSlot(DatevPurpose.Fee), LedgerAccountType.Revenue, -fee);
        return lines.Outcome();
    }

    /// <summary>The lines of a shift of a till: what was paid against what was sold.</summary>
    public LedgerOutcome Till(LedgerTill till)
    {
        ArgumentNullException.ThrowIfNull(till);
        var lines = new Lines();
        foreach (var (method, amount) in till.Money)
        {
            lines.Add(accounts.Plain(DatevPurpose.Money, method), new DatevSlot(DatevPurpose.Money, PaymentMethod: method), LedgerAccountType.Asset, amount);
        }

        foreach (var amount in till.Amounts)
        {
            Sale(lines, amount);
        }

        Round(lines, -till.Rounding);
        return lines.Outcome();
    }

    private void Sale(Lines lines, LedgerAmount amount)
    {
        Find(lines, DatevPurpose.Revenue, amount.TaxCase, amount.Percent, null, DatevInputTax.Deducted, LedgerAccountType.Revenue, -amount.Net, LedgerTaxRole.SaleBase);
        Tax(lines, LedgerTaxRole.SaleTax, amount.TaxCase, amount.Percent, -amount.Tax);
    }

    private void Cost(Lines lines, LedgerAmount amount, DatevInputTax inputTax) =>
        Bought(lines, DatevPurpose.Expense, LedgerAccountType.Expense, amount.TaxCase, amount.Percent, amount.CostCategory ?? string.Empty, amount.Net, amount.Tax, amount.SelfAssessedTax, inputTax);

    /// <summary>A cash discount of a supplier lowers what was bought and its tax, also the one the company owes itself (section 17 UStG).</summary>
    private void DiscountReceived(Lines lines, TaxPart part, DatevInputTax inputTax) => Bought(
        lines, DatevPurpose.DiscountReceived, LedgerAccountType.Expense, part.TaxCase, part.Percent, null, -part.Net, -part.Tax,
        profile.Case(part.TaxCase)?.SelfAssessed == true ? -TaxMath.Tax(part.Net, part.Percent) : 0m, inputTax);

    private void DiscountGranted(Lines lines, TaxPart part)
    {
        Find(lines, DatevPurpose.DiscountGranted, part.TaxCase, part.Percent, null, DatevInputTax.Deducted, LedgerAccountType.Revenue, part.Net, LedgerTaxRole.SaleBase);
        Tax(lines, LedgerTaxRole.SaleTax, part.TaxCase, part.Percent, part.Tax);
    }

    private void Bought(
        Lines lines, DatevPurpose purpose, LedgerAccountType type, string taxCase, decimal percent, string? category, decimal net, decimal tax, decimal selfAssessed, DatevInputTax inputTax)
    {
        if (net == 0m && tax == 0m && selfAssessed == 0m)
        {
            return;
        }

        // who takes no tax off has it in the price, also the one it owes itself
        var deducts = inputTax == DatevInputTax.Deducted && (profile.Case(taxCase)?.SelfAssessed == true || accounts.IsDeductible(taxCase));
        if (inputTax == DatevInputTax.Unknown && selfAssessed != 0m)
        {
            lines.Gap(LedgerGapCode.InputTaxUnclear);
            return;
        }

        Find(
            lines, purpose, taxCase, percent, category, inputTax, type, deducts ? net : net + tax + selfAssessed,
            deducts || selfAssessed != 0m ? LedgerTaxRole.PurchaseBase : null, deducts ? null : net);
        if (deducts)
        {
            Tax(lines, LedgerTaxRole.PurchaseTax, taxCase, percent, tax + selfAssessed);
        }

        Tax(lines, LedgerTaxRole.SaleTax, taxCase, percent, -selfAssessed);
    }

    private void Round(Lines lines, decimal amount) =>
        lines.Add(accounts.Plain(DatevPurpose.Rounding), new DatevSlot(DatevPurpose.Rounding), LedgerAccountType.Expense, amount);

    /// <param name="lines">The lines.</param>
    /// <param name="purpose">What the account is for.</param>
    /// <param name="taxCase">The tax case.</param>
    /// <param name="percent">The rate.</param>
    /// <param name="category">The cost category at a purchase.</param>
    /// <param name="inputTax">Whether the tax of a supplier is taken off.</param>
    /// <param name="type">What the account is when it is new.</param>
    /// <param name="amount">What is booked.</param>
    /// <param name="role">What it means for the VAT.</param>
    /// <param name="taxBase">What of the amount the tax is on, when it is not all of it.</param>
    private void Find(
        Lines lines, DatevPurpose purpose, string taxCase, decimal percent, string? category, DatevInputTax inputTax, LedgerAccountType type, decimal amount, LedgerTaxRole? role, decimal? taxBase = null)
    {
        if (amount == 0m)
        {
            return;
        }

        if (accounts.Find(purpose, taxCase, percent, category, inputTax, out var gap) is not { } target)
        {
            lines.Gap(
                gap.Code switch { DatevGapCode.KeyMissing => LedgerGapCode.KeyMissing, DatevGapCode.InputTaxUnclear => LedgerGapCode.InputTaxUnclear, _ => LedgerGapCode.AccountMissing }, gap.Slot?.Key);
            return;
        }

        var slot = new DatevSlot(purpose, taxCase, percent, purpose == DatevPurpose.Expense ? category : null);
        var tax = role is { } of ? new LedgerTax(of, taxCase, percent) : null;
        if (tax is not null && taxBase is { } part && part != amount)
        {
            lines.Add(target.Account, slot, type, part, tax);
            lines.Add(target.Account, slot, type, amount - part);
            return;
        }

        lines.Add(target.Account, slot, type, amount, tax);
    }

    private void Tax(Lines lines, LedgerTaxRole role, string taxCase, decimal percent, decimal amount)
    {
        if (amount == 0m)
        {
            return;
        }

        var tax = new LedgerTax(role, taxCase, percent);
        if (taxAccount(tax) is { } account)
        {
            lines.Tax(account, role == LedgerTaxRole.SaleTax ? LedgerAccountType.Liability : LedgerAccountType.Asset, amount, tax);
        }
        else
        {
            lines.Gap(LedgerGapCode.TaxAccountMissing, tax.Key);
        }
    }

    /// <summary>Collects the lines of an entry: what goes to the same account for the same reason is one line.</summary>
    private sealed class Lines
    {
        private readonly List<LedgerPosting> _lines = [];
        private readonly List<LedgerGap> _gaps = [];

        public void Party(string account, bool supplier, decimal amount)
        {
            var slot = new DatevSlot(supplier ? DatevPurpose.CreditorCollective : DatevPurpose.DebtorCollective);
            if (amount != 0m && account.Length == 0)
            {
                Gap(LedgerGapCode.AccountMissing, slot.Key);
                return;
            }

            Put(new LedgerPosting(account, amount, supplier ? LedgerAccountType.Liability : LedgerAccountType.Asset, IsParty: true, Slot: slot));
        }

        public void Add(string? account, DatevSlot slot, LedgerAccountType type, decimal amount, LedgerTax? tax = null)
        {
            if (amount != 0m && account is null)
            {
                Gap(LedgerGapCode.AccountMissing, slot.Key);
                return;
            }

            Put(new LedgerPosting(account ?? string.Empty, amount, type, tax, Slot: slot));
        }

        public void Tax(string account, LedgerAccountType type, decimal amount, LedgerTax tax) => Put(new LedgerPosting(account, amount, type, tax));

        public void Gap(LedgerGapCode code, string? key = null)
        {
            var gap = new LedgerGap(code, key);
            if (!_gaps.Contains(gap))
            {
                _gaps.Add(gap);
            }
        }

        public LedgerOutcome Outcome()
        {
            if (_gaps.Count > 0)
            {
                return new LedgerOutcome([], _gaps);
            }

            var lines = _lines.Where(l => l.Amount != 0m).ToList();
            return lines.Count == 0 ? LedgerOutcome.Nothing
                : lines.Sum(l => l.Amount) != 0m || lines.Exists(l => Ledger.Problem(LedgerSides.Of(l.Amount)) != LedgerProblem.None) ? LedgerOutcome.Of(LedgerGapCode.SumDiffers)
                : new LedgerOutcome(lines, []);
        }

        private void Put(LedgerPosting line)
        {
            var at = _lines.FindIndex(l => l.Account == line.Account && l.Tax == line.Tax && l.IsParty == line.IsParty);
            if (at < 0)
            {
                _lines.Add(line);
            }
            else
            {
                _lines[at] = _lines[at] with { Amount = _lines[at].Amount + line.Amount };
            }
        }
    }
}
