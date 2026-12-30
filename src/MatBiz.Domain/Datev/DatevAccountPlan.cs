using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Datev;

/// <summary>What is wrong with an account of the assignment.</summary>
public enum DatevAccountError
{
    None,

    /// <summary>The place does not exist: a purpose without what it needs, or with more than it takes.</summary>
    SlotInvalid,

    /// <summary>Not digits only, or not as long as the accounts of the company.</summary>
    AccountInvalid,

    /// <summary>Not one to four digits.</summary>
    KeyInvalid,

    /// <summary>An automatic account or a tax key says how something is taxed, so the place has to name the tax case and its rate.</summary>
    RateMissing,

    /// <summary>An automatic account takes no key.</summary>
    KeyAndAutomatic,
}

/// <summary>Where an amount goes: the account and the tax key.</summary>
/// <param name="Account">The account.</param>
/// <param name="TaxKey">The key with four digits; empty for none.</param>
public sealed record DatevTarget(string Account, string TaxKey);

/// <summary>
/// The accounts of a company and which one an amount goes to. The most exact row wins; at purchases one that names the tax case wins over one that names the cost category only. It never guesses: what no
/// row fits has no account, and a taxed amount whose key nobody knows has none either.
/// </summary>
public sealed class DatevAccountPlan
{
    private readonly Dictionary<DatevSlot, DatevAccountRow> _rows;
    private readonly TaxProfile _profile;

