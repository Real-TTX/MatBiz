using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using static MatBiz.Domain.Tests.Tax.Inv;

namespace MatBiz.Domain.Tests.Tax;

/// <summary>The arithmetic of the VAT return (S-01): which field an entry goes to and what the fields add up to.</summary>
public sealed class VatReturnMathTests
{
    private static readonly TaxProfile De = TaxProfiles.Germany;
    private static readonly VatReturnForm Form = VatReturnForm.Germany2026;

    [Fact]
    public void The_return_of_the_mockup_adds_up()
    {
        var result = VatReturnMath.Compute(
            Form,
            [
                Sale(TaxCaseKeys.Taxable, 19m, 38463.00m), Sale(TaxCaseKeys.Taxable, 7m, 640.00m), Purchase(TaxCaseKeys.InputIntraEu, 19m, 4200.00m),
                Purchase(TaxCaseKeys.Input, 19m, 21759.84m) with { Tax = 4134.37m },
            ],
            De);

        Assert.Equal((38463.00m, 7307.97m), Of(result, "81"));
        Assert.Equal((640.00m, 44.80m), Of(result, "86"));
        Assert.Equal((4200.00m, 798.00m), Of(result, "89"));
        Assert.Equal((0m, 4134.37m), Of(result, "66"));
        Assert.Equal((0m, 798.00m), Of(result, "61"));
        Assert.Equal((8150.77m, 4932.37m, 3218.40m), (result.OutputTax, result.InputTax, result.Payable));
        Assert.Empty(result.Unassigned);
    }

    [Fact]
    public void A_self_assessed_case_fills_tax_and_input_tax()
    {
        var result = VatReturnMath.Compute(Form, [Purchase(TaxCaseKeys.InputReverseCharge, 19m, 1000m)], De);

        Assert.Equal((1000m, 0m), Of(result, "84"));
        Assert.Equal((0m, 190m), Of(result, "85"));
        Assert.Equal((0m, 190m), Of(result, "67"));
        Assert.Equal((190m, 190m, 0m), (result.OutputTax, result.InputTax, result.Payable));
    }

    [Fact]
    public void A_small_business_owes_what_it_assesses_itself_and_takes_nothing_off()
    {
        // 1,000.00 of a service from abroad: 190.00 are owed; an acquisition of 500.00: 95.00. Nothing comes back.
        VatEntry[] entries = [Purchase(TaxCaseKeys.InputReverseCharge, 19m, 1000m), Purchase(TaxCaseKeys.InputIntraEu, 19m, 500m), Purchase(TaxCaseKeys.Input, 19m, 200m)];
        var result = VatReturnMath.Compute(Form, entries, De, noInputTax: true);

        Assert.Equal((1000m, 0m), Of(result, "84"));
        Assert.Equal((0m, 190m), Of(result, "85"));
        Assert.Equal((0m, 0m), Of(result, "67"));
        Assert.Equal((500m, 95m), Of(result, "89"));
        Assert.Equal((0m, 0m), Of(result, "61"));
        Assert.Equal((0m, 0m), Of(result, "66"));
        Assert.Equal((285m, 0m, 285m), (result.OutputTax, result.InputTax, result.Payable));
        Assert.Empty(result.Unassigned);

        // the same for a country without a form: 20 % of 1,000.00 are owed
        var austria = TaxProfiles.Find("AT")!;
        var self = austria.Cases.First(c => c is { SelfAssessed: true, Direction: TaxDirection.Input });
        var byCase = VatReturnMath.ComputeByCase([Purchase(self.Key, 20m, 1000m), Purchase(TaxCaseKeys.Input, 20m, 100m)], austria, noInputTax: true);
        Assert.Equal((200m, 0m, 200m), (byCase.OutputTax, byCase.InputTax, byCase.Payable));
        Assert.Equal((1000m, 200m), byCase.Figures.Where(f => f.HasValue).Select(f => (f.Base, f.Tax)).Single());
    }

