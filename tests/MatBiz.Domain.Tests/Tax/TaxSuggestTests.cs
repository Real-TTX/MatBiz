using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Tax;

public sealed class TaxSuggestTests
{
    private const string CompanyVatId = "DE123456789";
    private const string PartnerVatId = "FR12345678901";

    // A company in Germany with a VAT ID; each row changes what it says.
    [Theory]
    [InlineData("out", true, true, false, "DE", false, false, "goods", "small-business")]
    [InlineData("out", false, true, false, "DE", true, false, "goods", "taxable")]
    [InlineData("out", false, true, false, "DE", false, false, "service", "taxable")]
    [InlineData("out", false, true, false, "FR", true, true, "goods", "intra-eu-supply")]
    [InlineData("out", false, true, false, "FR", true, true, "service", "eu-service")]
    [InlineData("out", false, true, false, "FR", true, false, "goods", "taxable")]
    [InlineData("out", false, true, false, "FR", true, false, "service", "taxable")]
    [InlineData("out", false, true, false, "FR", false, false, "goods", "taxable")]
    [InlineData("out", false, true, true, "FR", false, false, "goods", "oss")]
    [InlineData("out", false, true, false, "CH", false, false, "goods", "export")]
    [InlineData("out", false, true, false, "CH", true, false, "goods", "export")]
    [InlineData("out", false, true, false, "CH", true, false, "service", "outside-scope")]
    [InlineData("out", false, false, false, "FR", true, true, "goods", "taxable")]
    [InlineData("out", false, false, false, "FR", true, true, "service", "taxable")]
    [InlineData("in", false, true, false, "DE", true, false, "goods", "input")]
    [InlineData("in", false, true, false, "FR", true, true, "goods", "input-intra-eu")]
    [InlineData("in", false, true, false, "FR", true, true, "service", "input-reverse-charge")]
    [InlineData("in", true, true, false, "DE", true, false, "goods", "input-none")]
    [InlineData("in", true, true, false, "FR", true, true, "service", "input-none")]
    public void The_engine_suggests_a_case(string direction, bool smallBusiness, bool companyVatId, bool oss, string country, bool business,
        bool partnerVatId, string supply, string expected)
    {
        var situation = new TaxSituation(
            direction == "in" ? TaxDirection.Input : TaxDirection.Output,
            smallBusiness,
            companyVatId ? CompanyVatId : null,
            oss,
            country,
            business,
            partnerVatId ? PartnerVatId : null,
            supply == "goods" ? SupplyKind.Goods : SupplyKind.Service);

        Assert.Equal(expected, TaxEngine.Suggest(TaxProfiles.Germany, situation));
    }

    [Fact]
    public void Reverse_charge_exempt_and_margin_are_never_suggested()
    {
        var never = new[] { TaxCaseKeys.ReverseCharge, TaxCaseKeys.Exempt, TaxCaseKeys.Margin };
        foreach (var direction in Enum.GetValues<TaxDirection>())
        foreach (var smallBusiness in new[] { false, true })
        foreach (var companyVatId in new[] { null, CompanyVatId })
        foreach (var oss in new[] { false, true })
        foreach (var country in new[] { "DE", "FR", "CH", "", "el" })
        foreach (var business in new[] { false, true })
        foreach (var partnerVatId in new[] { null, PartnerVatId, "x" })
        foreach (var supply in Enum.GetValues<SupplyKind>())
        {
            var situation = new TaxSituation(direction, smallBusiness, companyVatId, oss, country, business, partnerVatId, supply);
            var key = TaxEngine.Suggest(TaxProfiles.Germany, situation);
            Assert.DoesNotContain(key, never);
            Assert.Equal(direction, TaxProfiles.Germany.Case(key)!.Direction);
        }
    }
}
