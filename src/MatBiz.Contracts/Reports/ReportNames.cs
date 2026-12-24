using MatBiz.Domain.Reports;

namespace MatBiz.Contracts.Reports;

/// <summary>
/// The figures of the module <c>reports</c> (W-05) by their names in addresses, in the API and in stored views. A name is a contract: it is never renamed;
/// a figure whose module is off or whose right is missing is not among those the module offers.
/// </summary>
public static class ReportMeasures
{
    /// <summary>What was invoiced, net, less credit notes, on the day of the invoice.</summary>
    public const string Revenue = "revenue";

    /// <summary>What was ordered, net, less cancelled orders, on the day of the order.</summary>
    public const string Orders = "orders";

    /// <summary>The money that came in less what was given back, on the day of the payment.</summary>
    public const string Payments = "payments";

    /// <summary>What approved supplier invoices cost, net, less credit notes, on the day of the invoice.</summary>
    public const string Expense = "expense";

    /// <summary>How many invoices were issued, also those cancelled since.</summary>
    public const string Invoices = "invoices";

    /// <summary>
    /// What the invoices issued in the period were made out for, net, per invoice; those cancelled since, in whatever way and whenever, are left out. A credit note over a part changes
    /// the revenue, not this.
    /// </summary>
    public const string Average = "average";

    /// <summary>All of them, in the order the page shows them.</summary>
    public static IReadOnlyList<string> All { get; } = [Revenue, Orders, Payments, Expense, Invoices, Average];
}

/// <summary>What the rows of a view are (<see cref="ViewDefinition.GroupBy"/>).</summary>
public static class ReportGroups
{
    public const string Month = "month";

    public const string Quarter = "quarter";

    public const string Contact = "contact";

    public const string Item = "item";

    /// <summary>The tax case with its rate.</summary>
    public const string TaxCase = "taxCase";

    /// <summary>All of them, in the order a person chooses from.</summary>
    public static IReadOnlyList<string> All { get; } = [Month, Quarter, Contact, Item, TaxCase];
}

/// <summary>What a view compares its period with (<see cref="ViewDefinition.Compare"/>).</summary>
public static class ReportCompares
{
    public const string None = "none";

    /// <summary>The same period a year earlier.</summary>
    public const string LastYear = "lastYear";

    /// <summary>The period of the same length right before; not for months and quarters.</summary>
    public const string Previous = "previous";

    /// <summary>All of them, in the order a person chooses from.</summary>
    public static IReadOnlyList<string> All { get; } = [None, LastYear, Previous];
}

/// <summary>How a view is drawn (<see cref="ViewDefinition.Display"/>); its table is always there.</summary>
public static class ReportDisplays
{
    public const string Bar = "bar";

    public const string Line = "line";

    /// <summary>A ring of the values without the comparison; only while none is below zero.</summary>
    public const string Ring = "ring";

    public const string Table = "table";

    /// <summary>All of them, in the order a person chooses from.</summary>
    public static IReadOnlyList<string> All { get; } = [Bar, Line, Ring, Table];
}

/// <summary>The period of a view (<see cref="ViewDefinition.Period"/>): one that moves with the day, or <see cref="Fixed"/>.</summary>
public static class ReportPeriods
{
    /// <summary>From <see cref="ViewDefinition.From"/> to <see cref="ViewDefinition.To"/>.</summary>
    public const string Fixed = "fixed";

    /// <summary>All of them, in the order a person chooses from.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Enum.GetValues<RollingPeriod>().Select(NameOf), Fixed];

    /// <summary>The name of <paramref name="period"/> (<c>last12Months</c>).</summary>
    public static string NameOf(RollingPeriod period)
    {
        var name = period.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    /// <summary>The rolling period called <paramref name="name"/>; null for another one.</summary>
    public static RollingPeriod? Parse(string? name)
    {
        foreach (var period in Enum.GetValues<RollingPeriod>())
        {
            if (string.Equals(NameOf(period), name, StringComparison.Ordinal))
            {
                return period;
            }
        }

        return null;
    }

    /// <summary>The kind of period called <paramref name="name"/> in an address (<c>week</c>, <c>month</c>, <c>quarter</c>, <c>year</c>, <c>custom</c>); null for another one.</summary>
    public static PeriodKind? ParseKind(string? name) =>
        Enum.TryParse<PeriodKind>(name, ignoreCase: true, out var kind) && Enum.IsDefined(kind) && !char.IsAsciiDigit(name![0]) ? kind : null;

    /// <summary>The name of <paramref name="kind"/> in an address.</summary>
    public static string NameOf(PeriodKind kind) => kind.ToString().ToLowerInvariant();
}
