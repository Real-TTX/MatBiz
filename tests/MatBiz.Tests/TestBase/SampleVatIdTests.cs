using System.Text.RegularExpressions;
using MatBiz.Tests.Support;

namespace MatBiz.Tests.TestBase;

/// <summary>The VAT ids of the sample data are made up: their form is right and their check digit wrong, so none can belong to a real company (B-04).</summary>
public sealed partial class SampleVatIdTests
{
    [Fact]
    public void No_sample_company_or_contact_has_a_vat_id_that_could_exist()
    {
        var ids = SourceTree.Files(SourceTree.Src, "*Demo*.cs")
            .SelectMany(file => VatIds().Matches(File.ReadAllText(file)).Select(m => (Id: m.Groups[1].Value, File: SourceTree.Relative(file))))
            .ToList();
        Assert.Contains(ids, i => i.File.EndsWith("DemoContext.cs", StringComparison.Ordinal));
        Assert.True(ids.Count >= 15, "the samples are found");
        Assert.Empty(ids.Where(i => ChecksOut(i.Id)).Select(i => $"{i.File}: {i.Id}"));
    }

    [Theory]
    [InlineData("DE136695976", true)]
    [InlineData("DE136695975", false)]
    [InlineData("ATU12345675", true)]
    [InlineData("ATU12345678", false)]
    [InlineData("FR40303265045", true)]
    [InlineData("FR41303265045", false)]
    [InlineData("CHE-123.456.788 MWST", true)]
    [InlineData("CHE-123.456.789 MWST", false)]
    public void The_check_digit_is_worked_out(string id, bool expected) => Assert.Equal(expected, ChecksOut(id));

    private static bool ChecksOut(string id)
    {
        var digits = id.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        switch (id[..2])
        {
            case "DE":
                var product = 10;
                foreach (var digit in digits.Take(8))
                {
                    var sum = (digit + product) % 10;
                    product = (sum == 0 ? 10 : sum) * 2 % 11;
                }

                return (11 - product) % 10 == digits[8];
            case "AT":
                var cross = digits.Take(7).Select((d, i) => i % 2 == 0 ? d : (d * 2 / 10) + (d * 2 % 10)).Sum();
                return (10 - ((cross + 4) % 10)) % 10 == digits[7];
            case "FR":
                var siren = digits.Skip(2).Aggregate(0L, (n, d) => (n * 10) + d);
                return (12 + (3 * (siren % 97))) % 97 == (digits[0] * 10) + digits[1];
            default:
                int[] weights = [5, 4, 3, 2, 7, 6, 5, 4];
                return (11 - (digits.Take(8).Select((d, i) => d * weights[i]).Sum() % 11)) % 11 == digits[8];
        }
    }

    [GeneratedRegex("\"(DE[0-9]{9}|ATU[0-9]{8}|FR[0-9]{11}|CHE-[0-9]{3}\\.[0-9]{3}\\.[0-9]{3}(?: MWST)?)\"")]
    private static partial Regex VatIds();
}
