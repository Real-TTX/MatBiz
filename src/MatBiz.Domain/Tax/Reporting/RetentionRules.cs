namespace MatBiz.Domain.Tax.Reporting;

/// <summary>A period of retention as the law has it.</summary>
/// <param name="Key"><c>vouchers</c>, <c>books</c> or <c>letters</c>.</param>
/// <param name="Years">How many years.</param>
/// <param name="Source">Where that was read.</param>
public sealed record RetentionRule(string Key, int Years, string Source)
{
    /// <summary>No tax adviser has confirmed it yet (package S-04).</summary>
    public bool ToCheck { get; init; } = true;
}

/// <summary>
/// How long the papers of a company in Germany are kept (S-03). The years are defaults a company can change; every one of them is to be checked by a tax adviser (<see cref="RetentionRule.ToCheck"/>).
/// </summary>
public static class RetentionRules
{
    /// <summary>§ 147 AO, read on 27 December 2026.</summary>
    private const string FiscalCode = "https://www.gesetze-im-internet.de/ao_1977/__147.html";

    /// <summary>Vouchers: bills and receipts, ours and those of partners (§ 147 (1) no. 4 with (3) AO; § 14b (1) UStG says the same for invoices).</summary>
    public static RetentionRule Vouchers { get; } = new("vouchers", 8, FiscalCode);

    /// <summary>Books and what is needed to understand them, the procedure documentation among it (§ 147 (1) no. 1 with (3) AO).</summary>
    public static RetentionRule Books { get; } = new("books", 10, FiscalCode);

    /// <summary>Letters of trade: quotes, orders, delivery notes (§ 147 (1) no. 2, 3 and 5 with (3) AO).</summary>
    public static RetentionRule Letters { get; } = new("letters", 6, FiscalCode);

    /// <summary>All of them in the order of the page.</summary>
    public static IReadOnlyList<RetentionRule> All { get; } = [Vouchers, Books, Letters];

    /// <summary>
    /// The last day of a paper of <paramref name="day"/> that is kept <paramref name="years"/> years: the period begins with the end of the calendar year (§ 147 (4) AO). It does not end while a tax can
    /// still be assessed (§ 147 (3) sentence 5 AO); MatBiz does not know that, so the page says that it is the earliest end.
    /// </summary>
    public static DateOnly Until(DateOnly day, int years) => Until(day.Year, years);

    /// <summary>The same for a whole year.</summary>
    public static DateOnly Until(int year, int years) => new(Math.Min(year + years, DateOnly.MaxValue.Year), 12, 31);
}
