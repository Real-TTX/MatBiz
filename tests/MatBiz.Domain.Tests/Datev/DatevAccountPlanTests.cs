using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Datev;

/// <summary>The accounts of a company (S-02): what a row may say, and the templates.</summary>
public sealed class DatevAccountPlanTests
{
    private static DatevAccountError Check(DatevSlot slot, string account = "4711", bool automatic = false, string? key = null) =>
        DatevAccountPlan.Check(new DatevAccountRow(slot, account, automatic, key), TaxProfiles.Germany, 4);

    [Theory]
    [InlineData(DatevChart.Skr03)]
    [InlineData(DatevChart.Skr04)]
    public void Every_account_of_a_template_is_allowed_and_names_its_source(DatevChart chart)
    {
        var accounts = DatevCharts.Of(chart);
        Assert.Equal(accounts.Count, accounts.Select(a => a.Slot).Distinct().Count());
        Assert.All(accounts, a => Assert.Equal(DatevAccountError.None, DatevAccountPlan.Check(new DatevAccountRow(a.Slot, a.Account, a.Automatic), TaxProfiles.Germany, 4)));
        Assert.All(accounts, a => Assert.True(a.ToCheck && a.Source.Length > 0));
        Assert.All(accounts, a => Assert.Equal(a.Slot, DatevSlot.Parse(a.Slot.Key)));
        Assert.Empty(DatevCharts.Of(DatevChart.None));
    }

    [Fact]
    public void The_accounts_of_generation_2_are_those_of_the_template()
    {
        var plan = DatevRulesTests.Plan();
        string? Revenue(string taxCase, decimal percent) => plan.Find(DatevPurpose.Revenue, taxCase, percent, null, DatevInputTax.Deducted, out _)?.Account;
        Assert.Equal(("8400", "8300", "8100", "8200", "10000"),
            (Revenue(TaxCaseKeys.Taxable, 19m), Revenue(TaxCaseKeys.Taxable, 7m), Revenue(TaxCaseKeys.Exempt, 0m), Revenue(TaxCaseKeys.Margin, 0m), plan.Plain(DatevPurpose.DebtorCollective)));
    }

    [Fact]
    public void An_account_that_says_the_tax_has_to_name_the_rate()
    {
        var rent = new DatevSlot(DatevPurpose.Expense, CostCategory: "rent");
        Assert.Equal(DatevAccountError.None, Check(rent));
        Assert.Equal(DatevAccountError.RateMissing, Check(rent, automatic: true));
        Assert.Equal(DatevAccountError.RateMissing, Check(rent, key: "9"));
        Assert.Equal(DatevAccountError.RateMissing, Check(rent with { CaseKey = TaxCaseKeys.Input }, key: "9"));
        Assert.Equal(DatevAccountError.None, Check(rent with { CaseKey = TaxCaseKeys.Input, Percent = 19m }, key: "9"));
        Assert.Equal(DatevAccountError.KeyAndAutomatic, Check(rent with { CaseKey = TaxCaseKeys.Input, Percent = 19m }, automatic: true, key: "9"));
        Assert.Equal(DatevAccountError.KeyInvalid, Check(rent with { CaseKey = TaxCaseKeys.Input, Percent = 19m }, key: "12345"));
        Assert.Equal(DatevAccountError.None, Check(new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Oss), automatic: true));
    }

    [Fact]
    public void An_account_has_digits_and_its_length()
    {
        var fee = new DatevSlot(DatevPurpose.Fee);
        Assert.Equal(DatevAccountError.None, Check(fee, "0420"));
        Assert.All(["", "420", "42000", "42a0", "0000", "\u0661\u0662\u0663\u0664"], a => Assert.Equal(DatevAccountError.AccountInvalid, Check(fee, a)));
        Assert.Equal(DatevAccountError.None, Check(new DatevSlot(DatevPurpose.DebtorCollective), "10000"));
        Assert.Equal(DatevAccountError.AccountInvalid, Check(new DatevSlot(DatevPurpose.DebtorCollective), "1000"));
        Assert.Equal(("840000", "8400", null, "8400"), (DatevAccountPlan.Fit("8400", 6), DatevAccountPlan.Fit("840000", 4), DatevAccountPlan.Fit("840010", 4), DatevAccountPlan.Fit("8400", 4)));
    }

    [Fact]
    public void A_place_that_means_nothing_is_refused()
    {
        DatevSlot[] wrong =
        [
            new(DatevPurpose.Revenue), new(DatevPurpose.Revenue, TaxCaseKeys.Input, 19m), new(DatevPurpose.Revenue, "nothing"), new(DatevPurpose.Revenue, TaxCaseKeys.Taxable, 19m, "goods"),
            new(DatevPurpose.Expense), new(DatevPurpose.Expense, TaxCaseKeys.Input, 19m), new(DatevPurpose.Expense, TaxCaseKeys.Taxable, 19m, "goods"), new(DatevPurpose.Money),
            new(DatevPurpose.Fee, TaxCaseKeys.Taxable), new(DatevPurpose.Fee, PaymentMethod: "cash"), new(DatevPurpose.DiscountGranted, Percent: 19m),
        ];
        Assert.All(wrong, slot => Assert.Equal(DatevAccountError.SlotInvalid, Check(slot)));
        Assert.All(["", "x", "Revenue", "Revenue~~~~~", "revenue~taxable~19~~", "99~~~~", "Revenue~taxable~x~~"], key => Assert.Null(DatevSlot.Parse(key)));
        Assert.Equal(new DatevSlot(DatevPurpose.Money, PaymentMethod: ""), DatevSlot.Parse("Money~~~~-"));
    }

    [Fact]
    public void Customers_and_suppliers_have_a_range()
    {
        Assert.Equal((10_000, 69_999), DatevCharts.RangeOf(DatevRole.Debtor, 4));
        Assert.Equal((70_000, 99_999), DatevCharts.RangeOf(DatevRole.Creditor, 4));
        Assert.Equal((7_000_000, 9_999_999), DatevCharts.RangeOf(DatevRole.Creditor, 6));
        Assert.Equal((700_000_000, 999_999_999), DatevCharts.RangeOf(DatevRole.Creditor, 8));
    }
}
