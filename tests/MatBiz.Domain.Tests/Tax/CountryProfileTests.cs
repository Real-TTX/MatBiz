using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBill.Domain.Billing;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The profiles of Austria and Switzerland (X-04): rates with their periods, every case, the small business limits, the rounding.</summary>
public sealed class CountryProfileTests
{
    private static readonly TaxProfile At = TaxProfiles.Austria;
    private static readonly TaxProfile Ch = TaxProfiles.Switzerland;

    private static TaxProfile Of(string country) => TaxProfiles.Find(country)!;

    [Theory]
    [InlineData("AT", "standard", "2026-12-22", "20")]
    [InlineData("AT", "reduced", "2026-12-22", "10")]
    [InlineData("AT", "reduced-second", "2026-12-22", "13")]
    [InlineData("AT", "basic-food", "2026-07-01", "4.9")]
    [InlineData("AT", "basic-food", "2026-12-22", "4.9")]
    [InlineData("AT", "basic-food", "2026-06-30", "tax_rate_missing")]
    [InlineData("AT", "restaurant-food", "2026-12-22", "10")]
    [InlineData("AT", "accommodation", "2026-12-22", "10")]
    [InlineData("AT", "standard", "2022-01-01", "20")]
    [InlineData("AT", "standard", "2021-12-31", "tax_rate_missing")]
    [InlineData("AT", "accommodation", "2021-12-31", "tax_rate_missing")]
    [InlineData("AT", "restaurant-food", "2021-08-10", "tax_rate_missing")]
    [InlineData("AT", "restaurant-food", "2022-01-01", "10")]
    [InlineData("AT", "zero", "2026-12-22", "tax_class_unknown")]
    [InlineData("AT", "luxury", "2026-12-22", "tax_class_unknown")]
    [InlineData("CH", "standard", "2026-12-22", "8.1")]
    [InlineData("CH", "reduced", "2026-12-22", "2.6")]
    [InlineData("CH", "accommodation", "2026-12-22", "3.8")]
    [InlineData("CH", "standard", "2024-01-01", "8.1")]
    [InlineData("CH", "standard", "2023-12-31", "tax_rate_missing")]
    [InlineData("CH", "restaurant-food", "2026-12-22", "tax_class_unknown")]
    [InlineData("CH", "basic-food", "2026-12-22", "tax_class_unknown")]
    public void The_rate_follows_the_country_and_the_date_of_supply(string country, string rateClass, string date, string expected)
    {
        var result = TaxEngine.Decide(Of(country), TaxCaseKeys.Taxable, rateClass, DateOnly.Parse(date, Inv.Culture));

        Assert.Equal(expected, result.IsOk ? result.Value!.Percent.ToString(Inv.Culture) : result.Problem!.Code);
    }

    [Theory]
    [InlineData("AT", "taxable,exempt,small-business,reverse-charge,eu-service,intra-eu-supply,export,outside-scope,margin,oss,input,input-reverse-charge,input-intra-eu,input-none")]
    [InlineData("CH", "taxable,exempt,small-business,export,outside-scope,margin,input,input-reverse-charge,input-none")]
    public void The_country_has_its_cases(string country, string expected)
    {
        Assert.Equal(expected.Split(','), Of(country).Cases.Select(c => c.Key));
    }

