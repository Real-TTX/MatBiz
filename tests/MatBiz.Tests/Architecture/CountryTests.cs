namespace MatBiz.Tests.Architecture;

/// <summary>
/// X-04: no module, no page and no service of the kernel branches on a country; Germany, Austria and Switzerland differ only in the data of
/// their tax profile (<c>TaxProfiles</c> in MatBiz.Domain). The domain itself (where the profiles and the forms of VAT numbers live) and the
/// paper package (whose Swiss payment part follows the guidelines of the QR-bill) are not searched.
/// </summary>
public sealed class CountryTests
{
    [Fact]
    public void No_module_branches_on_a_country() =>
        Expect.None(ArchitectureRules.CountryBranches(
            new[] { Repo.Modules, Repo.Web, Repo.Kernel, Repo.Host }
                .SelectMany(folder => Repo.SourceFiles(folder, ".cs", ".cshtml"))
                .Where(f => !Repo.Relative(f).StartsWith("src/MatBiz/MatPlatform/", StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)));

    [Theory]
    [InlineData("if (company.Country == \"AT\")", true)]
    [InlineData("if (country != \"CH\") return;", true)]
    [InlineData("var x = \"DE\" == document.Contact?.Country;", true)]
    [InlineData("if (string.Equals(country?.Trim(), \"DE\", StringComparison.OrdinalIgnoreCase))", true)]
    [InlineData("return address.Country is \"CH\" or \"LI\";", true)]
    [InlineData("    case \"AT\":", true)]
    [InlineData("var profile = TaxProfiles.Find(company.Country) ?? TaxProfiles.Germany;", false)]
    [InlineData("if (country == companyCountry)", false)]
    [InlineData("// if (country == \"AT\") was the old way", false)]
    [InlineData("var language = \"de\";", false)]
    public void A_branch_on_a_country_is_found(string line, bool found) =>
        Assert.Equal(found, ArchitectureRules.BranchesOnCountry(line));
}
