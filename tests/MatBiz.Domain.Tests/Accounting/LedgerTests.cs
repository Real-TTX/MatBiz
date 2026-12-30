using System.Globalization;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Accounting;

/// <summary>The rules of double entry and which lines a record gives (E-11).</summary>
public sealed class LedgerTests
{
    private const string Customer = "10000";
    private const string Supplier = "70000";

    private static DatevAccountPlan Plan(DatevChart chart = DatevChart.Skr03, params DatevAccountRow[] more)
    {
        var rows = DatevCharts.Of(chart).ToDictionary(a => a.Slot, a => new DatevAccountRow(a.Slot, a.Account, a.Automatic));
        foreach (var row in more)
        {
            rows[row.Slot] = row;
        }

        return new DatevAccountPlan(rows.Values, TaxProfiles.Germany);
    }

    private static DatevAccountRow Row(DatevPurpose purpose, string account, string? method = null) => new(new DatevSlot(purpose, PaymentMethod: method), account, false);

    private static LedgerRules Rules(DatevChart chart = DatevChart.Skr03, params DatevAccountRow[] more)
    {
        var taxes = DatevCharts.LedgerOf(chart).Where(a => a.Tax is not null).ToDictionary(a => a.Tax!, a => a.Account);
        return new LedgerRules(Plan(chart, more), TaxProfiles.Germany, t => taxes.GetValueOrDefault(t) ?? taxes.GetValueOrDefault(t with { Percent = null }));
    }

    private static LedgerDocument Sale(params LedgerAmount[] amounts) => new() { Party = Customer, Total = amounts.Sum(a => a.Net + a.Tax), Amounts = amounts };

    private static LedgerDocument Purchase(params LedgerAmount[] amounts) => Sale(amounts) with { Purchase = true, Party = Supplier };

    private static LedgerPaymentLine Money(decimal amount, string party = Customer) => new(LedgerPaymentPart.Money, party, amount);

    /// <summary>The lines as one reads them, after what holds for every entry was checked: both sides come to the same and no line is below zero.</summary>
    private static string[] Read(LedgerOutcome outcome)
    {
        Assert.Empty(outcome.Gaps);
        Assert.Equal((LedgerProblem.None, null), Ledger.Check([.. outcome.Lines.Select(l => LedgerSides.Of(l.Amount))]));
        return [.. outcome.Lines.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Account} {(l.Amount > 0m ? 'S' : 'H')} {Math.Abs(l.Amount):0.00} {l.Tax?.Key}").TrimEnd())];
    }

    private static string[] Gaps(LedgerOutcome outcome)
    {
        Assert.Empty(outcome.Lines);
        return [.. outcome.Gaps.Select(g => $"{g.Code} {g.Key}".TrimEnd())];
    }

    [Fact]
    public void An_entry_needs_two_lines_with_one_side_each_and_the_same_on_both()
    {
        static (LedgerProblem, int?) Check(params (decimal Debit, decimal Credit)[] lines) => Ledger.Check([.. lines.Select(l => new LedgerSides(l.Debit, l.Credit))]);
        Assert.Equal((LedgerProblem.None, null), Check((119m, 0m), (0m, 100m), (0m, 19m)));
        Assert.Equal((LedgerProblem.TooFewLines, null), Check());
        Assert.Equal((LedgerProblem.TooFewLines, null), Check((119m, 0m)));
        Assert.Equal((LedgerProblem.NotBalanced, null), Check((119m, 0m), (0m, 118.99m)));
        Assert.Equal((LedgerProblem.BothSides, 1), Check((119m, 0m), (1m, 120m)));
        Assert.Equal((LedgerProblem.NoAmount, 2), Check((119m, 0m), (0m, 119m), (0m, 0m)));
        Assert.Equal((LedgerProblem.Negative, 0), Check((-119m, 0m), (0m, -119m)));
        Assert.Equal((LedgerProblem.TooFine, 0), Check((0.005m, 0m), (0m, 0.005m)));
        Assert.Equal((LedgerProblem.TooLarge, 0), Check((Ledger.MaxAmount + 0.01m, 0m), (0m, Ledger.MaxAmount + 0.01m)));
    }