    [Fact]
    public void Every_value_names_its_source_and_what_is_to_check()
    {
        TaxCategory[] categories = [TaxCategory.S, TaxCategory.Z, TaxCategory.E, TaxCategory.AE, TaxCategory.K, TaxCategory.G, TaxCategory.O];
        foreach (var profile in new[] { At, Ch })
        {
            Assert.NotEmpty(profile.Sources);
            Assert.All(profile.Rates, r => Assert.Contains("gelesen 2026-12-22", r.Source));
            Assert.All(profile.SmallBusinessLimits, l => Assert.Contains("gelesen 2026-12-22", l.Source));
            foreach (var taxCase in profile.Cases)
            {
                Assert.Contains(taxCase.Category, categories);
                Assert.Contains(nameof(TaxCase.Reporting), taxCase.ToCheck);
                Assert.Empty(taxCase.DatevKeys);
                Assert.True(TaxTexts.Has(profile.CaseNameKey(taxCase.Key)), "name of " + taxCase.Key);
                if (taxCase.NoteKey is not null)
                {
                    Assert.True(TaxTexts.Has(taxCase.NoteKey), "note of " + taxCase.Key);
                    Assert.Contains(nameof(TaxCase.NoteKey), taxCase.ToCheck);
                }
            }

            foreach (var rateClass in profile.Rates.Select(r => r.RateClass).Distinct())
            {
                Assert.True(TaxTexts.Has(profile.ClassNameKey(rateClass)), "name of " + rateClass);
            }
        }

        // German texts of Switzerland have no sharp s (de-CH), and the word for the tax there is MWST.
        Assert.All(TaxTexts.Texts.Where(t => t.Key.Contains(".ch.", StringComparison.Ordinal)), t => Assert.DoesNotContain("\u00df", t.Value.De));
        Assert.Equal("MWST", TaxTexts.Get(Ch.TaxNameKey!));
        Assert.Null(At.TaxNameKey);
        Assert.Equal("tax.case.at.small-business", At.CaseNameKey(TaxCaseKeys.SmallBusiness));
        Assert.Equal("tax.case.taxable", At.CaseNameKey(TaxCaseKeys.Taxable));
        Assert.Equal("tax.case.small-business", TaxProfiles.Germany.CaseNameKey(TaxCaseKeys.SmallBusiness));
    }

    [Fact]
    public void A_vat_id_of_the_own_country_is_no_intra_community_supply()
    {
        // a business in Graz entered with the country DE: the UID shows that it is domestic
        var situation = new TaxSituation(TaxDirection.Output, false, "ATU12345678", false, "DE", true, "ATU87654321", SupplyKind.Goods);

        Assert.Equal([TaxProblems.BuyerVatIdDomestic], TaxEngine.Check(At, TaxCaseKeys.IntraEuSupply, situation, null).Select(p => p.Code));
        Assert.Empty(TaxEngine.Check(At, TaxCaseKeys.IntraEuSupply, situation with { PartnerVatId = "DE318204667" }, null));

        // Germany keeps its result for a German VAT ID with the country DE (the country is refused, nothing more)
        var german = new TaxSituation(TaxDirection.Output, false, "DE123456789", false, "DE", true, "DE987654321", SupplyKind.Goods);
        Assert.Equal([TaxProblems.BuyerCountryNotAllowed], TaxEngine.Check(TaxProfiles.Germany, TaxCaseKeys.IntraEuSupply, german, null).Select(p => p.Code));
    }

