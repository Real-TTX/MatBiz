namespace MatBiz.Domain.Payments;

/// <summary>A dunning level as a company set it up (V-10).</summary>
/// <param name="Level">Its place, from 1.</param>
/// <param name="DaysAfter">The days after the due date for the first level, after the letter before for every other one.</param>
/// <param name="Fee">The fee of a letter of this level.</param>
/// <param name="ChargeInterest">Whether its letter asks for interest.</param>
/// <param name="PaymentDays">The days to pay the letter gives.</param>
public sealed record DunningStep(int Level, int DaysAfter, decimal Fee = 0m, bool ChargeInterest = false, int PaymentDays = 7);

/// <summary>
/// The rules of the dunning run (V-10): when an item is due for its next level, what of it is asked for, and the interest. Nothing here decides that a
/// letter goes out: a person confirms what these rules propose. Rate, fees and levels are what the company entered; the rules know no law.
/// </summary>
public static class DunningRules
{
    /// <summary>The most levels a company has.</summary>
    public const int MaxLevels = 9;

    /// <summary>
    /// The level an item is due for on <paramref name="asOf"/>: the one after <paramref name="level"/>, when its days have passed since the due date (no
    /// letter yet) or since the letter before, and the days to pay that letter gave are over. Null when the item is not overdue, the days are not over, or it
    /// has the last level.
    /// </summary>
    /// <param name="asOf">The day of the run.</param>
    /// <param name="dueDate">The day the item is due; null never is.</param>
    /// <param name="level">The level it has; zero for none.</param>
    /// <param name="lastLetter">The day of its last letter; null for none.</param>
    /// <param name="steps">The levels of the company, in any order.</param>
    public static DunningStep? Next(DateOnly asOf, DateOnly? dueDate, int level, DateOnly? lastLetter, IEnumerable<DunningStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var all = steps.ToList();
        if (dueDate is not { } due || asOf <= due || all.Where(s => s.Level > level).MinBy(s => s.Level) is not { } next)
        {
            return null;
        }

        var days = Math.Max(0, next.DaysAfter);
        if (level > 0 && lastLetter is { } letter && letter > due)
        {
            var toPay = all.FirstOrDefault(s => s.Level == level)?.PaymentDays ?? -1;
            return asOf >= letter.AddDays(Math.Max(days, toPay + 1)) ? next : null;
        }

        return asOf >= due.AddDays(days) ? next : null;
    }

    /// <summary>
    /// What is asked for of every item once the credit of the contact is taken off: the credit goes to the first item first (the oldest due), and an item
    /// it covers is asked for with nothing.
    /// </summary>
    /// <param name="open">What is open of the overdue items, the oldest due first.</param>
    /// <param name="credit">What the company owes the contact (above zero).</param>
    public static IReadOnlyList<decimal> Deduct(IReadOnlyList<decimal> open, decimal credit)
    {
        ArgumentNullException.ThrowIfNull(open);
        var left = Math.Max(0m, credit);
        var asked = new List<decimal>(open.Count);
        foreach (var amount in open)
        {
            var taken = Math.Min(left, Math.Max(0m, amount));
            left -= taken;
            asked.Add(amount - taken);
        }

        return asked;
    }

    /// <summary>Whether <paramref name="amount"/> is worth a letter: above zero and at least <paramref name="minimum"/>.</summary>
    public static bool IsWorth(decimal amount, decimal minimum) => amount > 0m && amount >= minimum;

    /// <summary>The interest on <paramref name="open"/> at <paramref name="percent"/> a year for <paramref name="days"/> days of 365, to the cent.</summary>
    /// <exception cref="OverflowException">The amounts are at the limit of <see cref="decimal"/>.</exception>
    public static decimal Interest(decimal open, decimal percent, int days) =>
        open <= 0m || percent <= 0m || days <= 0 ? 0m : Rounding.Commercial(open * percent / 100m * days / 365m);
}