    [Fact]
    public void The_balance_follows_the_type_and_undoing_swaps_the_sides()
    {
        Assert.Equal(70m, Ledger.Balance(LedgerAccountType.Asset, 100m, 30m));
        Assert.Equal(70m, Ledger.Balance(LedgerAccountType.Expense, 100m, 30m));
        Assert.Equal(-70m, Ledger.Balance(LedgerAccountType.Liability, 100m, 30m));
        Assert.Equal(-70m, Ledger.Balance(LedgerAccountType.Equity, 100m, 30m));
        Assert.Equal(-70m, Ledger.Balance(LedgerAccountType.Revenue, 100m, 30m));
        Assert.Equal(new LedgerSides(0m, 12.5m), Ledger.Reverse(new LedgerSides(12.5m, 0m)));
        Assert.Equal(new LedgerSides(0m, 5m), LedgerSides.Of(-5m));
    }

    [Fact]
    public void What_comes_late_goes_to_the_first_day_after_the_closed_books()
    {
        var closed = new DateOnly(2026, 3, 31);
        Assert.Equal(new DateOnly(2026, 4, 1), Ledger.OpenDay(new DateOnly(2026, 2, 14), closed));
        Assert.Equal(new DateOnly(2026, 4, 1), Ledger.OpenDay(closed, closed));
        Assert.Equal(new DateOnly(2026, 4, 2), Ledger.OpenDay(new DateOnly(2026, 4, 2), closed));
        Assert.Equal(new DateOnly(2026, 2, 14), Ledger.OpenDay(new DateOnly(2026, 2, 14), null));
    }

    [Fact]
    public void Accounts_of_customers_and_suppliers_come_after_the_ledger()
    {
        string[] numbers = ["70000", "10000", "8400", "1000", "1200"];
        Array.Sort(numbers, Ledger.CompareAccounts);
        Assert.Equal(["1000", "1200", "8400", "10000", "70000"], numbers);
    }

    [Theory]
    [InlineData("SaleTax~taxable~19", LedgerTaxRole.SaleTax, "taxable", 19)]
    [InlineData("PurchaseTax~input-intra-eu~", LedgerTaxRole.PurchaseTax, "input-intra-eu", null)]
    public void The_place_of_a_tax_is_one_word_and_back(string key, LedgerTaxRole role, string taxCase, int? percent)
    {
        var tax = new LedgerTax(role, taxCase, percent);
        Assert.Equal(key, tax.Key);
        Assert.Equal(tax, LedgerTax.Parse(key));
        Assert.Null(LedgerTax.Parse("1~taxable~19"));
        Assert.Null(LedgerTax.Parse("SaleTax~taxable~-19"));
        Assert.Null(LedgerTax.Parse("SaleTax~taxable"));
        Assert.Null(LedgerTax.Parse(null));
    }

    [Fact]
    public void An_invoice_of_generation_2_gives_the_same_lines()
    {
        // MatBiz gen2, DATEV and journal: 1000 at 19 % and 100 at 7 % are 1297
        var lines = Read(Rules().Document(Sale(new(TaxCaseKeys.Taxable, 19m, 1000m, 190m), new(TaxCaseKeys.Taxable, 7m, 100m, 7m))));
        Assert.Equal(
            ["10000 S 1297.00", "8400 H 1000.00 SaleBase~taxable~19", "1776 H 190.00 SaleTax~taxable~19", "8300 H 100.00 SaleBase~taxable~7", "1771 H 7.00 SaleTax~taxable~7"], lines);
    }

    [Fact]
    public void A_counter_document_swaps_the_sides_and_never_has_an_amount_below_zero()
    {
        var lines = Read(Rules().Document(Sale(new LedgerAmount(TaxCaseKeys.Taxable, 19m, -1000m, -190m))));
        Assert.Equal(["10000 H 1190.00", "8400 S 1000.00 SaleBase~taxable~19", "1776 S 190.00 SaleTax~taxable~19"], lines);
    }