    [Fact]
    public void Every_case_and_class_of_every_profile_has_a_name_in_both_languages()
    {
        foreach (var profile in TaxProfiles.All)
        {
            foreach (var key in profile.Cases.Select(c => profile.CaseNameKey(c.Key)).Concat(profile.Rates.Select(r => profile.ClassNameKey(r.RateClass))))
            {
                Assert.True(TaxTexts.Has(key), profile.Country + ": " + key);
                Assert.NotEqual(key, TaxTexts.Get(key, "de"));
                Assert.NotEqual(key, TaxTexts.Get(key, "en"));
            }
        }

        Assert.Equal("Ermäßigter Satz 10 %", TaxTexts.Get(At.ClassNameKey(TaxRateClasses.Reduced)));
        Assert.Equal("Ermäßigter Satz 13 %", TaxTexts.Get(At.ClassNameKey(TaxRateClasses.ReducedSecond)));
        Assert.Equal("Sondersatz Beherbergung", TaxTexts.Get(Ch.ClassNameKey(TaxRateClasses.Accommodation)));
        Assert.Equal(("UID-Nr.", "MWST-Nr."), (TaxTexts.Get(At.VatIdLabelKey!), TaxTexts.Get(Ch.VatIdLabelKey!)));
        Assert.Equal((true, false, false), (TaxProfiles.Germany.TaxNumberReplacesVatId, At.TaxNumberReplacesVatId, Ch.TaxNumberReplacesVatId));
        Assert.Equal((10_000m, (decimal?)null, (decimal?)null), (At.BuyerVatIdAbove!.Value, TaxProfiles.Germany.BuyerVatIdAbove, Ch.BuyerVatIdAbove));
        Assert.True(Ch.IsInland("LI") && Ch.IsInland("ch") && !Ch.IsInland("DE") && !At.IsInland("LI"));

        // an invoice of a small amount needs fewer details; only the German limit is known, and only in its currency
        Assert.True(TaxProfiles.Germany.IsSmallInvoice(250m, "eur") && TaxProfiles.Germany.IsSmallInvoice(-250m, "EUR") && TaxProfiles.Germany.With().IsSmallInvoice(1m, "EUR"));
        Assert.False(TaxProfiles.Germany.IsSmallInvoice(250.01m, "EUR") || TaxProfiles.Germany.IsSmallInvoice(1m, "USD") || At.IsSmallInvoice(1m, "EUR") || Ch.IsSmallInvoice(1m, "CHF"));

        // the form of a postal code: a notice at the document when a contact's country does not fit it
        Assert.True(TaxProfiles.Germany.PostalCodeFits("20457") && Ch.PostalCodeFits("6006") && At.PostalCodeFits(" 1010 ") && Ch.PostalCodeFits(null));
        Assert.False(TaxProfiles.Germany.PostalCodeFits("6006") || Ch.PostalCodeFits("80331") || At.PostalCodeFits("A-1010"));
    }

    [Fact]
    public void The_cases_carry_the_fields_of_the_austrian_return()
    {
        var taxable = At.Case(TaxCaseKeys.Taxable)!;
        Assert.Equal(["022", "029", "006", "124"], new[] { 20m, 10m, 13m, 4.9m }.Select(p => taxable.ReportFields(p)!.BaseField));
        Assert.Equal("017", At.Case(TaxCaseKeys.IntraEuSupply)!.ReportFields(0m)!.BaseField);
        Assert.Equal("011", At.Case(TaxCaseKeys.Export)!.ReportFields(0m)!.BaseField);
        Assert.Equal("021", At.Case(TaxCaseKeys.ReverseCharge)!.ReportFields(0m)!.BaseField);
        Assert.Equal("060", At.Case(TaxCaseKeys.Input)!.ReportFields(20m)!.InputTaxField);
        Assert.Equal(("057", "066"), (At.Case(TaxCaseKeys.InputReverseCharge)!.ReportFields(20m)!.TaxField, At.Case(TaxCaseKeys.InputReverseCharge)!.ReportFields(20m)!.InputTaxField));
        Assert.Equal(("125", "065"), (At.Case(TaxCaseKeys.InputIntraEu)!.ReportFields(4.9m)!.BaseField, At.Case(TaxCaseKeys.InputIntraEu)!.ReportFields(4.9m)!.InputTaxField));
        Assert.Equal("070", At.Case(TaxCaseKeys.InputIntraEu)!.ReportFields(20m)!.BaseField);
        Assert.Empty(At.Case(TaxCaseKeys.EuService)!.Reporting);
        Assert.True(At.Case(TaxCaseKeys.IntraEuSupply)!.RecapitulativeStatement);
        Assert.Equal(TaxTexts.NoteReverseCharge, At.Case(TaxCaseKeys.ReverseCharge)!.NoteKey);
        Assert.All(Ch.Cases, c => Assert.Empty(c.Reporting));
    }

    [Fact]
    public void The_small_business_limits_are_the_ones_of_the_law()
    {
        var at = Assert.Single(At.SmallBusinessLimits);
        Assert.Equal((new DateOnly(2025, 1, 1), 55_000m, 60_500m, true), (at.ValidFrom, at.PreviousYear, at.CurrentYear, at.Gross));
        Assert.Empty(at.ToCheck);

        var ch = Assert.Single(Ch.SmallBusinessLimits);
        Assert.Equal((100_000m, 100_000m, false), (ch.PreviousYear, ch.CurrentYear, ch.Gross));
        Assert.Contains(nameof(SmallBusinessLimit.CurrentYear), ch.ToCheck);
    }

