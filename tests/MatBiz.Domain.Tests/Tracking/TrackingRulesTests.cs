using MatBiz.Domain.Tracking;

namespace MatBiz.Domain.Tests.Tracking;

/// <summary>The rules of serial numbers and batches (E-02).</summary>
public sealed class TrackingRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    [Fact]
    public void A_scanner_writes_a_number_in_each_line()
    {
        Assert.Equal(["SN 1", "SN2", "SN2"], TrackingRules.Lines("  SN  1\r\n\r\nSN2\n   \nSN2\t"));
        Assert.Empty(TrackingRules.Lines(null));
        Assert.Empty(TrackingRules.Lines("\n \r\n"));
    }

    [Theory]
    [InlineData(2, "A,B", "")]
    [InlineData(-2, "A,B", "")]
    [InlineData(3, "A,B", "Missing::1")]
    [InlineData(1, "A,B", "TooMany::1")]
    [InlineData(2, "A,A", "Twice:A:2")]
    [InlineData(3, "A,A", "Twice:A:2 Missing::1")]
    [InlineData(1.5, "A", "NotWhole::1.5")]
    [InlineData(1, " ", "NoNumber: :0")]
    public void As_many_serial_numbers_as_pieces_each_once(double quantity, string numbers, string expected) =>
        Assert.Equal(expected, Text(TrackingRules.CheckSerials((decimal)quantity, numbers.Split(','))));

    [Fact]
    public void A_serial_number_has_at_most_a_hundred_characters()
    {
        Assert.Empty(TrackingRules.CheckSerials(1m, [new string('9', TrackingRules.SerialLength)]));
        Assert.Equal(TrackingProblemKind.TooLong, Assert.Single(TrackingRules.CheckSerials(1m, [new string('9', TrackingRules.SerialLength + 1)])).Kind);
    }

    [Theory]
    [InlineData(10, "A:4 B:6", "")]
    [InlineData(-10, "A:4 B:6", "")]
    [InlineData(10, "A:4", "Missing::6")]
    [InlineData(10, "A:12", "TooMany::2")]
    [InlineData(4, "A:4 B:0", "NoQuantity:B:0")]
    [InlineData(4, "A:5 B:-1", "NoQuantity:B:-1")]
    [InlineData(0.5, "A:0.25 B:0.25", "")]
    [InlineData(4, ":4", "NoNumber::4")]
    public void The_parts_of_batches_give_the_quantity(double quantity, string parts, string expected) =>
        Assert.Equal(expected, Text(TrackingRules.CheckBatches((decimal)quantity, [.. parts.Split(' ').Select(Part)])));

    [Fact]
    public void A_problem_names_its_row_and_too_long_is_not_missing()
    {
        BatchPart[] parts = [new("A", 5m), new(string.Empty, 3m), new(new string('9', TrackingRules.BatchLength + 1), 1m), new("B", 0m), new("C\0", 1m)];
        Assert.Equal(
            [(TrackingProblemKind.NoNumber, 1), (TrackingProblemKind.TooLong, 2), (TrackingProblemKind.NoQuantity, 3), (TrackingProblemKind.NoNumber, 4)],
            TrackingRules.CheckBatches(10m, parts).Select(p => (p.Kind, p.Row ?? -1)));
        Assert.Equal((TrackingProblemKind.TooMany, (int?)null), Assert.Single(TrackingRules.CheckBatches(4m, [new BatchPart("A", 5m)])) is var whole ? (whole.Kind, whole.Row) : default);
        Assert.Equal((TrackingProblemKind.NoNumber, 1), Assert.Single(TrackingRules.CheckSerials(2m, ["A", "B\u0007"])) is var beep ? (beep.Kind, beep.Row ?? -1) : default);
    }

    [Fact]
    public void A_batch_named_twice_is_one()
    {
        var merged = TrackingRules.Merge([new BatchPart("A", 1m), new BatchPart("B", 2m), new BatchPart("A", 3m, Today)]);
        Assert.Equal([new BatchPart("A", 4m, Today), new BatchPart("B", 2m)], merged);
    }

    [Fact]
    public void What_expires_first_goes_first_and_what_has_no_date_last()
    {
        BatchStock[] stock =
        [
            new("OHNE", 5m, null, false),
            new("SPAET", 5m, Today.AddDays(90), false),
            new("FRUEH", 2m, Today.AddDays(10), false),
            new("GESPERRT", 9m, Today.AddDays(1), true),
            new("LEER", 0m, Today.AddDays(2), false),
            new("ALT", 3m, Today.AddDays(-1), false),
            new("HEUTE", 1m, Today, false),
        ];

        var taken = TrackingRules.Suggest(stock, -9m, Today, allowExpired: false);
        Assert.Equal(["HEUTE 1", "FRUEH 2", "SPAET 5", "OHNE 1"], taken.Parts.Select(p => p.Number + " " + p.Quantity));
        Assert.Equal(0m, taken.Missing);

        Assert.Equal("ALT", TrackingRules.Suggest(stock, 1m, Today, allowExpired: true).Parts[0].Number);
        Assert.Equal("OHNE", TrackingRules.Suggest(stock, 1m, Today, allowExpired: false, earliestFirst: false).Parts[0].Number);
        Assert.Equal(7m, TrackingRules.Suggest(stock, 20m, Today, allowExpired: false).Missing);
        Assert.Empty(TrackingRules.Suggest(stock, 0m, Today, allowExpired: false).Parts);
    }

    [Theory]
    [InlineData(0, 30, false, true, 0)]
    [InlineData(-1, 30, true, true, -1)]
    [InlineData(30, 30, false, true, 30)]
    [InlineData(31, 30, false, false, 31)]
    [InlineData(1, 0, false, false, 1)]
    public void A_best_before_date_is_good_on_its_own_day(int days, int warn, bool expired, bool expires, int left)
    {
        var day = Today.AddDays(days);
        Assert.Equal((expired, expires, left), (TrackingRules.IsExpired(day, Today), TrackingRules.ExpiresWithin(day, Today, warn), TrackingRules.DaysLeft(day, Today)));
    }

    [Fact]
    public void Without_a_date_nothing_expires() =>
        Assert.Equal((false, false, null), (TrackingRules.IsExpired(null, Today), TrackingRules.ExpiresWithin(null, Today, 9999), TrackingRules.DaysLeft(null, Today)));

    private static BatchPart Part(string text) => new(text.Split(':')[0], decimal.Parse(text.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture));

    private static string Text(IEnumerable<TrackingProblem> problems) =>
        string.Join(' ', problems.Select(p => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Kind}:{p.Number}:{p.Quantity:0.###}")));
}
