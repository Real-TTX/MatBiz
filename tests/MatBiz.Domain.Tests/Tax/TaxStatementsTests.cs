using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The statements beside the return, the periods and the gaps in the numbers (S-01).</summary>
public sealed class TaxStatementsTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;
    private static readonly DateOnly Day = new(2026, 11, 3);

    [Fact]
    public void The_recapitulative_statement_adds_up_per_vat_id_and_kind()
    {
        VatEntry[] entries =
        [
            Sale(TaxCaseKeys.IntraEuSupply, 100m, "FR 12 345678901"), Sale(TaxCaseKeys.IntraEuSupply, -20m, "FR12345678901"), Sale(TaxCaseKeys.EuService, 50m, "FR12345678901"),
            Sale(TaxCaseKeys.IntraEuSupply, 7m, null), Sale(TaxCaseKeys.Taxable, 1000m, "DE136695976"),
        ];

        var lines = TaxStatements.Recapitulative(entries, De);

        Assert.Equal(
            [(string.Empty, RecapitulativeKind.Goods, 7m, 1, false), ("FR12345678901", RecapitulativeKind.Goods, 80m, 2, true), ("FR12345678901", RecapitulativeKind.Service, 50m, 1, true)],
            lines.Select(l => (l.VatId, l.Kind, l.Net, l.Documents, l.Plausible)));
    }

    [Fact]
    public void Distance_sales_are_those_to_consumers_in_other_member_states()
    {
        VatEntry[] entries =
        [
            Sale(TaxCaseKeys.Oss, 100m, null, "FR", business: false), Sale(TaxCaseKeys.Taxable, 30m, null, "AT", business: false), Sale(TaxCaseKeys.Taxable, 40m, null, "AT", business: true),
            Sale(TaxCaseKeys.Taxable, 50m, null, "DE", business: false), Sale(TaxCaseKeys.Taxable, 60m, null, "CH", business: false), Sale(TaxCaseKeys.Taxable, 70m, null, null),
        ];

        Assert.Equal(130m, TaxStatements.DistanceSales(entries, De));
        Assert.Equal(("FR", 100m), TaxStatements.Oss(entries, De).Select(l => (l.Country, l.Net)).Single());
    }

    [Theory]
    [InlineData("79.99", "100", TaxLimitLevel.Below)]
    [InlineData("80", "100", TaxLimitLevel.Near)]
    [InlineData("100", "100", TaxLimitLevel.Near)]
    [InlineData("100.01", "100", TaxLimitLevel.Exceeded)]
    public void A_limit_is_near_at_eighty_percent_and_exceeded_above_it(string turnover, string limit, TaxLimitLevel level) =>
        Assert.Equal(level, TaxStatements.LevelOf(Inv.Dec(turnover), Inv.Dec(limit)));

    [Fact]
    public void The_turnover_of_a_small_business_leaves_out_what_is_taxed_abroad()
    {
        VatEntry[] entries = [Sale(TaxCaseKeys.SmallBusiness, 100m, null), Sale(TaxCaseKeys.EuService, 50m, null), Sale(TaxCaseKeys.OutsideScope, 20m, null), Sale(TaxCaseKeys.Taxable, 10m, null) with { Tax = 1.9m }];

        Assert.Equal(110m, TaxStatements.SmallBusinessTurnover(entries, gross: false));
        Assert.Equal(111.9m, TaxStatements.SmallBusinessTurnover(entries, gross: true));
        Assert.Equal(25_000m, TaxStatements.LimitOn(De, Day)!.PreviousYear);
        Assert.Null(TaxStatements.LimitOn(De, new DateOnly(2024, 12, 31)));
    }

    [Theory]
    [InlineData("2026-11", "2026-11-01", "2026-11-30", "2026-10", "2026-12")]
    [InlineData("2028-02", "2028-02-01", "2028-02-29", "2028-01", "2028-03")]
    [InlineData("2026-Q4", "2026-10-01", "2026-12-31", "2026-Q3", "2027-Q1")]
    [InlineData("2026-01", "2026-01-01", "2026-01-31", "2025-12", "2026-02")]
    public void A_period_knows_its_days_and_neighbours(string text, string first, string last, string before, string after)
    {
        Assert.True(TaxPeriod.TryParse(text, out var period));
        Assert.Equal((DateOnly.Parse(first, Inv.Culture), DateOnly.Parse(last, Inv.Culture)), (period.First, period.Last));
        Assert.Equal((text, before, after), (period.ToString(), period.Previous.ToString(), period.Next.ToString()));
        Assert.Equal(period, TaxPeriod.FromKey(period.Year, period.Key));
        Assert.Equal(period, TaxPeriod.Of(period.Last, period.Kind));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-13")]
    [InlineData("2026-00")]
    [InlineData("2026-Q5")]
    [InlineData("2026-1")]
    [InlineData("1999-01")]
    [InlineData("2026/11")]
    [InlineData("2026-+1")]
    public void What_is_no_period_is_refused(string? text) => Assert.False(TaxPeriod.TryParse(text, out _));

    [Fact]
    public void The_day_a_return_is_due()
    {
        var november = new TaxPeriod(2026, TaxPeriodKind.Month, 11);
        Assert.Equal(new DateOnly(2026, 12, 10), november.DueDate(10, extension: false));
        Assert.Equal(new DateOnly(2027, 1, 10), november.DueDate(10, extension: true));
        Assert.Equal(new DateOnly(2027, 2, 28), new TaxPeriod(2027, TaxPeriodKind.Month, 1).DueDate(31, extension: false));
        Assert.True(november.Overlaps(new TaxPeriod(2026, TaxPeriodKind.Quarter, 4)));
        Assert.False(november.Overlaps(new TaxPeriod(2026, TaxPeriodKind.Quarter, 3)));
    }

    [Theory]
    [InlineData("RE-2026-0001 RE-2026-0002 RE-2026-0004", "RE-2026-0003")]
    [InlineData("RE-2026-0001 RE-2026-0002 RE-2026-0003", "")]
    [InlineData("RE-2026-0001 RE-2026-0005", "RE-2026-0002-RE-2026-0004")]
    [InlineData("RE-0017 RE-0018", "")]
    [InlineData("RE-0009 RE-0011 GS-0001 GS-0002", "RE-0010")]
    [InlineData("0001/2026 0002/2026 0004/2026", "0003/2026")]
    [InlineData("RE-2026-0009 RE-2027-0001 RE-2027-0002", "")]
    [InlineData("RE-99 RE-100 RE-102", "RE-101")]
    public void Gaps_are_found_without_knowing_the_pattern(string numbers, string expected)
    {
        var gaps = NumberGaps.Find(numbers.Split(' '));
        Assert.Equal(expected, string.Join(' ', gaps.Select(g => g.First == g.Last ? g.First : g.First + "-" + g.Last)));
    }

    [Fact]
    public void An_own_rate_replaces_that_of_the_profile_only_in_its_days()
    {
        var own = De.WithOwn(rates: [new TaxRate("de", "standard", 16m, new DateOnly(2026, 7, 1), new DateOnly(2026, 12, 31))]);

        Assert.Equal(19m, own.Rate("standard", new DateOnly(2026, 6, 30))!.Percent);
        Assert.Equal(16m, own.Rate("standard", new DateOnly(2026, 7, 1))!.Percent);
        Assert.Equal(16m, own.Rate("standard", new DateOnly(2026, 12, 31))!.Percent);
        Assert.Equal(19m, own.Rate("standard", new DateOnly(2027, 1, 1))!.Percent);
        Assert.Equal(7m, own.Rate("reduced", new DateOnly(2026, 8, 1))!.Percent);
        Assert.Equal(19m, De.Rate("standard", new DateOnly(2026, 8, 1))!.Percent);
    }

    [Fact]
    public void An_own_note_wins_and_falls_back_to_the_standard_one()
    {
        var standard = De.Case(TaxCaseKeys.Export)!.NoteKey!;
        var key = TaxProfile.OwnNoteKey(standard, 2);
        var own = De.WithOwn(notes: [new(key, new TaxNote("Ausfuhr", null))]);

        Assert.Equal(standard, TaxProfile.StandardNoteKey(key));
        Assert.Equal("Ausfuhr", own.NoteText(key, "de"));
        Assert.Equal(TaxTexts.Get(standard, "en"), own.NoteText(key, "en"));
        Assert.Equal(TaxTexts.Get(standard, "de"), De.NoteText(key, "de"));
        Assert.Equal(TaxTexts.Get(standard, "de"), own.NoteText(standard, "de"));
    }

    [Fact]
    public void A_switched_off_case_is_offered_only_where_a_document_has_it()
    {
        var profile = De.WithOwn(cases: [De.Case(TaxCaseKeys.Export)! with { Active = false }]);

        Assert.DoesNotContain(profile.Offered(TaxDirection.Output), c => c.Key == TaxCaseKeys.Export);
        Assert.Contains(profile.Offered(TaxDirection.Output, TaxCaseKeys.Export), c => c.Key == TaxCaseKeys.Export);
        Assert.NotNull(profile.Case(TaxCaseKeys.Export));
    }

    private static VatEntry Sale(string taxCase, decimal net, string? vatId, string? country = null, bool? business = null) => new()
    {
        DocumentId = Guid.CreateVersion7(), Date = Day, Direction = TaxDirection.Output, TaxCase = taxCase, Net = net, PartnerVatId = vatId, PartnerCountry = country, PartnerIsBusiness = business, Partner = "A",
    };
}