    [Fact]
    public void Currency_rounding_and_payment_part_belong_to_the_profile()
    {
        Assert.Equal(("EUR", 0.01m, PaymentSlip.None, true), (At.Currency, At.CashRounding, At.PaymentSlip, At.InEu));
        Assert.Equal(("CHF", 0.05m, PaymentSlip.SwissQrBill, false), (Ch.Currency, Ch.CashRounding, Ch.PaymentSlip, Ch.InEu));
        Assert.Equal(PaymentSlip.None, TaxProfiles.Germany.PaymentSlip);
        Assert.Equal(0.05m, TaxProfiles.CashRoundingOf("chf"));
        Assert.Equal(0.01m, TaxProfiles.CashRoundingOf("EUR"));
        Assert.Equal(0.01m, TaxProfiles.CashRoundingOf("USD"));
        Assert.Equal(0.01m, TaxProfiles.CashRoundingOf(null));
        Assert.Same(At, TaxProfiles.Find(" at "));
        Assert.Same(Ch, TaxProfiles.Find("CH"));
        Assert.Null(TaxProfiles.Find("LI"));

        // With keeps what belongs to the country.
        var own = Ch.With(rates: [new TaxRate("CH", "zero", 0m, new DateOnly(2024, 1, 1), null)]);
        Assert.Equal((Ch.TaxNameKey, Ch.PaymentSlip, Ch.ServiceToConsumerAbroad, Ch.TextVariant, Ch.CashRounding),
            (own.TaxNameKey, own.PaymentSlip, own.ServiceToConsumerAbroad, own.TextVariant, own.CashRounding));
    }

    [Theory]
    [InlineData("12.32", "0.05", "12.30")]
    [InlineData("12.33", "0.05", "12.35")]
    [InlineData("12.375", "0.05", "12.40")]
    [InlineData("12.325", "0.05", "12.35")]
    [InlineData("12.30", "0.05", "12.30")]
    [InlineData("-12.33", "0.05", "-12.35")]
    [InlineData("0.02", "0.05", "0.00")]
    [InlineData("12.345", "0.01", "12.35")]
    [InlineData("12.33", "0.01", "12.33")]
    public void Cash_is_rounded_to_its_smallest_amount(string amount, string step, string expected)
    {
        Assert.Equal(Inv.Dec(expected), TaxMath.CashRound(Inv.Dec(amount), Inv.Dec(step)));
    }

    [Theory]
    [InlineData("CH", "100.33", "net", "8.13", "108.46", "-0.01", "108.45")]
    [InlineData("CH", "100.00", "net", "8.10", "108.10", "0", "108.10")]
    [InlineData("CH", "10.80", "gross", "0.81", "10.80", "0", "10.80")]
    [InlineData("CH", "10.83", "gross", "0.81", "10.83", "0.02", "10.85")]
    [InlineData("AT", "100.33", "net", "20.07", "120.40", "0", "120.40")]
    [InlineData("AT", "100.34", "net", "20.07", "120.41", "0", "120.41")]
    public void A_document_rounds_only_the_amount_to_pay(string country, string amount, string mode, string tax, string gross, string rounding, string payable)
    {
        var profile = Of(country);
        var decision = TaxEngine.Decide(profile, TaxCaseKeys.Taxable, TaxRateClasses.Standard, new DateOnly(2026, 12, 22)).Value!;

        var totals = DocumentMath.Totals([new DocumentAmount(decision, Inv.Dec(amount))], mode == "gross" ? PriceMode.Gross : PriceMode.Net, null, profile);

        Assert.Equal((Inv.Dec(tax), Inv.Dec(gross), Inv.Dec(rounding), Inv.Dec(payable)), (totals.Tax, totals.Gross, totals.Rounding, totals.Payable));
    }

