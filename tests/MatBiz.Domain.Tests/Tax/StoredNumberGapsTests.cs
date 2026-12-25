using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>Gaps between numbers whose documents have their counter and its period (R-07), and what is said about the older ones beside them.</summary>
public sealed class StoredNumberGapsTests
{
    /// <summary>The two examples of S-01: number, counter and period per document, the pattern of the range is the last one.</summary>
    private const string MonthThenYear = "RE-2026-11001:1:2026-11 RE-2026-11002:2:2026-11 RE-2026-11003:3:2026-11 RE-2026-12001:1:2026-12 RE-2026-0001:1:2026 RE-2026-0002:2:2026";
    private const string ThereAndBack = "RE-2026-0001:1:2026 RE-2026-0002:2:2026 RE-2026-0003:3:2026 R2026/004:4:2026 R2026/005:5:2026 RE-2026-0006:6:2026 RE-2026-0007:7:2026";

    [Theory]
    [InlineData("RE-{YYYY}-{NNNN}", MonthThenYear, "")]
    [InlineData("RE-{YYYY}-{NNNN}", ThereAndBack, "")]

    // the same with numbers that are really missing
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-11001:1:2026-11 RE-2026-11003:3:2026-11 RE-2026-12001:1:2026-12 RE-2026-0001:1:2026", "RE-2026-11002")]
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-0001:1:2026 RE-2026-0003:3:2026 R2026/004:4:2026 RE-2026-0006:6:2026", "RE-2026-0002 RE-2026-0005")]
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-0003:3:2026 R2026/006:6:2026", "R2026/004-R2026/005")]

    // the first one of a series says nothing, a new year starts anew, a counter that never starts again goes on
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-0017:17:2026 RE-2026-0018:18:2026 RE-2027-0001:1:2027", "")]
    [InlineData("{NNNNN}", "00017:17: 00019:19:", "00018")]

    // how the missing number is written when the pattern is gone: the counter stands anywhere, with or without zeros
    [InlineData(null, "7/2026:7:2026 9/2026:9:2026", "8/2026")]
    [InlineData(null, "R-9:9: R-11:11:", "R-10")]
    [InlineData(null, "R-7:7: R-10:10:", "R-8-R-9")]
    [InlineData(null, "R-07:7: R-10:10:", "R-08-R-09")]
    [InlineData(null, "24/2026:24:2026 26/2026:26:2026", "25/2026")] // the year ends with the counter too
    [InlineData("{", "R-1:1: R-3:3:", "R-2")]
    public void The_counter_of_the_document_says_what_is_missing(string? pattern, string numbers, string expected) =>
        Assert.Equal(expected, Found(numbers.Split(' ').Select(n => Of(n, pattern))));

    [Theory]

    // old and new side by side: what lies between them cannot be proven
    [InlineData("RE-2026-0001 RE-2026-0002 RE-2026-0004:4:2026 RE-2026-0005:5:2026", "")]
    [InlineData("RE-2026-0001 RE-2026-0002 RE-2026-0004:4:2026 RE-2026-0006:6:2026", "RE-2026-0005")]
    [InlineData("RE-2026-0001 RE-2026-0003 RE-2026-0004:4:2026", "RE-2026-0002")]

    // the counter was set back and a new number fills the gap between two old ones
    [InlineData("RE-2026-0001 RE-2026-0002:2:2026 RE-2026-0003", "")]
    [InlineData("RE/1 RE/2:2: RE/3 RE/5", "RE/4")]

    // and the other way round: an old number stands between two new ones
    [InlineData("RE-2026-0010 RE-2026-0009:9:2026 RE-2026-0011:11:2026 RE-2026-0013:13:2026", "RE-2026-0012")]
    [InlineData("R2026/003 RE-2026-0002:2:2026 R2026/004:4:2026", "")]
    public void Older_documents_keep_their_rule_and_nothing_is_told_across_the_border(string numbers, string expected) =>
        Assert.Equal(expected, Found(numbers.Split(' ').Select(n => Of(n, "RE-{YYYY}-{NNNN}"))));

    [Fact]
    public void Without_counters_the_examples_are_told_wrong_as_before()
    {
        // nobody can know it of documents from before: this is why the counter is stored
        Assert.NotEmpty(Found(MonthThenYear.Split(' ').Select(n => Of(n[..n.IndexOf(':', StringComparison.Ordinal)], "RE-{YYYY}-{NNNN}"))));
        Assert.Equal("RE-2026-0004-RE-2026-0005", Found(ThereAndBack.Split(' ').Select(n => Of(n[..n.IndexOf(':', StringComparison.Ordinal)], "RE-{YYYY}-{NNNN}"))));
    }

    [Fact]
    public void Two_ranges_count_apart_also_with_their_counters()
    {
        RangeNumber In(string range, long counter) => new("X" + counter, new DateOnly(2026, 11, 3), range, "X{N}") { Counter = counter, Period = string.Empty };
        Assert.Equal(["X2"], NumberGaps.Find([In("a", 1), In("a", 3), In("b", 8)]).Select(g => g.First));
    }

    /// <summary><c>number:counter:period</c>, or the number alone for a document from before.</summary>
    private static RangeNumber Of(string text, string? pattern)
    {
        var parts = text.Split(':');
        var number = new RangeNumber(parts[0], new DateOnly(parts[0].Contains("2027", StringComparison.Ordinal) ? 2027 : 2026, 11, 3), "invoicing.invoice", pattern);
        return parts.Length == 1 ? number : number with { Counter = long.Parse(parts[1], Inv.Culture), Period = parts[2] };
    }

    private static string Found(IEnumerable<RangeNumber> numbers) => string.Join(' ', NumberGaps.Find(numbers).Select(g => g.First == g.Last ? g.First : g.First + "-" + g.Last));
}
