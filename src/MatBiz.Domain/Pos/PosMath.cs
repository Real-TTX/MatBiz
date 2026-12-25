using System.Text.Json.Serialization;

namespace MatBiz.Domain.Pos;

/// <summary>How a part of a sale is paid. A fixed list: change and the money in the drawer hang on it. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TenderKind>))]
public enum TenderKind
{
    /// <summary>Notes and coins: the only kind that gives change.</summary>
    Cash = 0,

    /// <summary>A card, booked at a terminal beside the till.</summary>
    Card = 1,

    /// <summary>A voucher of the shop.</summary>
    Voucher = 2,

    /// <summary>Anything else.</summary>
    Other = 3,
}

/// <summary>What a row of the sales is. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TillSaleKind>))]
public enum TillSaleKind
{
    /// <summary>Goods for money.</summary>
    Sale = 0,

    /// <summary>The counter receipt of a sale: goods and money go back.</summary>
    Cancellation = 1,
}

/// <summary>Where a shift stands. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TillShiftState>))]
public enum TillShiftState
{
    /// <summary>It takes sales.</summary>
    Open = 0,

    /// <summary>Its cash was counted; it never changes again.</summary>
    Closed = 1,
}

/// <summary>Which way cash moves without a sale. Stored and sent as text.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CashMoveKind>))]
public enum CashMoveKind
{
    /// <summary>Money is put into the drawer.</summary>
    Deposit = 0,

    /// <summary>Money is taken out of it.</summary>
    Withdrawal = 1,
}

/// <summary>Why the money for a sale does not fit.</summary>
public enum TenderProblem
{
    /// <summary>It fits.</summary>
    None = 0,

    /// <summary>Less than the amount to pay.</summary>
    TooLittle = 1,

    /// <summary>Card, voucher and the like are more than the amount to pay: they give no change.</summary>
    TooMuch = 2,

    /// <summary>An amount that is zero, negative or finer than a cent.</summary>
    Amount = 3,

    /// <summary>Cash that cannot be paid with the coins of the country (0.05 in Switzerland).</summary>
    Coins = 4,
}

/// <summary>A part of the money somebody gives.</summary>
/// <param name="Kind">How.</param>
/// <param name="Given">How much is handed over (cash: before the change).</param>
public readonly record struct TenderPart(TenderKind Kind, decimal Given);

/// <summary>What <see cref="PosMath.Settle"/> says.</summary>
/// <param name="Problem">Why it does not fit; <see cref="TenderProblem.None"/> when it does.</param>
/// <param name="Tendered">What was handed over in all.</param>
/// <param name="Change">What goes back, always in cash.</param>
/// <param name="Applied">What of each part pays the sale, in the order of the parts; together exactly the amount to pay. Empty with a problem.</param>
/// <param name="Missing">What is still to be paid; 0 when nothing is.</param>
public sealed record TenderResult(TenderProblem Problem, decimal Tendered, decimal Change, IReadOnlyList<decimal> Applied, decimal Missing);

/// <summary>
/// The arithmetic of a till (E-10): the money for a sale and the money in the drawer. Sums and tax of the receipt come from the documents
/// (<c>DocumentMath</c>), never from here.
/// </summary>
public static class PosMath
{
    /// <summary>
    /// Lays <paramref name="parts"/> on the amount to pay. Everything but cash pays at most what is asked for; cash may be more, the rest is the change. The
    /// parts used add up to <paramref name="payable"/> exactly.
    /// </summary>
    /// <param name="payable">What the receipt asks for (already rounded to the coins of the country).</param>
    /// <param name="parts">What is handed over.</param>
    /// <param name="cashStep">The smallest coin (<c>TaxProfile.CashRounding</c>).</param>
    public static TenderResult Settle(decimal payable, IReadOnlyList<TenderPart> parts, decimal cashStep = 0.01m)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentOutOfRangeException.ThrowIfNegative(payable);
        var tendered = parts.Sum(p => p.Given);
        TenderResult Refused(TenderProblem problem, decimal missing = 0m) => new(problem, tendered, 0m, [], missing);
        if (parts.Any(p => p.Given <= 0m || decimal.Round(p.Given, 2) != p.Given))
        {
            return Refused(TenderProblem.Amount);
        }

        var cash = parts.Where(p => p.Kind == TenderKind.Cash).Sum(p => p.Given);
        var others = tendered - cash;
        if (others > payable || (cash > 0m && others == payable))
        {
            return Refused(TenderProblem.TooMuch);
        }

        if (tendered < payable)
        {
            return Refused(TenderProblem.TooLittle, payable - tendered);
        }

        var due = payable - others;
        if (cash > 0m && (!IsPayable(due, cashStep) || parts.Any(p => p.Kind == TenderKind.Cash && !IsPayable(p.Given, cashStep))))
        {
            return Refused(TenderProblem.Coins);
        }

        // the change comes off the cash, the last part first
        var change = cash - due;
        var left = change;
        var applied = parts.Select(p => p.Given).ToArray();
        for (var i = parts.Count - 1; i >= 0 && left > 0m; i--)
        {
            if (parts[i].Kind == TenderKind.Cash)
            {
                var back = Math.Min(left, applied[i]);
                applied[i] -= back;
                left -= back;
            }
        }

        return new TenderResult(TenderProblem.None, tendered, change, applied, 0m);
    }

    /// <summary>The notes a customer is likely to hand over for <paramref name="due"/>: the amount itself, then the next round ones, at most <paramref name="most"/>.</summary>
    public static IReadOnlyList<decimal> Suggest(decimal due, int most = 4)
    {
        if (due <= 0m)
        {
            return [];
        }

        var found = new List<decimal> { due };
        foreach (var note in new[] { 5m, 10m, 20m, 50m, 100m, 200m })
        {
            var next = Math.Ceiling(due / note) * note;
            if (!found.Contains(next))
            {
                found.Add(next);
            }
        }

        return [.. found.Order().Take(most)];
    }

    /// <summary>
    /// What has to lie in the drawer: what it began with, the cash of the sales (<paramref name="cashSales"/> without what went back for cancelled ones), what was put in and
    /// what was taken out.
    /// </summary>
    public static decimal ExpectedCash(decimal opening, decimal cashSales, decimal deposits, decimal withdrawals) => opening + cashSales + deposits - withdrawals;

    /// <summary>What was counted less what was expected: negative when money is missing.</summary>
    public static decimal Difference(decimal counted, decimal expected) => counted - expected;

    /// <summary>Whether <paramref name="amount"/> can be paid with coins of <paramref name="cashStep"/>.</summary>
    public static bool IsPayable(decimal amount, decimal cashStep) => cashStep <= 0m || amount % cashStep == 0m;
}