    [Fact]
    public void A_case_without_a_field_for_its_input_tax_still_says_what_is_owed()
    {
        TaxProfile With(params TaxReportRule[] rules) => De.WithOwn(cases: [De.Case(TaxCaseKeys.InputReverseCharge)! with { Reporting = rules }]);
        VatEntry[] entries = [Purchase(TaxCaseKeys.InputReverseCharge, 19m, 1000m)];

        var owed = VatReturnMath.Compute(Form, entries, With(new TaxReportRule(null, "84", "85", null)));
        Assert.Equal((1000m, 190m, 0m), (Of(owed, "84").Base, Of(owed, "85").Tax, owed.InputTax));
        Assert.Equal(190m, owed.Payable);
        Assert.Empty(owed.Unassigned);

        // tax that is owed and has no field at all is named, never lost
        var lost = VatReturnMath.Compute(Form, entries, With(new TaxReportRule(null, null, null, "67")));
        Assert.Equal(entries, lost.Unassigned);
        Assert.Equal(0m, lost.Payable);
    }

    [Fact]
    public void Without_a_form_the_one_stop_shop_stays_out_of_the_return()
    {
        // 1,000.00 at home with 20 % and 1,000.00 to a consumer in Germany with 19 %, which the one-stop shop reports
        var austria = TaxProfiles.Find("AT")!;
        VatEntry[] entries = [Sale(TaxCaseKeys.Taxable, 20m, 1000m), Sale(TaxCaseKeys.Oss, 19m, 1000m) with { PartnerCountry = "DE", PartnerIsBusiness = false }];
        var result = VatReturnMath.ComputeByCase(entries, austria);

        Assert.Equal((200m, 200m), (result.OutputTax, result.Payable));
        Assert.Equal((1000m, 200m), result.Figures.Select(f => (f.Base, f.Tax)).Single());
        Assert.Equal(190m, TaxStatements.Oss(entries, austria).Single().Tax);
    }

    [Fact]
    public void A_credit_note_lowers_base_and_tax()
    {
        var result = VatReturnMath.Compute(
            Form, [Sale(TaxCaseKeys.Taxable, 19m, 500m), Sale(TaxCaseKeys.Taxable, 19m, -100m) with { Source = TaxEntrySource.CreditNote }, Purchase(TaxCaseKeys.Input, 19m, -50m)], De);

        Assert.Equal((400m, 76m), Of(result, "81"));
        Assert.Equal(-9.50m, result.InputTax);
        Assert.Equal(85.50m, result.Payable);
        Assert.Equal(2, result.Figures.Single(f => f.Field == "81").Documents);
    }

    [Theory]
    [InlineData(TaxCaseKeys.SmallBusiness)]
    [InlineData(TaxCaseKeys.Oss)]
    [InlineData(TaxCaseKeys.InputNone)]
    public void A_case_without_report_fields_appears_nowhere(string taxCase)
    {
        var result = VatReturnMath.Compute(Form, [Sale(taxCase, 19m, 100m) with { Direction = De.Case(taxCase)!.Direction }], De);

        Assert.All(result.Figures, f => Assert.False(f.HasValue));
        Assert.Empty(result.Postings);
        Assert.Empty(result.Unassigned);
        Assert.Equal(0m, result.Payable);
    }

    [Theory]
    [InlineData(19, "81", null)]
    [InlineData(7, "86", null)]
    [InlineData(16, "35", "36")]
    public void A_margin_goes_where_a_sale_of_its_rate_goes(int percent, string field, string? taxField)
    {
        // 449.00 bought for 249.00: the margin without its tax and the tax in it, as a sale of that net amount
        var tax = MatBiz.Domain.Tax.TaxMath.Round(200m * percent / (100m + percent));
        var result = VatReturnMath.Compute(Form, [Sale(TaxCaseKeys.Margin, percent, 200m - tax) with { Tax = tax }, Sale(TaxCaseKeys.Taxable, percent, 100m)], De);

        Assert.Equal(300m - tax, Of(result, field).Base);
        Assert.Equal(tax + percent, Of(result, taxField ?? field).Tax);
        Assert.Equal(tax + percent, result.Payable);
        Assert.Empty(result.Unassigned);
    }

