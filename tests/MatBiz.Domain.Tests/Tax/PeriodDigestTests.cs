using MatBiz.Domain.Tax.Reporting;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The digest of a closed month and the periods of retention (S-03).</summary>
public sealed class PeriodDigestTests
{
    private static readonly Guid Company = new("0195f0a0-0000-7000-8000-000000000001");
    private static readonly (Guid Id, string Hash)[] Two = [(new("0195f0a0-0000-7000-8000-00000000000a"), "aa"), (new("0195f0a0-0000-7000-8000-00000000000b"), "bb")];

    private static string Of(IEnumerable<(Guid Id, string Hash)> documents, string previous = "", int month = 5, decimal gross = 119m, Guid? company = null)
    {
        using var digest = new PeriodDigest(company ?? Company, 2026, month, previous);
        foreach (var (id, hash) in documents)
        {
            digest.Add(id, hash);
        }

        return digest.Finish("EUR", 100m, 19m, gross, 0);
    }

    [Fact]
    public void Everything_that_belongs_to_a_month_changes_its_digest()
    {
        var digest = Of(Two);
        Assert.Matches("^[0-9a-f]{64}$", digest);
        Assert.Equal(digest, Of(Two));
        string[] others =
        [
            Of(Two.Reverse()), Of(Two.Take(1)), Of([Two[0], (Two[1].Id, "bc")]), Of([Two[0], (Guid.Empty, "bb")]), Of(Two, "previous"), Of(Two, month: 6), Of(Two, gross: 119.01m), Of(Two, company: Guid.Empty),
        ];
        Assert.Equal(others.Length + 1, others.Append(digest).Distinct().Count());
    }

    [Fact]
    public void The_form_of_the_digest_does_not_change()
    {
        // months that are closed were worked out over this form: another one needs another version beside it
        const string Form = "matbiz.period.1|0195f0a0-0000-7000-8000-000000000001|2026-05|\n0195f0a0-0000-7000-8000-00000000000a|aa\nsum|1|EUR|100.00|19.00|119.00|0\n";
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Form))), Of(Two.Take(1)));
    }

    [Fact]
    public void A_period_of_retention_begins_with_the_end_of_the_year()
    {
        Assert.Equal(new DateOnly(2034, 12, 31), RetentionRules.Until(new DateOnly(2026, 1, 1), RetentionRules.Vouchers.Years));
        Assert.Equal(new DateOnly(2036, 12, 31), RetentionRules.Until(2026, RetentionRules.Books.Years));
        Assert.Equal(new DateOnly(2032, 12, 31), RetentionRules.Until(2026, RetentionRules.Letters.Years));

        // no tax adviser has confirmed them, and each says where it was read
        Assert.All(RetentionRules.All, r => Assert.True(r.ToCheck && r.Source.StartsWith("https://www.gesetze-im-internet.de/", StringComparison.Ordinal)));
    }
}