    [Fact]
    public void The_tax_is_the_one_on_the_document_and_never_worked_out_again()
    {
        // 3 lines of 0.33 rounded each: 0.18 stands on the paper, 19 % of 0.99 would be 0.19
        Assert.Contains("1576 S 0.18 PurchaseTax~input~19", Read(Rules().Document(Purchase(new LedgerAmount(TaxCaseKeys.Input, 19m, 0.99m, 0.18m, CostCategory: "goods")))));
    }

    [Fact]
    public void A_total_that_its_rows_do_not_come_to_is_not_booked()
    {
        var odd = Sale(new LedgerAmount(TaxCaseKeys.Taxable, 19m, 100m, 19m)) with { Total = 119.01m };
        Assert.Equal(["SumDiffers"], Gaps(Rules().Document(odd)));

        // the cent is a rounding when the document says so, and needs an account
        var rounded = odd with { Rounding = 0.01m };
        Assert.Equal(["AccountMissing Rounding~~~~"], Gaps(Rules().Document(rounded)));
        Assert.Contains("2700 H 0.01", Read(Rules(DatevChart.Skr03, Row(DatevPurpose.Rounding, "2700")).Document(rounded)));
    }

    [Fact]
    public void A_purchase_is_booked_per_cost_category_with_its_input_tax()
    {
        var paper = Purchase(
            new(TaxCaseKeys.Input, 19m, 100m, 19m, CostCategory: "goods"), new(TaxCaseKeys.Input, 19m, 20m, 3.80m, CostCategory: "rent"), new(TaxCaseKeys.InputNone, 0m, 5m, 0m, CostCategory: "office"));
        Assert.Equal(
            ["70000 H 147.80", "3400 S 100.00 PurchaseBase~input~19", "1576 S 22.80 PurchaseTax~input~19", "4210 S 20.00 PurchaseBase~input~19", "4930 S 5.00"], Read(Rules().Document(paper)));

        // a small business has the tax in the price
        Assert.Equal(["70000 H 119.00", "3200 S 119.00"], Read(Rules().Document(Purchase(new LedgerAmount(TaxCaseKeys.Input, 19m, 100m, 19m, CostCategory: "goods")) with { InputTax = DatevInputTax.None })));
        Assert.Equal(["InputTaxUnclear"], Gaps(Rules().Document(paper with { InputTax = DatevInputTax.Unknown })));
    }

    [Fact]
    public void A_purchase_the_company_taxes_itself_owes_the_tax_and_takes_it_off()
    {
        var paper = Purchase(new LedgerAmount(TaxCaseKeys.InputIntraEu, 19m, 1000m, 0m, 190m, "goods"));
        Assert.Equal(
            ["70000 H 1000.00", "3425 S 1000.00 PurchaseBase~input-intra-eu~19", "1574 S 190.00 PurchaseTax~input-intra-eu~19", "1774 H 190.00 SaleTax~input-intra-eu~19"], Read(Rules().Document(paper)));

        // whether the company may take it off is not known: nothing is booked
        Assert.Equal(["InputTaxUnclear"], Gaps(Rules().Document(paper with { InputTax = DatevInputTax.Unknown })));

        // the template has no account for services of section 13b on purpose: it is said, not guessed
        Assert.Equal(["KeyMissing Expense~input-reverse-charge~19~~"], Gaps(Rules().Document(Purchase(new LedgerAmount(TaxCaseKeys.InputReverseCharge, 19m, 1000m, 0m, 190m, "services")))));
    }

    [Fact]
    public void A_payment_settles_documents_and_the_rest_stays_with_the_customer()
    {
        Assert.Equal(["1200 S 150.00", "10000 H 150.00"], Read(Rules().Payment(new LedgerPayment { Amount = 150m, Method = "transfer", Party = Customer, Lines = [Money(119m)] })));

        // money that went back
        Assert.Equal(["1200 H 31.00", "10000 S 31.00"], Read(Rules().Payment(new LedgerPayment { Amount = -31m, Method = "transfer", Party = Customer })));

        // the document stands on the account of another customer number than the one paying now
        Assert.Equal(["1200 S 150.00", "10001 H 119.00", "10000 H 31.00"], Read(Rules().Payment(new LedgerPayment { Amount = 150m, Method = "transfer", Party = Customer, Lines = [Money(119m, "10001")] })));
    }