    // A company with a VAT ID in Austria (ATU…) or Switzerland (CHE…); each row names the partner and what it buys.
    [Theory]
    [InlineData("AT", "out", false, "AT", true, false, "goods", "taxable")]
    [InlineData("AT", "out", true, "AT", false, false, "goods", "small-business")]
    [InlineData("AT", "out", false, "DE", true, true, "goods", "intra-eu-supply")]
    [InlineData("AT", "out", false, "DE", true, true, "service", "eu-service")]
    [InlineData("AT", "out", false, "DE", false, false, "goods", "taxable")]
    [InlineData("AT", "out", false, "CH", true, false, "goods", "export")]
    [InlineData("AT", "out", false, "CH", true, false, "service", "outside-scope")]
    [InlineData("AT", "out", false, "CH", false, false, "service", "taxable")]
    [InlineData("AT", "in", false, "DE", true, true, "goods", "input-intra-eu")]
    [InlineData("AT", "in", false, "AT", true, false, "goods", "input")]
    [InlineData("CH", "out", false, "CH", true, false, "goods", "taxable")]
    [InlineData("CH", "out", true, "CH", false, false, "service", "small-business")]
    [InlineData("CH", "out", false, "DE", true, true, "goods", "export")]
    [InlineData("CH", "out", false, "AT", false, false, "goods", "export")]
    [InlineData("CH", "out", false, "DE", true, true, "service", "outside-scope")]
    [InlineData("CH", "out", false, "DE", false, false, "service", "outside-scope")]
    [InlineData("CH", "in", false, "CH", true, false, "goods", "input")]
    [InlineData("CH", "out", false, "LI", true, false, "goods", "taxable")]
    [InlineData("CH", "out", false, "LI", false, false, "service", "taxable")]
    [InlineData("CH", "in", false, "LI", true, false, "goods", "input")]
    [InlineData("CH", "in", false, "DE", true, true, "goods", "input-none")]
    [InlineData("CH", "in", false, "DE", true, true, "service", "input-none")]
    public void The_engine_suggests_a_case_of_the_country(string country, string direction, bool smallBusiness, string partner, bool business,
        bool partnerVatId, string supply, string expected)
    {
        var profile = Of(country);
        var situation = new TaxSituation(
            direction == "in" ? TaxDirection.Input : TaxDirection.Output,
            smallBusiness,
            country == "AT" ? "ATU12345678" : "CHE-123.456.789 MWST",
            false,
            partner,
            business,
            partnerVatId ? partner + "123456789" : null,
            supply == "goods" ? SupplyKind.Goods : SupplyKind.Service);

        var suggested = TaxEngine.Suggest(profile, situation);

        Assert.Equal(expected, suggested);
        Assert.NotNull(profile.Case(suggested));
    }