    [Theory]
    [InlineData("AT", 20)]
    [InlineData("CH", 8.1)]
    public void Without_a_form_the_margins_have_a_line_of_their_own(string country, double rate)
    {
        var percent = (decimal)rate;
        var result = VatReturnMath.ComputeByCase([Sale(TaxCaseKeys.Margin, percent, 100m) with { Tax = 20m }, Sale(TaxCaseKeys.Taxable, percent, 50m) with { Tax = 10m }], TaxProfiles.Find(country)!);

        var figure = result.Figures.Single(f => f.Field == "margin-" + percent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((100m, 20m, 30m), (figure.Base, figure.Tax, result.OutputTax));
    }

    [Fact]
    public void Every_field_of_the_tax_cases_exists_in_the_form()
    {
        var used = De.Cases.SelectMany(c => c.Reporting).SelectMany(r => new[] { r.BaseField, r.TaxField, r.InputTaxField }).OfType<string>().Distinct().ToList();
        var fields = Form.Fields.Select(f => f.Key).ToList();

        Assert.Empty(used.Except(fields));

        // nor has the form a number no case uses: none is invented
        Assert.Empty(fields.Except(used));
        Assert.Equal(fields.Count, fields.Distinct().Count());
        Assert.All(Form.Fields, f => Assert.True(TaxTexts.Has(f.LabelKey), f.LabelKey));
        Assert.All(Form.Groups, g => Assert.True(TaxTexts.Has(g.LabelKey), g.LabelKey));
        Assert.Contains(nameof(VatFormField.Number), Form.ToCheck);
    }

    [Fact]
    public void Every_rate_of_a_case_goes_where_its_field_can_show_it()
    {
        foreach (var taxCase in De.Cases)
        {
            foreach (var rule in taxCase.Reporting)
            {
                if (rule.BaseField is { } basis)
                {
                    var field = Form.Field(basis)!;
                    Assert.NotEqual(VatFieldContent.Tax, field.Content);

                    // tax that has no field of its own needs one at the base; the zero rate has none
                    Assert.True(rule.TaxField is not null || field.Content == VatFieldContent.BaseAndTax || rule.Percent == 0m || taxCase.RateRule == TaxRateRule.None, taxCase.Key + " " + basis);
                }

                Assert.True(rule.TaxField is null || Form.Field(rule.TaxField)!.Content == VatFieldContent.Tax);
                Assert.True(rule.InputTaxField is null || Form.Groups.Single(g => g.Fields.Any(f => f.Key == rule.InputTaxField)).Side == VatFieldSide.Input);
            }
        }
    }

    [Fact]
    public void What_has_no_field_is_named_and_not_lost()
    {
        VatEntry[] entries = [Sale("unknown", 19m, 100m), Purchase(TaxCaseKeys.InputIntraEu, 16m, 100m), Sale(TaxCaseKeys.Taxable, 16m, 100m)];
        var result = VatReturnMath.Compute(Form, entries, De);

        Assert.Equal([entries[0], entries[1]], result.Unassigned);
        Assert.Equal((100m, 0m), Of(result, "35"));
        Assert.Equal((0m, 16m), Of(result, "36"));
    }

    [Fact]
    public void A_figure_is_the_sum_of_its_postings_to_the_cent()
    {
        // every document rounds its own tax: the sum over many is not the tax on the sum, and the return says the first
        var entries = Enumerable.Range(1, 1000).Select(i => Sale(TaxCaseKeys.Taxable, 19m, 0.13m + (i % 7 * 0.01m))).ToList();
        var result = VatReturnMath.Compute(Form, entries, De);

        foreach (var figure in result.Figures)
        {
            var below = result.Postings.Where(p => p.Field == figure.Field).ToList();
            Assert.Equal((below.Sum(p => p.Base), below.Sum(p => p.Tax)), (figure.Base, figure.Tax));
        }

        var shown = result.Figures.Single(f => f.Field == "81");
        Assert.Equal(entries.Sum(e => e.Tax), shown.Tax);
        Assert.NotEqual(TaxMath.Tax(shown.Base, 19m), shown.Tax);
        Assert.Equal(result.Figures.Where(f => Form.Groups.Any(g => g.Side == VatFieldSide.Output && g.Fields.Any(x => x.Key == f.Field))).Sum(f => f.Tax), result.OutputTax);
    }

    [Fact]
    public void A_cash_discount_lowers_net_and_tax_and_comes_back_when_it_is_reversed()
    {
        var part = new TaxPart(TaxCaseKeys.Taxable, 19m, 10m, 1.90m, 11.90m);
        Assert.Equal((-10m, -1.90m, 0m), VatReturnMath.Discount(part, De.Case(TaxCaseKeys.Taxable)));
        Assert.Equal((10m, 1.90m, 0m), VatReturnMath.Discount(new TaxPart(TaxCaseKeys.Taxable, 19m, -10m, -1.90m, -11.90m), De.Case(TaxCaseKeys.Taxable)));

        // a purchase whose tax the company owes itself: the part has no tax, both sides fall
        Assert.Equal((-10m, 0m, -1.90m), VatReturnMath.Discount(new TaxPart(TaxCaseKeys.InputReverseCharge, 19m, 10m, 0m, 10m), De.Case(TaxCaseKeys.InputReverseCharge)));
        Assert.Equal((-10m, 0m, 0m), VatReturnMath.Discount(new TaxPart("unknown", 19m, 10m, 0m, 10m), null));
    }

    [Fact]
    public void The_difference_names_only_what_changed()
    {
        VatFigure[] before = [new("81", 2, 200m, 38m), new("86", 1, 50m, 3.5m), new("66", 1, 0m, 19m)];
        VatFigure[] now = [new("81", 3, 300m, 57m), new("86", 1, 50m, 3.5m), new("66", 0, 0m, 0m)];

        Assert.Equal([new VatFigure("81", 1, 100m, 19m), new VatFigure("66", -1, 0m, -19m)], VatReturnMath.Difference(before, now));
        Assert.Empty(VatReturnMath.Difference(before, before));
    }

    [Theory]
    [InlineData("AT")]
    [InlineData("CH")]
    public void Without_a_form_the_figures_stand_per_case_and_rate(string country)
    {
        var profile = TaxProfiles.Find(country)!;
        Assert.Null(VatReturnForm.Find(country, 2026));

        var standard = profile.Rate("standard", new DateOnly(2026, 6, 1))!.Percent;
        var self = profile.Cases.First(c => c is { SelfAssessed: true, Direction: TaxDirection.Input });
        var result = VatReturnMath.ComputeByCase([Sale(TaxCaseKeys.Taxable, standard, 1000m), Purchase(TaxCaseKeys.Input, standard, 100m), Purchase(self.Key, standard, 200m)], profile);

        Assert.False(result.Form.IsOfficial);
        Assert.Null(result.Form.PayableNumber);
        Assert.All(result.Form.Fields, f => Assert.Null(f.Number));
        Assert.Empty(result.Unassigned);
        Assert.Equal(TaxMath.Tax(1000m, standard) + TaxMath.Tax(200m, standard), result.OutputTax);
        Assert.Equal(TaxMath.Tax(100m, standard) + TaxMath.Tax(200m, standard), result.InputTax);
    }

    [Fact]
    public void A_year_takes_the_newest_form_that_is_not_later()
    {
        Assert.Same(Form, VatReturnForm.Find("de", 2026));
        Assert.Same(Form, VatReturnForm.Find("DE", 2030));
        Assert.Same(Form, VatReturnForm.Find("DE", 2024));
        Assert.Null(VatReturnForm.Find("FR", 2026));
        Assert.Null(VatReturnForm.Find(null, 2026));
    }

    private static (decimal Base, decimal Tax) Of(VatReturnResult result, string field) => result.Figures.Where(f => f.Field == field).Select(f => (f.Base, f.Tax)).Single();

    private static VatEntry Sale(string taxCase, decimal percent, decimal net) => new()
    {
        DocumentId = Guid.CreateVersion7(), DocumentNumber = "RE-1", Date = new DateOnly(2026, 11, 3), Direction = TaxDirection.Output, TaxCase = taxCase, Percent = percent, Net = net, Tax = TaxMath.Tax(net, percent),
    };

    private static VatEntry Purchase(string taxCase, decimal percent, decimal net)
    {
        var self = De.Case(taxCase)?.SelfAssessed ?? true;
        var tax = TaxMath.Tax(net, percent);
        return new VatEntry
        {
            DocumentId = Guid.CreateVersion7(), DocumentNumber = "ER-1", Source = TaxEntrySource.SupplierInvoice, Date = new DateOnly(2026, 11, 3), Direction = TaxDirection.Input, TaxCase = taxCase,
            Percent = percent, Net = net, Tax = self ? 0m : tax, SelfAssessedTax = self ? tax : 0m,
        };
    }
}
