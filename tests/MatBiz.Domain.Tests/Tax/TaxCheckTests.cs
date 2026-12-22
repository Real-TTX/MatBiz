using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class TaxCheckTests
{
    private const string CompanyVatId = "DE123456789";
    private const string PartnerVatId = "FR12345678901";

    /// <summary>A sale of a company in Germany with a VAT ID to a business in France with a VAT ID; each row changes one thing.</summary>
    private static TaxSituation Sale(string change) => change switch
    {
        "none" => new(TaxDirection.Output, false, CompanyVatId, false, "FR", true, PartnerVatId, SupplyKind.Goods),
        "no-buyer-vat-id" => new(TaxDirection.Output, false, CompanyVatId, false, "FR", true, null, SupplyKind.Goods),
        "bad-buyer-vat-id" => new(TaxDirection.Output, false, CompanyVatId, false, "FR", true, "FR", SupplyKind.Goods),
        "no-seller-vat-id" => new(TaxDirection.Output, false, null, false, "FR", true, PartnerVatId, SupplyKind.Goods),
        "buyer-de" => new(TaxDirection.Output, false, CompanyVatId, false, "DE", true, "DE987654321", SupplyKind.Goods),
        "buyer-ch" => new(TaxDirection.Output, false, CompanyVatId, false, "CH", true, null, SupplyKind.Goods),
        "small-business" => new(TaxDirection.Output, true, null, false, "DE", false, null, SupplyKind.Goods),
        "private" => new(TaxDirection.Output, false, CompanyVatId, false, "DE", false, null, SupplyKind.Service),
        "private-fr" => new(TaxDirection.Output, false, CompanyVatId, true, "FR", false, null, SupplyKind.Goods),
        "purchase" => new(TaxDirection.Input, false, CompanyVatId, false, "DE", true, null, SupplyKind.Goods),
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };

    [Theory]
    [InlineData("intra-eu-supply", "none", null, "")]
    [InlineData("intra-eu-supply", "no-buyer-vat-id", null, "tax_buyer_vat_id_missing")]
    [InlineData("intra-eu-supply", "bad-buyer-vat-id", null, "tax_buyer_vat_id_invalid")]
    [InlineData("intra-eu-supply", "no-seller-vat-id", null, "tax_seller_vat_id_missing")]
    [InlineData("intra-eu-supply", "buyer-de", null, "tax_buyer_country_not_allowed")]
    [InlineData("export", "none", null, "tax_buyer_country_not_allowed")]
    [InlineData("export", "buyer-ch", null, "")]
    [InlineData("outside-scope", "buyer-de", null, "tax_buyer_country_not_allowed")]
    [InlineData("taxable", "small-business", null, "tax_small_business_only")]
    [InlineData("small-business", "small-business", null, "")]
    [InlineData("small-business", "none", null, "tax_not_small_business")]
    [InlineData("exempt", "none", null, "tax_exemption_reason_missing")]
    [InlineData("exempt", "none", " ", "tax_exemption_reason_missing")]
    [InlineData("exempt", "none", "Steuerfrei nach § 4 Nr. 14 UStG", "")]
    [InlineData("reverse-charge", "private", null, "tax_buyer_not_business")]
    [InlineData("reverse-charge", "buyer-de", null, "")]
    [InlineData("eu-service", "private", null, "tax_buyer_vat_id_missing;tax_buyer_not_business;tax_buyer_country_not_allowed")]
    [InlineData("oss", "private-fr", null, "")]
    [InlineData("oss", "none", null, "tax_buyer_is_business")]
    [InlineData("input", "none", null, "tax_direction_mismatch")]
    [InlineData("input", "purchase", null, "")]
    [InlineData("luxury", "none", null, "tax_case_unknown")]
    public void The_case_finds_what_is_missing(string caseKey, string change, string? exemptionReason, string expected)
    {
        var problems = TaxEngine.Check(TaxProfiles.Germany, caseKey, Sale(change), exemptionReason);

        Assert.Equal(expected.Split(';', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            problems.Select(p => p.Code).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_problem_names_its_field()
    {
        var problems = TaxEngine.Check(TaxProfiles.Germany, TaxCaseKeys.IntraEuSupply, Sale("no-buyer-vat-id"), null);

        Assert.Equal(new TaxProblem(TaxProblems.BuyerVatIdMissing, nameof(TaxSituation.PartnerVatId)), Assert.Single(problems));
    }

    [Fact]
    public void Greece_counts_as_an_eu_country_with_either_code()
    {
        foreach (var country in new[] { "GR", "el" })
        {
            var situation = new TaxSituation(TaxDirection.Output, false, CompanyVatId, false, country, true, "EL123456789", SupplyKind.Goods);
            Assert.Empty(TaxEngine.Check(TaxProfiles.Germany, TaxCaseKeys.IntraEuSupply, situation, null));
            Assert.Equal(TaxCaseKeys.IntraEuSupply, TaxEngine.Suggest(TaxProfiles.Germany, situation));
        }
    }
}
