using MatBiz.Domain.Documents;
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
    public void A_greek_customer_has_one_line_whichever_way_its_number_is_written()
    {
        var line = Assert.Single(TaxStatements.Recapitulative([Sale(TaxCaseKeys.IntraEuSupply, 1000m, "GR 123456789"), Sale(TaxCaseKeys.IntraEuSupply, 1000m, "EL123456789")], De));

        Assert.Equal(("EL123456789", 2000m, 2, true), (line.VatId, line.Net, line.Documents, line.Plausible));
        Assert.Equal(["EL123456789", "FR12345678901", ""], new[] { "gr123456789", "FR 12345678901", null }.Select(VatId.Reported));
    }

    [Fact]
    public void The_distance_sales_of_a_small_business_count_for_the_threshold()
    {
        VatEntry[] entries =
        [
            Sale(TaxCaseKeys.SmallBusiness, 15_000m, null, "AT", business: false), Sale(TaxCaseKeys.SmallBusiness, 400m, null, "AT", business: true),
            Sale(TaxCaseKeys.SmallBusiness, 500m, null, "DE", business: false), Sale(TaxCaseKeys.Margin, 600m, null, "AT", business: false),
        ];

        Assert.Equal(15_000m, TaxStatements.DistanceSales(entries, De));
        Assert.Equal(TaxLimitLevel.Exceeded, TaxStatements.LevelOf(15_000m, 10_000m));
    }

    [Fact]
    public void The_exempt_part_of_the_turnover_stands_beside_it()
    {
        VatEntry[] entries = [Sale(TaxCaseKeys.SmallBusiness, 10_000m, null), Sale(TaxCaseKeys.Exempt, 30_000m, null)];

        Assert.Equal((10_000m, 30_000m), (TaxStatements.SmallBusinessTurnover(entries, gross: false), TaxStatements.ExemptTurnover(entries)));
        Assert.Equal(10_000m, TaxStatements.SmallBusinessTurnover(entries, gross: true));
    }

    [Fact]
    public void A_credit_note_counts_on_its_own_day_and_a_cancellation_on_that_of_the_invoice()
    {
        var (december, january, supply, end) = (new DateOnly(2026, 12, 20), new DateOnly(2027, 1, 8), new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15));

        // sales: the last day of supply, else the first, else the date
        Assert.Equal([end, supply, december], new[] { TaxDay.OfSale(DocumentKind.Regular, december, supply, end), TaxDay.OfSale(DocumentKind.Regular, december, supply, null), TaxDay.OfSale(DocumentKind.Regular, december, null, null) });
        Assert.Equal(january, TaxDay.OfSale(DocumentKind.Correction, january, supply, end, end));
        Assert.Equal(end, TaxDay.OfSale(DocumentKind.Cancellation, january, january, null, end));
        Assert.Equal(end, TaxDay.OfSale(DocumentKind.Cancellation, january, supply, end));

        // purchases: the day of arrival, also of a credit note of the supplier; what takes a paper back goes where that one is
        Assert.Equal([december, supply], new[] { TaxDay.OfPurchase(DocumentKind.Regular, supply, december), TaxDay.OfPurchase(DocumentKind.Regular, supply, null) });
        Assert.Equal(december, TaxDay.OfPurchase(DocumentKind.Cancellation, january, null, december));
        Assert.Equal(january, TaxDay.OfPurchase(DocumentKind.Correction, january, null, december));
    }

    [Fact]
    public void The_last_period_has_none_after_it()
    {
        Assert.False(new TaxPeriod(2999, TaxPeriodKind.Month, 12).HasNext);
        Assert.False(new TaxPeriod(2999, TaxPeriodKind.Quarter, 4).HasNext);
        Assert.True(new TaxPeriod(2999, TaxPeriodKind.Month, 11).HasNext);
        Assert.True(new TaxPeriod(2026, TaxPeriodKind.Month, 12).HasNext);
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

    [Theory]

    // different numbers of invoices in each month and one without any
    [InlineData("RE-{YYYY}-{MM}-{NNN}", "RE-2026-01-001/01-05 RE-2026-01-002/01-06 RE-2026-01-003/01-07 RE-2026-02-001/02-01 RE-2026-04-001/04-01 RE-2026-04-002/04-02", "")]
    [InlineData("RE-{YYYY}-{MM}-{NNN}", "RE-2026-10-001/10-01 RE-2026-11-001/11-01 RE-2026-11-003/11-05", "RE-2026-11-002")]
    [InlineData("RE-{YYYY}-{MM}-{NNN}", "RE-2026-11-001/11-01 RE-2026-11-004/11-05", "RE-2026-11-002-RE-2026-11-003")]

    // digits side by side: the year is no counter
    [InlineData("{YYYY}{NNNN}", "20260050/12-30 20270001/2027-01-02 20270003/2027-01-05", "20270002")]
    [InlineData("RE-{YY}{MM}-{NNN}", "RE-2612-088/12-30 RE-2701-001/2027-01-02 RE-2701-002/2027-01-03", "")]
    [InlineData("{NNNN}/{YYYY}", "0001/2026/03-01 0003/2026/03-02", "0002/2026")]

    // the pattern was changed in the year: the old numbers are judged by their shape, the new ones go on without a gap
    [InlineData("R{YYYY}-{NNNN}", "RE-2026-0001/01-05 RE-2026-0003/01-06 R2026-0004/02-01 R2026-0005/02-01", "RE-2026-0002")]

    // a counter per month, few invoices in each: the month of the documents is no counter, and a number missing in a month is found
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-09-001/09-01 RE-2026-09-002/09-02 RE-2026-09-003/09-03 RE-2026-10-001/10-01 RE-2026-10-003/10-02 RE-2026-11-001/11-01 RE-2026-12-001/12-01 RE-2026-12-002/12-02", "RE-2026-10-002")]
    [InlineData("RE-{YYYY}-{NNNN}", "RE-2026-11-001/11-01 RE-2026-11-003/11-02 RE-2026-12-001/12-01", "RE-2026-11-002")]
    [InlineData("RE-{YYYY}-{NNNN}", "R11001/11-01 R11002/11-02 R12001/12-01 R12003/12-02", "R12002")] // the month in front of the counter
    [InlineData("RE-{YYYY}-{NNNN}", "R202611-01/11-01 R202612-01/12-01 R202612-03/12-02 R202701-01/2027-01-03", "R202612-02")] // year and month in one run
    [InlineData("RE-{YYYY}-{NNNN}", "R2611001/11-01 R2612001/12-01 R2612003/12-02 R2701001/2027-01-03", "R2612002")] // all three in one
    [InlineData("RE-{YYYY}-{NNNN}", "001-11-2026/11-01 003-11-2026/11-02 001-12-2026/12-01", "002-11-2026")]

    // a counter that looks like a date only now and then stays one
    [InlineData("RE-{YYYY}-{NNNN}", "R1199/11-01 R1201/11-02", "R1200")]
    [InlineData("RE-{YYYY}-{NNNN}", "R10/10-01 R12/12-01", "R11")]
    public void The_pattern_of_the_range_says_which_digits_count(string pattern, string numbers, string expected)
    {
        var list = numbers.Split(' ').Select(n =>
        {
            var (number, date) = (n[..n.LastIndexOf('/')], n[(n.LastIndexOf('/') + 1)..]);
            return new RangeNumber(number, DateOnly.Parse(date.Length == 5 ? "2026-" + date : date, Inv.Culture), "invoicing.invoice", pattern);
        });

        Assert.Equal(expected, string.Join(' ', NumberGaps.Find(list).Select(g => g.First == g.Last ? g.First : g.First + "-" + g.Last)));
    }

    [Fact]
    public void Two_ranges_with_one_pattern_count_apart()
    {
        RangeNumber Of(string range, string number) => new(number, Day, range, "{YYYY}-{NNNN}");
        Assert.Equal(["2026-0002"], NumberGaps.Find([Of("a", "2026-0001"), Of("a", "2026-0003"), Of("b", "2026-0008")]).Select(g => g.First));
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