    [Fact]
    public void A_payment_without_a_known_account_is_not_booked()
    {
        Assert.Equal(["AccountMissing Money~~~~card"], Gaps(Rules().Payment(new LedgerPayment { Amount = 150m, Method = "card", Party = Customer })));
    }

    [Fact]
    public void Cash_discount_lowers_the_sale_and_its_tax()
    {
        var discount = new LedgerPaymentLine(LedgerPaymentPart.Discount, Customer, 2.38m, [new TaxPart(TaxCaseKeys.Taxable, 19m, 2m, 0.38m, 2.38m)]);
        var payment = new LedgerPayment { Amount = 116.62m, Method = "transfer", Party = Customer, Lines = [Money(116.62m), discount] };
        Assert.Equal(["1200 S 116.62", "10000 H 119.00", "8736 S 2.00 SaleBase~taxable~19", "1776 S 0.38 SaleTax~taxable~19"], Read(Rules().Payment(payment)));

        // parts that do not come to the discount
        Assert.Equal(["SumDiffers"], Gaps(Rules().Payment(payment with { Lines = [Money(116.62m), discount with { Amount = 2.39m }] })));
    }

    [Fact]
    public void Cash_discount_of_a_supplier_lowers_the_input_tax_also_where_the_company_owes_the_tax()
    {
        var taken = new LedgerPaymentLine(LedgerPaymentPart.Discount, Supplier, 2.38m, [new TaxPart(TaxCaseKeys.Input, 19m, 2m, 0.38m, 2.38m)]);
        var paid = new LedgerPayment { Supplier = true, Amount = 116.62m, Method = "transfer", Party = Supplier, Lines = [Money(116.62m, Supplier), taken] };
        Assert.Equal(["1200 H 116.62", "70000 S 119.00", "3736 H 2.00 PurchaseBase~input~19", "1576 H 0.38 PurchaseTax~input~19"], Read(Rules().Payment(paid)));

        var eu = new LedgerPaymentLine(LedgerPaymentPart.Discount, Supplier, 20m, [new TaxPart(TaxCaseKeys.InputIntraEu, 19m, 20m, 0m, 20m)]);
        Assert.Equal(
            ["1200 H 980.00", "70000 S 1000.00", "3748 H 20.00 PurchaseBase~input-intra-eu~19", "1574 H 3.80 PurchaseTax~input-intra-eu~19", "1774 S 3.80 SaleTax~input-intra-eu~19"],
            Read(Rules().Payment(new LedgerPayment { Supplier = true, Amount = 980m, Method = "transfer", Party = Supplier, Lines = [Money(980m, Supplier), eu] })));
    }

    [Fact]
    public void An_offset_gives_lines_only_between_two_accounts()
    {
        LedgerPaymentLine[] same = [new(LedgerPaymentPart.Offset, Customer, 50m), new(LedgerPaymentPart.Offset, Customer, -50m)];
        Assert.Equal(LedgerOutcome.Nothing, Rules().Payment(new LedgerPayment { Party = Customer, Lines = same }));
        LedgerPaymentLine[] other = [new(LedgerPaymentPart.Offset, Customer, 50m), new(LedgerPaymentPart.Offset, "10001", -50m)];
        Assert.Equal(["10000 H 50.00", "10001 S 50.00"], Read(Rules().Payment(new LedgerPayment { Party = Customer, Lines = other })));
    }

