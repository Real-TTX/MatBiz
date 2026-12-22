using System.Text.RegularExpressions;

namespace MatBiz.Rendering;

/// <summary>
/// The placeholders of the texts of the paper: <c>{Days}</c> and <c>{DueDate}</c> in payment terms (<see cref="Expand"/>), <c>{Until}</c>,
/// <c>{Percent}</c>, <c>{Amount}</c> and <c>{Payable}</c> in the line of the cash discount (<see cref="CashDiscount"/>).
/// </summary>
public static partial class PrintTexts
{
    /// <summary>Every placeholder a text of the paper may use.</summary>
    public static IReadOnlyList<string> Placeholders { get; } = ["Days", "DueDate", "Until", "Percent", "Amount", "Payable"];

    /// <summary>
    /// Payment terms with the days and the due date filled in. Due at once, "innerhalb von {Days} Tagen" becomes "sofort" ("within {Days} days":
    /// "immediately"); for one day "1 Tag" ("1 day").
    /// </summary>
    public static string? Expand(string? text, int days, DateOnly? due, DocFmt? fmt = null)
    {
        fmt ??= DocFmt.For("de");
        var adjusted = days == 0 ? Immediately(text) : days == 1 ? OneDay(text) : text;
        return Fill(adjusted, ("Days", days.ToString(fmt.Culture)), ("DueDate", fmt.Date(due)));
    }

    /// <summary>The line of a cash discount in the words of <paramref name="labels"/>.</summary>
    public static string CashDiscount(PrintCashDiscount cash, string currency, PrintLabels labels, DocFmt fmt)
    {
        ArgumentNullException.ThrowIfNull(cash);
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(fmt);
        return Fill(
            labels.CashDiscount,
            ("Until", fmt.Date(cash.Until)),
            ("Percent", fmt.Percent(cash.Percent)),
            ("Amount", fmt.Money(cash.Amount, currency)),
            ("Payable", fmt.Money(cash.Payable, currency)))!;
    }

    /// <summary>The placeholders <paramref name="text"/> uses (<c>Days</c>, <c>DueDate</c> …).</summary>
    public static IReadOnlyList<string> PlaceholdersIn(string? text) =>
        text is null ? [] : [.. PlaceholderRegex().Matches(text).Select(m => m.Groups[1].Value)];

    private static string? Immediately(string? text) =>
        text is null ? null : ImmediatelyRegex().Replace(text, m => m.Value.StartsWith("within", StringComparison.OrdinalIgnoreCase) ? "immediately" : "sofort");

    private static string? OneDay(string? text) =>
        text is null ? null : OneDayRegex().Replace(text, m => m.Groups[1].Value + (m.Groups[2].Value.StartsWith('d') ? "day" : "Tag"));

    private static string? Fill(string? text, params (string Name, string Value)[] values)
    {
        if (text is null)
        {
            return null;
        }

        foreach (var (name, value) in values)
        {
            text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        }

        return text;
    }

    [GeneratedRegex(@"(?:innerhalb von|binnen|within)\s+\{Days\}\s+(?:Tagen|Tage|days)", RegexOptions.IgnoreCase)]
    private static partial Regex ImmediatelyRegex();

    [GeneratedRegex(@"(\{Days\}\s+)(Tagen|Tage|days)\b")]
    private static partial Regex OneDayRegex();

    [GeneratedRegex(@"\{([A-Za-z0-9]+)\}")]
    private static partial Regex PlaceholderRegex();
}
