using System.Globalization;
using System.Text.Json.Serialization;

namespace MatBiz.Domain.Accounting;

/// <summary>What an account is. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LedgerAccountType>))]
public enum LedgerAccountType
{
    /// <summary>What the company has: money, claims, input tax.</summary>
    Asset,

    /// <summary>What it owes: suppliers, VAT.</summary>
    Liability,

    /// <summary>What belongs to its owners.</summary>
    Equity,

    /// <summary>What it earns.</summary>
    Revenue,

    /// <summary>What it spends.</summary>
    Expense,
}

/// <summary>Where an entry of the journal comes from. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EntrySource>))]
public enum EntrySource
{
    /// <summary>A person wrote it.</summary>
    Manual,

    /// <summary>MatBiz made it of a record.</summary>
    Automatic,
}

/// <summary>What an amount means for the VAT. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LedgerTaxRole>))]
public enum LedgerTaxRole
{
    /// <summary>The net amount of sales.</summary>
    SaleBase,

    /// <summary>The tax the company owes: of its sales, and of purchases it taxes itself.</summary>
    SaleTax,

    /// <summary>The net amount of purchases.</summary>
    PurchaseBase,

    /// <summary>The tax it takes off.</summary>
    PurchaseTax,
}

/// <summary>The VAT an amount or an account belongs to.</summary>
/// <param name="Role">What the amount is.</param>
/// <param name="TaxCase">The key of the tax case.</param>
/// <param name="Percent">The rate; null for every rate of the case.</param>
public sealed record LedgerTax(LedgerTaxRole Role, string TaxCase, decimal? Percent = null)
{
    private const char Between = '~';

    /// <summary>It as one word for an address or a form: <c>SaleTax~taxable~19</c>. <see cref="Parse"/> reads it.</summary>
    public string Key => string.Join(Between, Role.ToString(), TaxCase, Percent?.ToString("0.##", CultureInfo.InvariantCulture));

    /// <summary>Whether it is an amount of tax, and not what the tax is on.</summary>
    public bool IsTax => Role is LedgerTaxRole.SaleTax or LedgerTaxRole.PurchaseTax;

    /// <summary>What a <see cref="Key"/> names; null for anything else.</summary>
    public static LedgerTax? Parse(string? key)
    {
        var parts = key?.Split(Between) ?? [];
        if (parts.Length != 3 || !Enum.TryParse<LedgerTaxRole>(parts[0], out var role) || parts[0] != role.ToString() || parts[1].Length == 0)
        {
            return null;
        }

        if (parts[2].Length == 0)
        {
            return new LedgerTax(role, parts[1]);
        }

        return decimal.TryParse(parts[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var percent) && percent is >= 0m and <= 100m ? new LedgerTax(role, parts[1], percent) : null;
    }
}

/// <summary>The two sides of a line: one of them is above zero, the other one zero.</summary>
public readonly record struct LedgerSides(decimal Debit, decimal Credit)
{
    /// <summary>The amount with a sign: above zero on the debit side.</summary>
    public decimal Signed => Debit - Credit;

    /// <summary>The sides of an amount with a sign: an amount below zero stands on the credit side, never with its sign.</summary>
    public static LedgerSides Of(decimal signed) => signed >= 0m ? new LedgerSides(signed, 0m) : new LedgerSides(0m, -signed);
}

/// <summary>What is wrong with the lines of an entry.</summary>
public enum LedgerProblem
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>Fewer than two lines.</summary>
    TooFewLines,

    /// <summary>A line with both sides.</summary>
    BothSides,

    /// <summary>A line without an amount.</summary>
    NoAmount,

    /// <summary>An amount below zero: it belongs on the other side.</summary>
    Negative,

    /// <summary>An amount finer than a cent.</summary>
    TooFine,

    /// <summary>An amount that is too large to be kept.</summary>
    TooLarge,

    /// <summary>Debit and credit are not the same.</summary>
    NotBalanced,
}

/// <summary>
/// The rules of double entry (E-11): an entry has at least two lines, each on one side and never below zero, and both sides come to the same. An entry is never changed: what was wrong is undone by
/// one with the sides swapped.
/// </summary>
public static class Ledger
{
    /// <summary>The largest amount of a line: what <c>numeric(18,2)</c> holds with room for the sums.</summary>
    public const decimal MaxAmount = 999_999_999_999.99m;

    /// <summary>What is wrong with one line for itself.</summary>
    public static LedgerProblem Problem(LedgerSides line) =>
        line.Debit < 0m || line.Credit < 0m ? LedgerProblem.Negative
        : line.Debit != 0m && line.Credit != 0m ? LedgerProblem.BothSides
        : line.Debit == 0m && line.Credit == 0m ? LedgerProblem.NoAmount
        : decimal.Round(line.Debit, 2) != line.Debit || decimal.Round(line.Credit, 2) != line.Credit ? LedgerProblem.TooFine
        : line.Debit > MaxAmount || line.Credit > MaxAmount ? LedgerProblem.TooLarge
        : LedgerProblem.None;

    /// <summary>What is wrong with the lines of an entry, and the line it is about; the index is null for all of them together.</summary>
    public static (LedgerProblem Problem, int? Line) Check(IReadOnlyList<LedgerSides> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        for (var i = 0; i < lines.Count; i++)
        {
            if (Problem(lines[i]) is not LedgerProblem.None and var problem)
            {
                return (problem, i);
            }
        }

        return lines.Count < 2 ? (LedgerProblem.TooFewLines, null) : Difference(lines) != 0m ? (LedgerProblem.NotBalanced, null) : (LedgerProblem.None, null);
    }

    /// <summary>Debit less credit: what an entry lacks on the credit side, or below zero on the debit side.</summary>
    public static decimal Difference(IEnumerable<LedgerSides> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Sum(l => l.Signed);
    }

    /// <summary>The balance of an account as people read it: what an asset or an expense has more on the debit side, every other one on the credit side.</summary>
    public static decimal Balance(LedgerAccountType type, decimal debit, decimal credit) => IsDebit(type) ? debit - credit : credit - debit;

    /// <summary>Whether an account of <paramref name="type"/> grows on the debit side.</summary>
    public static bool IsDebit(LedgerAccountType type) => type is LedgerAccountType.Asset or LedgerAccountType.Expense;

    /// <summary>Whether an account of <paramref name="type"/> belongs to the result of a year: it starts every year at zero.</summary>
    public static bool IsResult(LedgerAccountType type) => type is LedgerAccountType.Revenue or LedgerAccountType.Expense;

    /// <summary>The line that undoes <paramref name="line"/>: the sides swapped.</summary>
    public static LedgerSides Reverse(LedgerSides line) => new(line.Credit, line.Debit);

    /// <summary>The order of accounts: the ledger first, then the longer numbers of customers and suppliers.</summary>
    public static int CompareAccounts(string? one, string? other)
    {
        var length = (one?.Length ?? 0).CompareTo(other?.Length ?? 0);
        return length != 0 ? length : string.CompareOrdinal(one, other);
    }

    /// <summary>
    /// The day an entry is booked on. A month whose books are closed takes nothing any more: what comes late goes to the first day after it.
    /// </summary>
    /// <param name="day">The day of the document.</param>
    /// <param name="closedUntil">The last day that is closed; null for none.</param>
    public static DateOnly OpenDay(DateOnly day, DateOnly? closedUntil) => closedUntil is { } closed && day <= closed ? closed.AddDays(1) : day;
}