    [Fact]
    public void A_write_off_with_tax_in_it_is_left_to_a_person_and_a_fee_needs_its_account()
    {
        Assert.Equal(["WriteOffTax"], Gaps(Rules().WriteOff(Customer, [new TaxPart(TaxCaseKeys.Taxable, 19m, 100m, 19m, 119m)])));

        // under the margin scheme the document states no tax, but the sale has one
        Assert.Equal(["WriteOffTax"], Gaps(Rules(DatevChart.Skr03, Row(DatevPurpose.WriteOff, "2400")).WriteOff(Customer, [new TaxPart(TaxCaseKeys.Margin, 0m, 500m, 0m, 500m)])));
        Assert.Equal(["AccountMissing WriteOff~export~~~"], Gaps(Rules().WriteOff(Customer, [new TaxPart(TaxCaseKeys.Export, 0m, 100m, 0m, 100m)])));
        Assert.Equal(["10000 H 100.00", "2400 S 100.00"], Read(Rules(DatevChart.Skr03, Row(DatevPurpose.WriteOff, "2400")).WriteOff(Customer, [new TaxPart(TaxCaseKeys.Export, 0m, 100m, 0m, 100m)])));

        Assert.Equal(["AccountMissing Fee~~~~"], Gaps(Rules().Fee(Customer, 5m)));
        Assert.Equal(["10000 S 5.00", "2700 H 5.00"], Read(Rules(DatevChart.Skr03, Row(DatevPurpose.Fee, "2700")).Fee(Customer, 5m)));
    }

    [Fact]
    public void A_shift_of_a_till_is_money_against_sales()
    {
        var till = new LedgerTill([("cash", 119m), ("card", 107m)], [new(TaxCaseKeys.Taxable, 19m, 100m, 19m), new(TaxCaseKeys.Taxable, 7m, 100m, 7m)], 0m);
        Assert.Equal(["AccountMissing Money~~~~card"], Gaps(Rules().Till(till)));
        Assert.Equal(
            ["1000 S 119.00", "1360 S 107.00", "8400 H 100.00 SaleBase~taxable~19", "1776 H 19.00 SaleTax~taxable~19", "8300 H 100.00 SaleBase~taxable~7", "1771 H 7.00 SaleTax~taxable~7"],
            Read(Rules(DatevChart.Skr03, Row(DatevPurpose.Money, "1360", "card")).Till(till)));

        // rounded to the coins of the country: the customer paid a cent more
        var rounded = new LedgerTill([("cash", 10.05m)], [new(TaxCaseKeys.Taxable, 19m, 8.44m, 1.60m)], 0.01m);
        Assert.Equal(
            ["1000 S 10.05", "8400 H 8.44 SaleBase~taxable~19", "1776 H 1.60 SaleTax~taxable~19", "2700 H 0.01"], Read(Rules(DatevChart.Skr03, Row(DatevPurpose.Rounding, "2700")).Till(rounded)));
    }

    [Theory]
    [InlineData(DatevChart.Skr03)]
    [InlineData(DatevChart.Skr04)]
    public void The_accounts_of_a_chart_are_one_each_and_all_to_be_checked(DatevChart chart)
    {
        var journal = DatevCharts.LedgerOf(chart);
        var datev = DatevCharts.Of(chart);
        Assert.All(journal, a =>
        {
            Assert.Matches("^[0-9]{4}$", a.Account);
            Assert.True(a.ToCheck);
            Assert.StartsWith("https://", a.Source, StringComparison.Ordinal);
        });
        Assert.All(datev, a => Assert.NotEmpty(a.Name));

        // no number twice, and none that DATEV uses for something else
        Assert.Equal(journal.Count, journal.Select(a => a.Account).Distinct().Count());
        Assert.Empty(journal.Select(a => a.Account).Intersect(datev.Select(a => a.Account)));

        // every tax a German company can meet has an account
        var profile = TaxProfiles.Germany;
        foreach (var (role, taxCase, percent) in ((LedgerTaxRole, string, decimal)[])
        [
            (LedgerTaxRole.SaleTax, TaxCaseKeys.Taxable, 19m), (LedgerTaxRole.SaleTax, TaxCaseKeys.Taxable, 7m), (LedgerTaxRole.PurchaseTax, TaxCaseKeys.Input, 19m), (LedgerTaxRole.PurchaseTax, TaxCaseKeys.Input, 7m),
        ])
        {
            Assert.NotNull(profile.Case(taxCase));
            Assert.Single(journal, a => a.Tax == new LedgerTax(role, taxCase, percent));
        }
    }

    [Fact]
    public void No_chart_has_no_accounts() => Assert.Empty(DatevCharts.LedgerOf(DatevChart.None));
}