    /// <param name="rows">The accounts.</param>
    /// <param name="profile">The tax cases of the company.</param>
    public DatevAccountPlan(IEnumerable<DatevAccountRow> rows, TaxProfile profile)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(profile);
        _rows = rows.ToDictionary(r => r.Slot);
        _profile = profile;
    }

    /// <summary>The account of a place that knows no tax: money, collective accounts, rounding, fees; null for none.</summary>
    public string? Plain(DatevPurpose purpose, string? method = null) =>
        _rows.GetValueOrDefault(new DatevSlot(purpose, PaymentMethod: purpose == DatevPurpose.Money ? method ?? string.Empty : null))?.Account;

    /// <summary>The places whose amounts all go to one account.</summary>
    /// <param name="number">The number of the account.</param>
    /// <param name="length">How many digits the accounts of the books have; those of customers and suppliers have one more.</param>
    public IReadOnlyList<DatevSlot> PlacesOf(string number, int length) =>
        [.. _rows.Values.Where(r => Fit(r.Account, length + (IsPersonal(r.Slot.Purpose) ? 1 : 0)) == number).Select(r => r.Slot)];

    /// <summary>Where an amount of a tax case and rate goes.</summary>
    /// <param name="purpose">Sales, purchases, cash discount or write-offs.</param>
    /// <param name="caseKey">The tax case.</param>
    /// <param name="percent">The rate.</param>
    /// <param name="category">The cost category at a purchase; empty for none.</param>
    /// <param name="inputTax">Whether the company took the tax of a supplier off when the record counted.</param>
    /// <param name="gap">What is missing when there is no target.</param>
    public DatevTarget? Find(DatevPurpose purpose, string caseKey, decimal percent, string? category, DatevInputTax inputTax, out (DatevGapCode Code, DatevSlot? Slot) gap)
    {
        ArgumentNullException.ThrowIfNull(caseKey);
        var taxCase = _profile.Case(caseKey);
        if (inputTax == DatevInputTax.Unknown && percent != 0m && IsDeductible(caseKey))
        {
            gap = (DatevGapCode.InputTaxUnclear, null);
            return null;
        }

        var noInputTax = inputTax != DatevInputTax.Deducted;
        if (noInputTax && IsDeductible(caseKey))
        {
            // the tax on the invoice is part of the price: an account or key that takes it off would be wrong
            (caseKey, percent, taxCase) = (TaxCaseKeys.InputNone, 0m, _profile.Case(TaxCaseKeys.InputNone));
        }

        var isExpense = purpose == DatevPurpose.Expense;
        category = isExpense ? category ?? string.Empty : null;
        decimal? named = taxCase?.RateRule is TaxRateRule.None or TaxRateRule.Destination ? null : percent;
        gap = (DatevGapCode.AccountMissing, isExpense && taxCase?.SelfAssessed != true ? new DatevSlot(purpose, CostCategory: category) : new DatevSlot(purpose, caseKey, named));
        DatevSlot[] order = isExpense
            ? [new(purpose, caseKey, percent, category), new(purpose, caseKey, null, category), new(purpose, caseKey, percent), new(purpose, caseKey), new(purpose, CostCategory: category)]
            : [new(purpose, caseKey, percent), new(purpose, caseKey), new(purpose)];
        if (order.Select(_rows.GetValueOrDefault).FirstOrDefault(r => r is not null) is not { } row)
        {
            return null;
        }

        var key = KeyOf(row, taxCase, percent);
        if (key is not null && !(noInputTax && taxCase?.SelfAssessed == true && !row.Confirmed))
        {
            return new DatevTarget(row.Account, key);
        }

        // a row of its own for the case and rate can say it; for a category the row that names all three
        gap = (DatevGapCode.KeyMissing, isExpense && taxCase?.SelfAssessed != true ? new DatevSlot(purpose, caseKey, named, category) : new DatevSlot(purpose, caseKey, named));
        return null;
    }

    /// <summary>Whether a supplier billed the tax of <paramref name="caseKey"/> and a company that is no small business takes it off.</summary>
    public bool IsDeductible(string caseKey) => _profile.Case(caseKey) is { Direction: TaxDirection.Input, SelfAssessed: false } && caseKey != TaxCaseKeys.InputNone;

    /// <summary>
    /// The tax a document states against the one DATEV works out of its bookings (amount and rate), per tax case and rate, where the two are not the same. Rounding per line gives a few cents; more
    /// means that the tax does not fit the rate.
    /// </summary>
    public IReadOnlyList<DatevTaxDifference> TaxDifferences(IEnumerable<DatevAmount> amounts, DatevInputTax inputTax)
    {
        ArgumentNullException.ThrowIfNull(amounts);
        return
        [
            .. amounts.Where(a => a.Tax is not null && a.Percent != 0m && _profile.Case(a.TaxCase)?.SelfAssessed != true && (inputTax == DatevInputTax.Deducted || !IsDeductible(a.TaxCase)))
                .GroupBy(a => (a.TaxCase, a.Percent))
                .Select(g => (g.Key.TaxCase, g.Key.Percent, Lines: g.Sum(a => a.Lines), Difference: g.Sum(a => a.Tax!.Value - Rounding.Commercial(a.Gross * a.Percent / (100m + a.Percent)))))
                .Where(g => g.Difference != 0m)
                .Select(g => new DatevTaxDifference(g.TaxCase, g.Percent, g.Difference, Math.Abs(g.Difference) <= Math.Max(0.02m, 0.01m * g.Lines))),
        ];
    }

    /// <summary>What is wrong with <paramref name="row"/> for accounts of <paramref name="length"/> digits.</summary>
    public static DatevAccountError Check(DatevAccountRow row, TaxProfile profile, int length)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(profile);
        var slot = row.Slot;
        var taxed = slot.Purpose is DatevPurpose.Revenue or DatevPurpose.Expense or DatevPurpose.DiscountGranted or DatevPurpose.DiscountReceived or DatevPurpose.WriteOff;
        var input = slot.Purpose is DatevPurpose.Expense or DatevPurpose.DiscountReceived;
        var taxCase = slot.CaseKey is null ? null : profile.Case(slot.CaseKey);
        if ((slot.CaseKey is not null && (!taxed || taxCase is null || taxCase.Direction == TaxDirection.Input != input))
            || (slot.Percent is not null && (slot.CaseKey is null || slot.Percent is < 0m or > 100m))
            || (slot.CostCategory is not null && slot.Purpose != DatevPurpose.Expense)
            || (slot.PaymentMethod is not null != (slot.Purpose == DatevPurpose.Money))
            || (slot.Purpose == DatevPurpose.Revenue && slot.CaseKey is null)
            || (slot.Purpose == DatevPurpose.Expense && slot.CostCategory is null && taxCase?.SelfAssessed != true))
        {
            return DatevAccountError.SlotInvalid;
        }

        var digits = length + (IsPersonal(slot.Purpose) ? 1 : 0);
        if (row.Account.Length != digits || !row.Account.All(char.IsAsciiDigit) || row.Account.All(c => c == '0'))
        {
            return DatevAccountError.AccountInvalid;
        }

        if (string.IsNullOrEmpty(row.TaxKey) && !row.Automatic)
        {
            return DatevAccountError.None;
        }

        if (row.Automatic && !string.IsNullOrEmpty(row.TaxKey))
        {
            return DatevAccountError.KeyAndAutomatic;
        }

        if (!row.Automatic && (row.TaxKey!.Length > 4 || !row.TaxKey.All(char.IsAsciiDigit)))
        {
            return DatevAccountError.KeyInvalid;
        }

        // of a distance sale the file names country and rate itself
        return taxCase is null || (slot.Percent is null && taxCase.RateRule is not (TaxRateRule.None or TaxRateRule.Destination)) ? DatevAccountError.RateMissing : DatevAccountError.None;
    }

    /// <summary>Whether it is an account of customers or suppliers: one digit longer than the others.</summary>
    public static bool IsPersonal(DatevPurpose purpose) => purpose is DatevPurpose.DebtorCollective or DatevPurpose.CreditorCollective;

    /// <summary>
    /// An account for accounts of another length: zeros are added at its end, or taken away there. Null when it does not end with enough of them.
    /// </summary>
    public static string? Fit(string account, int digits)
    {
        ArgumentNullException.ThrowIfNull(account);
        return account.Length <= digits ? account.PadRight(digits, '0') : account[digits..].All(c => c == '0') ? account[..digits] : null;
    }

    /// <summary>The key with four digits; empty for none, null when there has to be one and nobody knows it.</summary>
    private static string? KeyOf(DatevAccountRow row, TaxCase? taxCase, decimal percent)
    {
        if (row.Automatic)
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(row.TaxKey))
        {
            return row.TaxKey.PadLeft(4, '0');
        }

        return percent == 0m || taxCase is { RateRule: TaxRateRule.None } ? string.Empty : taxCase?.DatevKey(percent)?.PadLeft(4, '0');
    }
}
