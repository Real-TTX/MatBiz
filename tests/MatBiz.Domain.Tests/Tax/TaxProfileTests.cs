using System.Text.Json;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class TaxProfileTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;

    [Fact]
    public void Every_case_of_the_german_profile_is_complete()
    {
        TaxCategory[] categories = [TaxCategory.S, TaxCategory.Z, TaxCategory.E, TaxCategory.AE, TaxCategory.K, TaxCategory.G, TaxCategory.O];

        Assert.Equal(14, De.Cases.Count);
        Assert.Equal(De.Cases.Count, De.Cases.Select(c => c.Key).Distinct(StringComparer.Ordinal).Count());
        foreach (var taxCase in De.Cases)
        {
            Assert.Contains(taxCase.Category, categories);
            Assert.True(TaxTexts.Has(TaxTexts.CaseName(taxCase.Key)), "name of " + taxCase.Key);
            if (taxCase.NoteKey is not null)
            {
                Assert.True(TaxTexts.Has(taxCase.NoteKey), "note of " + taxCase.Key);
            }

            // Fields of the VAT return and DATEV keys are assumptions until a tax adviser confirms them (S-04).
            Assert.Contains(nameof(TaxCase.Reporting), taxCase.ToCheck);
            Assert.Contains(nameof(TaxCase.DatevKeys), taxCase.ToCheck);
        }

        foreach (var rateClass in De.Rates.Select(r => r.RateClass).Distinct())
        {
            Assert.True(TaxTexts.Has(TaxTexts.ClassName(rateClass)), "name of " + rateClass);
        }

        Assert.Equal(27, EuCountries.All.Count);
        Assert.Equal(27, EuCountries.All.Distinct().Count());
        Assert.Contains("DE", EuCountries.All);
        Assert.DoesNotContain("CH", EuCountries.All);
    }

    [Fact]
    public void The_cases_carry_the_data_of_the_table()
    {
        Assert.Equal(
            [
                "taxable", "exempt", "small-business", "reverse-charge", "eu-service", "intra-eu-supply", "export", "outside-scope", "margin",
                "oss", "input", "input-reverse-charge", "input-intra-eu", "input-none",
            ],
            De.Cases.Select(c => c.Key));

        var taxable = De.Case(TaxCaseKeys.Taxable)!;
        Assert.Equal("81", taxable.ReportFields(19m)!.BaseField);
        Assert.Equal("86", taxable.ReportFields(7m)!.BaseField);
        Assert.Equal("87", taxable.ReportFields(0m)!.BaseField);
        Assert.Equal(("35", "36"), (taxable.ReportFields(16m)!.BaseField, taxable.ReportFields(16m)!.TaxField));
        Assert.Equal("3", taxable.DatevKey(19m));
        Assert.Equal("2", taxable.DatevKey(7m));
        Assert.Null(taxable.DatevKey(0m));

        var input = De.Case(TaxCaseKeys.Input)!;
        Assert.Equal("66", input.ReportFields(19m)!.InputTaxField);
        Assert.Equal(("9", "8"), (input.DatevKey(19m), input.DatevKey(7m)));

        var acquisition = De.Case(TaxCaseKeys.InputIntraEu)!;
        Assert.True(acquisition.SelfAssessed);
        Assert.Equal(("89", "61"), (acquisition.ReportFields(19m)!.BaseField, acquisition.ReportFields(19m)!.InputTaxField));
        Assert.Equal("93", acquisition.ReportFields(7m)!.BaseField);
        Assert.Null(acquisition.ReportFields(16m));

        var reverse = De.Case(TaxCaseKeys.InputReverseCharge)!;
        Assert.Equal(("84", "85", "67"), (reverse.ReportFields(19m)!.BaseField, reverse.ReportFields(19m)!.TaxField, reverse.ReportFields(19m)!.InputTaxField));

        Assert.True(De.Case(TaxCaseKeys.IntraEuSupply)!.RecapitulativeStatement);
        Assert.True(De.Case(TaxCaseKeys.EuService)!.RecapitulativeStatement);
        Assert.False(De.Case(TaxCaseKeys.Export)!.RecapitulativeStatement);
        Assert.Empty(De.Case(TaxCaseKeys.SmallBusiness)!.Reporting);
        Assert.Null(De.Case(TaxCaseKeys.Oss)!.ReportFields(20m));

        var margin = De.Case(TaxCaseKeys.Margin)!;
        Assert.Equal((TaxCategory.E, "VATEX-EU-F"), (margin.Category, margin.ExemptionCode));
        Assert.Contains(nameof(TaxCase.ExemptionCode), margin.ToCheck);
        Assert.Contains(nameof(TaxCase.Reporting), margin.ToCheck);
        Assert.Equal(De.Case(TaxCaseKeys.Taxable)!.Reporting.Where(r => r.Percent != 0m).Select(r => (r.Percent, r.BaseField, r.TaxField)), margin.Reporting.Select(r => (r.Percent, r.BaseField, r.TaxField)));
        Assert.True(margin.Requires.HasFlag(TaxRequirement.LineOnly));

        Assert.Equal([nameof(TaxRate.ValidFrom)], De.Rates.Single(r => r.RateClass == "restaurant-food" && r.Percent == 19m).ToCheck);
        Assert.Equal(("EUR", 0.01m), (De.Currency, De.CashRounding));
        Assert.Equal(new SmallBusinessLimit(new DateOnly(2025, 1, 1), 25_000m, 100_000m), Assert.Single(De.SmallBusinessLimits));
    }

    [Fact]
    public void The_profile_is_found_by_country()
    {
        Assert.Same(De, TaxProfiles.Find("DE"));
        Assert.Same(De, TaxProfiles.Find(" de "));
        Assert.Same(TaxProfiles.Austria, TaxProfiles.Find("AT"));
        Assert.Same(TaxProfiles.Switzerland, TaxProfiles.Find("CH"));
        Assert.Null(TaxProfiles.Find("FR"));
        Assert.Null(TaxProfiles.Find(null));
    }

    [Fact]
    public void With_replaces_by_key_and_adds_rates()
    {
        var day = new DateOnly(2026, 12, 13);
        var ownTaxable = De.Case(TaxCaseKeys.Taxable)! with { DatevKeys = [new(19m, "93")] };
        var profile = De.With(
            rates: [new TaxRate("fr", "standard", 20m, new DateOnly(2021, 1, 1), null), new TaxRate("DE", "standard", 18m, new DateOnly(2021, 1, 1), null)],
            cases: [ownTaxable, ownTaxable with { Key = "own-case", Sort = 5 }]);

        Assert.Equal(18m, profile.Rate("standard", day)!.Percent);
        Assert.Equal(20m, profile.Rate("standard", day, "FR")!.Percent);
        Assert.Equal("93", profile.Case(TaxCaseKeys.Taxable)!.DatevKey(19m));
        Assert.Equal(De.Cases.Count + 1, profile.Cases.Count);
        Assert.Equal("own-case", profile.Cases[0].Key);
        Assert.Equal(De.Rates.Count + 1, profile.Rates.Count);

        // The profile itself stays as it was.
        Assert.Equal(19m, De.Rate("standard", day)!.Percent);
        Assert.Equal("3", De.Case(TaxCaseKeys.Taxable)!.DatevKey(19m));
    }

    [Fact]
    public void Oss_takes_the_rate_of_the_destination_country()
    {
        var day = new DateOnly(2026, 12, 13);

        var without = TaxEngine.Decide(De, TaxCaseKeys.Oss, TaxRateClasses.Standard, day, "FR");
        Assert.Equal(TaxProblems.RateMissing, without.Problem!.Code);
        Assert.Equal(TaxProblems.RateMissing, TaxEngine.Decide(De, TaxCaseKeys.Oss, TaxRateClasses.Standard, day).Problem!.Code);

        var profile = De.With(rates: [new TaxRate("FR", TaxRateClasses.Standard, 20m, new DateOnly(2021, 1, 1), null)]);
        var with = TaxEngine.Decide(profile, TaxCaseKeys.Oss, TaxRateClasses.Standard, day, "fr");
        Assert.Equal((20m, TaxCategory.S), (with.Value!.Percent, with.Value.Category));
    }

    [Fact]
    public void A_decision_carries_case_class_category_and_note()
    {
        var day = new DateOnly(2026, 12, 13);

        Assert.Equal(new TaxDecision("taxable", "zero", 0m, TaxCategory.Z, null, null, false),
            TaxEngine.Decide(De, TaxCaseKeys.Taxable, TaxRateClasses.Zero, day).Value);
        Assert.Equal(new TaxDecision("reverse-charge", "standard", 0m, TaxCategory.AE, null, TaxTexts.NoteReverseCharge, false),
            TaxEngine.Decide(De, TaxCaseKeys.ReverseCharge, TaxRateClasses.Standard, day).Value);
        Assert.Equal(new TaxDecision("export", null, 0m, TaxCategory.G, null, TaxTexts.NoteExport, false),
            TaxEngine.Decide(De, TaxCaseKeys.Export, null, day).Value);
        Assert.Equal(TaxProblems.CaseUnknown, TaxEngine.Decide(De, "luxury", TaxRateClasses.Standard, day).Problem!.Code);
        Assert.Equal(TaxProblems.ClassUnknown, TaxEngine.Decide(De, TaxCaseKeys.Taxable, null, day).Problem!.Code);
        Assert.Equal(TaxProblems.ClassUnknown, TaxEngine.Decide(De, TaxCaseKeys.Margin, "luxury", day).Problem!.Code);
    }

    [Fact]
    public void Enums_travel_as_text()
    {
        var decision = TaxEngine.Decide(De, TaxCaseKeys.InputIntraEu, TaxRateClasses.Standard, new DateOnly(2026, 12, 13)).Value!;
        var json = JsonSerializer.Serialize(decision);

        Assert.Contains("\"Category\":\"K\"", json, StringComparison.Ordinal);
        Assert.Equal(decision, JsonSerializer.Deserialize<TaxDecision>(json));
        Assert.Equal("\"Gross\"", JsonSerializer.Serialize(PriceMode.Gross));
        var requires = TaxRequirement.BuyerInEu | TaxRequirement.BuyerVatId;
        Assert.Equal("\"BuyerVatId, BuyerInEu\"", JsonSerializer.Serialize(requires));
        Assert.Equal(requires, JsonSerializer.Deserialize<TaxRequirement>("\"BuyerInEu, BuyerVatId\""));
    }

    [Fact]
    public void Texts_come_in_both_languages()
    {
        Assert.Equal("Gemäß § 19 UStG wird keine Umsatzsteuer berechnet.", TaxTexts.Get(TaxTexts.NoteSmallBusiness, "de"));
        Assert.Equal("Steuerschuldnerschaft des Leistungsempfängers", TaxTexts.Get(TaxTexts.NoteReverseCharge));
        Assert.Equal("Reverse charge (section 13b UStG)", TaxTexts.Get(TaxTexts.CaseName(TaxCaseKeys.ReverseCharge), "en"));
        Assert.Equal("Regelsatz", TaxTexts.Get(TaxTexts.ClassName(TaxRateClasses.Standard), "de-DE"));
        Assert.Equal("tax.unknown", TaxTexts.Get("tax.unknown", "en"));
        Assert.All(TaxTexts.Texts.Keys, key => Assert.True(TaxTexts.Has(key), key));
    }
}
