using MatBiz.Domain.Banking;

namespace MatBiz.Domain.Tests.Banking;

/// <summary>When in doubt a person decides (E-06): what speaks against an item keeps it a suggestion, however well the rest fits.</summary>
public sealed class MatchDoubtTests
{
    private static readonly DateOnly Day = new(2026, 10, 15);

    private static OpenItem Item(string number, DateOnly? date = null) => new(new Guid("00000000-0000-0000-0000-000000000001"), "invoice", number, 100m, "Studio Nord GmbH", date ?? Day.AddDays(-10));

    /// <summary>The amount and the name are right and nothing else is open: only the purpose decides.</summary>
    private static MatchCandidate? Auto(string? purpose, OpenItem item) => PaymentMatcher.Auto(PaymentMatcher.Candidates(new PaymentInfo(100m, Day, "Studio Nord GmbH", null, purpose), [item]));

    [Theory]
    [InlineData("Danke")]
    [InlineData(null)]
    [InlineData("Rechnung RE-2026-0042")]
    [InlineData("re 2026 0042 vom 03.10.2026, Kundennummer 10815")]
    [InlineData("Rechnung RE-2026-0042 / 100,00 EUR")]
    [InlineData("Rechnung vom 03.10.2026")]
    [InlineData("Lieferung Kabel 12 Stueck, Danke")]
    public void What_names_no_other_document_is_booked(string? purpose) => Assert.NotNull(Auto(purpose, Item("RE-2026-0042")));

    [Theory]
    [InlineData("Rechnung RE-2026-0041")]
    [InlineData("RE 2026/0041")]
    [InlineData("RE-2026-00421")]
    [InlineData("RE-2026-0041 und RE-2026-0042")]
    [InlineData("RE-2026-0042, 0043")]
    [InlineData("RE-2026-0042 + 0043")]
    [InlineData("Rechnung Nr. 41")]
    [InlineData("Rg.Nr. 4711")]
    [InlineData("RE4711 Danke")]
    [InlineData("Invoice INV-88")]
    public void What_names_another_one_waits(string purpose)
    {
        Assert.Null(Auto(purpose, Item("RE-2026-0042")));
        var match = Assert.Single(PaymentMatcher.Candidates(new PaymentInfo(100m, Day, "Studio Nord GmbH", null, purpose), [Item("RE-2026-0042")]));
        Assert.Contains(MatchReason.OtherNumber, match.Reasons);
    }

    [Theory]
    [InlineData("10042", "Rechnung 10042 vom 03.10.2026", true)]
    [InlineData("10042", "10041", false)]
    [InlineData("10042", "10042 10043", false)]
    [InlineData("HV-1", "Rechnung HV-1 Danke", true)]
    [InlineData("HV-1", "Rechnung HV-2", false)]
    [InlineData("HV-1", "HV-1 HV-2", false)]
    [InlineData("12", "Rechnung 0012", true)]
    [InlineData("12", "Rechnung 13", false)]
    [InlineData("12", "Danke, 13.10.", true)]
    public void Short_numbers_and_numbers_of_digits_only_are_told_apart_too(string number, string purpose, bool booked) => Assert.Equal(booked, Auto(purpose, Item(number)) is not null);

    [Fact]
    public void Money_that_came_before_the_document_needs_its_number()
    {
        Assert.Null(Auto("Danke", Item("RE-2026-0042", Day.AddDays(1))));
        Assert.NotNull(Auto("Rechnung RE-2026-0042", Item("RE-2026-0042", Day.AddDays(1))));
        Assert.NotNull(Auto("Danke", Item("RE-2026-0042", Day)));
    }
}
