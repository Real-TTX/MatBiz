namespace MatBiz.Contracts.Numbers;

/// <summary>A number range as the actor's company sees it (<c>/Settings/Numbers</c>, <c>GET /api/apps/v1/numbers</c>).</summary>
/// <param name="Key">The key, with the prefix of its module (<c>invoicing.invoice</c>).</param>
/// <param name="Label">Its name in the language of the reader.</param>
/// <param name="ModuleId">The module that declared it (<c>kernel</c> for the kernel's own).</param>
/// <param name="ModuleName">The name of that module in the language of the reader.</param>
/// <param name="Pattern">The pattern the company counts with: its own or <paramref name="DefaultPattern"/>.</param>
/// <param name="DefaultPattern">The pattern of the module, which holds while the company has none of its own.</param>
/// <param name="IsDefault">Whether the company has no pattern of its own.</param>
/// <param name="Next">The number the next record of today would get (without taking it).</param>
/// <param name="NextCounter">The counter of <paramref name="Next"/> before numbers in use are skipped: what "go on at" changes.</param>
/// <param name="Revision">The revision of the company's own pattern; null while it has none.</param>
public sealed record NumberRangeDto(
    string Key,
    string Label,
    string ModuleId,
    string ModuleName,
    string Pattern,
    string DefaultPattern,
    bool IsDefault,
    string Next,
    long NextCounter,
    long? Revision);

/// <summary>A change of a number range (<c>PUT /api/apps/v1/numbers/{key}</c>).</summary>
/// <param name="Pattern">The pattern (<c>RE-{YYYY}-{NNNN}</c>); null keeps the one the company counts with.</param>
/// <param name="Next">The counter the range goes on at in the period of today; null leaves the counter as it is.</param>
/// <param name="SkipTo">
/// The same as <paramref name="Next"/> once somebody agreed to leave numbers out (S-03): after a document of the range was issued in this period, a jump forward leaves a gap in the numbers for good. Anything
/// else is refused with <c>numbers_gap</c>.
/// </param>
public sealed record NumberRangeInput(string? Pattern, long? Next = null, long? SkipTo = null);

/// <summary>What a pattern would give today (the example on the page while the pattern is typed).</summary>
/// <param name="Example">The number of the next counter with that pattern; null when the pattern cannot be used.</param>
/// <param name="Problem">Why the pattern cannot be used, in the language of the reader; null when it can.</param>
/// <param name="NewPeriod">Whether the pattern counts in another period than the company's pattern now (the counter starts at 1 there).</param>
public sealed record NumberExampleDto(string? Example, string? Problem, bool NewPeriod);