    // Each row: the country of the company, the case, the partner (country, business, VAT ID), and what is missing.
    [Theory]
    [InlineData("AT", "intra-eu-supply", "DE", true, true, false, "")]
    [InlineData("AT", "intra-eu-supply", "DE", true, false, false, "tax_buyer_vat_id_missing")]
    [InlineData("AT", "intra-eu-supply", "AT", true, true, false, "tax_buyer_country_not_allowed")]
    [InlineData("AT", "export", "DE", true, false, false, "tax_buyer_country_not_allowed")]
    [InlineData("AT", "export", "CH", false, false, false, "")]
    [InlineData("AT", "reverse-charge", "AT", true, true, false, "")]
    [InlineData("AT", "reverse-charge", "AT", true, false, false, "tax_buyer_vat_id_missing")]
    [InlineData("AT", "reverse-charge", "AT", false, true, false, "tax_buyer_not_business")]
    [InlineData("AT", "small-business", "AT", false, false, true, "")]
    [InlineData("AT", "small-business", "AT", false, false, false, "tax_not_small_business")]
    [InlineData("AT", "taxable", "AT", false, false, true, "tax_small_business_only")]
    [InlineData("AT", "oss", "DE", false, false, false, "")]
    [InlineData("AT", "exempt", "AT", false, false, false, "tax_exemption_reason_missing")]
    [InlineData("CH", "export", "DE", true, false, false, "")]
    [InlineData("CH", "export", "CH", true, false, false, "tax_buyer_country_not_allowed")]
    [InlineData("CH", "export", "LI", true, false, false, "tax_buyer_country_not_allowed")]
    [InlineData("CH", "outside-scope", "LI", true, false, false, "tax_buyer_country_not_allowed")]
    [InlineData("CH", "outside-scope", "FR", false, false, false, "")]
    [InlineData("CH", "outside-scope", "CH", true, false, false, "tax_buyer_country_not_allowed")]
    [InlineData("CH", "small-business", "CH", false, false, true, "")]
    [InlineData("CH", "taxable", "CH", false, false, true, "tax_small_business_only")]
    [InlineData("CH", "exempt", "CH", false, false, false, "tax_exemption_reason_missing")]
    [InlineData("CH", "intra-eu-supply", "DE", true, true, false, "tax_case_unknown")]
    [InlineData("CH", "oss", "DE", false, false, false, "tax_case_unknown")]
    [InlineData("CH", "reverse-charge", "CH", true, true, false, "tax_case_unknown")]
    public void Every_case_of_the_country_finds_what_is_missing(string country, string caseKey, string partner, bool business, bool partnerVatId,
        bool smallBusiness, string expected)
    {
        var situation = new TaxSituation(TaxDirection.Output, smallBusiness, country == "AT" ? "ATU12345678" : "CHE123456789MWST", false, partner,
            business, partnerVatId ? partner + "123456789" : null, SupplyKind.Goods);

        var problems = TaxEngine.Check(Of(country), caseKey, situation, null);

        Assert.Equal(expected, string.Join(';', problems.Select(p => p.Code)));
    }

    [Theory]
    [InlineData("AT", "eu-service", "reduced-second", "0", "AE", "tax.note.reverse-charge")]
    [InlineData("AT", "intra-eu-supply", "standard", "0", "K", "tax.note.at.intra-eu-supply")]
    [InlineData("AT", "export", "standard", "0", "G", "tax.note.at.export")]
    [InlineData("AT", "small-business", "standard", "0", "E", "tax.note.at.small-business")]
    [InlineData("AT", "taxable", "basic-food", "4.9", "S", "")]
    [InlineData("AT", "input-reverse-charge", "standard", "20", "AE", "")]
    [InlineData("CH", "taxable", "accommodation", "3.8", "S", "")]
    [InlineData("CH", "export", "standard", "0", "G", "tax.note.ch.export")]
    [InlineData("CH", "outside-scope", "standard", "0", "O", "tax.note.ch.outside-scope")]
    [InlineData("CH", "margin", "standard", "0", "E", "tax.note.ch.margin")]
    [InlineData("CH", "input-reverse-charge", "standard", "8.1", "AE", "")]
    public void Every_case_of_the_country_decides_rate_category_and_note(string country, string caseKey, string rateClass, string percent, string category, string note)
    {
        var decision = TaxEngine.Decide(Of(country), caseKey, rateClass, new DateOnly(2026, 12, 22)).Value!;

        Assert.Equal((Inv.Dec(percent), Enum.Parse<TaxCategory>(category), note), (decision.Percent, decision.Category, decision.NoteKey ?? string.Empty));
    }

    /// <summary>A line of the margin scheme names the rule on paper in place of a rate (E-01); every other case names its rate.</summary>
    [Theory]
    [InlineData("DE", "\u00a7 25a")]
    [InlineData("AT", "\u00a7 24")]
    [InlineData("CH", "Art. 24a")]
    public void Only_the_margin_scheme_has_a_mark_in_place_of_the_rate(string country, string mark)
    {
        var profile = Of(country);
        Assert.Equal(mark, TaxTexts.Get(profile.CaseMarkKey(TaxCaseKeys.Margin)!));
        Assert.All(profile.Cases.Where(c => c.Key != TaxCaseKeys.Margin), c => Assert.Null(profile.CaseMarkKey(c.Key)));
    }
}
