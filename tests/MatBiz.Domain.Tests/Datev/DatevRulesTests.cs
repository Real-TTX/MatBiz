using MatBiz.Domain.Datev;
using MatBiz.Domain.Payments;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Datev;

/// <summary>Which bookings a document or a payment gives (S-02), and what is a gap instead of a guess.</summary>
public sealed class DatevRulesTests
{
    internal static readonly DateOnly October30 = new(2026, 10, 30);

    internal static DatevAccountPlan Plan(DatevChart chart = DatevChart.Skr03, IEnumerable<DatevAccountRow>? more = null)
    {
        var rows = DatevCharts.Of(chart).ToDictionary(a => a.Slot, a => new DatevAccountRow(a.Slot, a.Account, a.Automatic));
        foreach (var row in more ?? [])
        {
            rows[row.Slot] = row;
        }

        return new DatevAccountPlan(rows.Values, TaxProfiles.Germany);
    }

    internal static DatevDocument Sale(string number, params DatevAmount[] amounts) => new()
    {
        Id = Guid.NewGuid(), Kind = DatevRecordKind.Invoice, Number = number, Date = October30, TaxDay = October30, Party = "10000", Text = "Klangfreund; Bremen", Currency = "EUR",
        Total = amounts.Sum(a => a.Gross), Amounts = amounts,
    };

    private static DatevDocument Purchase(string number, params DatevAmount[] amounts) => Sale(number, amounts) with { Kind = DatevRecordKind.SupplierInvoice, Party = "70000" };

    private static DatevPayment Received(decimal amount, params DatevPaymentLine[] lines) => new()
    {
        Id = Guid.NewGuid(), Kind = DatevRecordKind.Payment, Date = October30, Amount = amount, Method = "transfer", Party = "10000", Text = "Klangfreund", Currency = "EUR", Lines = lines,
    };

    private static DatevPayment Paid(decimal amount, params DatevPaymentLine[] lines) => Received(amount, lines) with { Kind = DatevRecordKind.SupplierPayment, Party = "70000" };

    private static DatevPaymentLine Money(string number, decimal amount) => new(DatevPaymentPart.Money, number, amount, []);

    private static DatevPaymentLine Discount(string number, params TaxPart[] parts) => new(DatevPaymentPart.Discount, number, parts.Sum(p => p.Gross), parts);

    /// <summary>A booking as one reads it: 119 S 10000/8400.</summary>
    private static string[] Read(DatevOutcome outcome)
    {
        Assert.Empty(outcome.Gaps);
        return [.. outcome.Bookings.Select(b => FormattableString.Invariant($"{b.Amount:0.00} {(b.Debit ? 'S' : 'H')} {b.Account}/{b.Contra} {b.TaxKey} {b.Reference}").Replace("  ", " ", StringComparison.Ordinal).Trim())];
    }

    [Fact]
    public void An_incoming_invoice_is_booked_from_the_expense_account_to_the_creditor()
    {
        var paper = Purchase("ER-1", new(TaxCaseKeys.Input, 19m, 119m, "goods"), new(TaxCaseKeys.Input, 19m, 23.80m, "rent"), new(TaxCaseKeys.InputNone, 0m, 5m, "office"));
        Assert.Equal(["119.00 H 70000/3400 ER-1", "23.80 H 70000/4210 0009 ER-1", "5.00 H 70000/4930 ER-1"], Read(DatevRules.Document(paper, Plan())));

        // a credit note of the supplier the other way
        var credit = Purchase("EG-1", new DatevAmount(TaxCaseKeys.Input, 19m, -119m, "goods"));
        Assert.Equal(["119.00 S 70000/3400 EG-1"], Read(DatevRules.Document(credit, Plan())));
    }

    [Fact]
    public void A_payment_with_cash_discount_books_the_discount_per_rate()
    {
        var parts = new TaxPart[] { new(TaxCaseKeys.Taxable, 19m, 2m, 0.38m, 2.38m), new(TaxCaseKeys.Taxable, 7m, 1m, 0.07m, 1.07m) };
        Assert.Equal(["126.55 S 1200/10000 RE-1", "2.38 H 10000/8736 RE-1", "1.07 H 10000/8731 RE-1"], Read(DatevRules.Payment(Received(126.55m, Money("RE-1", 126.55m), Discount("RE-1", parts)), Plan())));

        var received = new TaxPart[] { new(TaxCaseKeys.Input, 19m, 2m, 0.38m, 2.38m) };
        Assert.Equal(["116.62 H 1200/70000 ER-1", "2.38 S 70000/3736 ER-1"], Read(DatevRules.Payment(Paid(116.62m, Money("ER-1", 116.62m), Discount("ER-1", received)), Plan())));
    }

    [Fact]
    public void A_reversed_payment_is_booked_the_other_way()
    {
        var back = new TaxPart[] { new(TaxCaseKeys.Taxable, 19m, -2m, -0.38m, -2.38m) };
        Assert.Equal(["116.62 H 1200/10000 RE-1", "2.38 S 10000/8736 RE-1"], Read(DatevRules.Payment(Received(-116.62m, Money("RE-1", -116.62m), Discount("RE-1", back)), Plan())));
        Assert.Equal(["50.00 S 1200/70000 ER-1"], Read(DatevRules.Payment(Paid(-50m, Money("ER-1", -50m)), Plan())));
    }

    [Fact]
    public void Money_is_booked_as_it_moved_and_only_then()
    {
        // two invoices, a credit used up with them, and a rest that belongs to nothing yet
        Assert.Equal(
            ["100.00 S 1200/10000 RE-1", "50.00 S 1200/10000 RE-2", "20.00 H 1200/10000 GS-1", "7.00 S 1200/10000"],
            Read(DatevRules.Payment(Received(137m, Money("RE-1", 100m), Money("RE-2", 50m), Money("GS-1", -20m)), Plan())));

        // the rest goes to an invoice later, a credit is offset: no money moves, the cash discount in it is booked all the same
        Assert.Empty(Read(DatevRules.Payment(Received(0m, Money("RE-3", 7m)), Plan())));
        Assert.Equal(["2.38 H 10000/8736 RE-3"], Read(DatevRules.Payment(Received(0m, Money("RE-3", 7m), Discount("RE-3", new TaxPart(TaxCaseKeys.Taxable, 19m, 2m, 0.38m, 2.38m))), Plan())));
    }

    [Fact]
    public void An_automatic_account_gets_no_tax_key_and_another_one_the_key_of_the_tax_case()
    {
        var sale = Sale("RE-1", new DatevAmount(TaxCaseKeys.Taxable, 19m, 119m));
        var slot = new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Taxable, 19m);
        Assert.Equal("", DatevRules.Document(sale, Plan()).Bookings.Single().TaxKey);
        Assert.Equal("0003", DatevRules.Document(sale, Plan(more: [new(slot, "8000")])).Bookings.Single().TaxKey);
        Assert.Equal("0101", DatevRules.Document(sale, Plan(more: [new(slot, "8000", TaxKey: "101")])).Bookings.Single().TaxKey);
    }

    [Fact]
    public void What_has_no_account_or_no_key_is_a_gap_and_no_booking()
    {
        // reverse charge from a supplier: the template names no account, the one of the category has no key
        var service = Purchase("ER-1", new(TaxCaseKeys.InputReverseCharge, 19m, 100m, "services"), new(TaxCaseKeys.Input, 19m, 119m, "services"));
        var outcome = DatevRules.Document(service, Plan());
        Assert.Empty(outcome.Bookings);
        Assert.Equal((DatevGapCode.KeyMissing, new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.InputReverseCharge, 19m)), (outcome.Gaps.Single().Code, outcome.Gaps.Single().Slot));
        var own = new DatevAccountRow(new DatevSlot(DatevPurpose.Expense, TaxCaseKeys.InputReverseCharge, 19m), "3123", true, Confirmed: true);
        Assert.Equal(["100.00 H 70000/3123 ER-1", "119.00 H 70000/3100 0009 ER-1"], Read(DatevRules.Document(service, Plan(more: [own]))));

        // a rate nobody knows a key for
        var old = DatevRules.Document(Sale("RE-1", new DatevAmount(TaxCaseKeys.Taxable, 16m, 116m)), Plan());
        Assert.Equal(new DatevSlot(DatevPurpose.Revenue, TaxCaseKeys.Taxable, 16m), old.Gaps.Single().Slot);

        var card = DatevRules.Payment(Received(10m, Money("RE-1", 10m)) with { Method = "card" }, Plan());
        Assert.Equal(new DatevSlot(DatevPurpose.Money, PaymentMethod: "card"), card.Gaps.Single().Slot);
        Assert.Equal(new DatevSlot(DatevPurpose.Money, PaymentMethod: ""), DatevRules.Payment(Received(10m) with { Method = "" }, Plan()).Gaps.Single().Slot);
    }

    [Fact]
    public void A_small_business_takes_no_input_tax_off()
    {
        var paper = Purchase("ER-1", new(TaxCaseKeys.Input, 19m, 119m, "goods"), new(TaxCaseKeys.Input, 7m, 10.70m, "rent")) with { InputTax = DatevInputTax.None };
        Assert.Equal(["119.00 H 70000/3200 ER-1", "10.70 H 70000/4210 ER-1"], Read(DatevRules.Document(paper, Plan())));

        // the account of the template would take the tax off that the company owes itself: a person has to say another one
        var acquired = Purchase("ER-2", new DatevAmount(TaxCaseKeys.InputIntraEu, 19m, 100m, "goods"));
        Assert.Single(DatevRules.Document(acquired with { InputTax = DatevInputTax.None }, Plan()).Gaps);
        Assert.Equal(["100.00 H 70000/3425 ER-2"], Read(DatevRules.Document(acquired, Plan())));
        var sale = Sale("RE-1", new DatevAmount(TaxCaseKeys.SmallBusiness, 0m, 80m));
        Assert.Equal(["80.00 S 10000/8192 RE-1"], Read(DatevRules.Document(sale, Plan())));
    }

    [Fact]
    public void An_input_tax_nobody_kept_is_a_gap_that_names_the_document()
    {
        var paper = Purchase("ER-1", new(TaxCaseKeys.Input, 19m, 119m, "goods"), new(TaxCaseKeys.InputNone, 0m, 5m, "rent")) with { InputTax = DatevInputTax.Unknown };
        var gap = DatevRules.Document(paper, Plan()).Gaps.Single();
        Assert.Equal((DatevGapCode.InputTaxUnclear, null, "ER-1"), (gap.Code, gap.Slot, gap.Number));

        // a document without such a tax is booked, and so is the money for one that has it
        Assert.Single(Read(DatevRules.Document(Purchase("ER-2", new DatevAmount(TaxCaseKeys.InputNone, 0m, 119m, "goods")) with { InputTax = DatevInputTax.Unknown }, Plan())));
        var discount = Discount("ER-1", new TaxPart(TaxCaseKeys.Input, 19m, 2m, 0.38m, 2.38m));
        Assert.Single(Read(DatevRules.Payment(Paid(119m, Money("ER-1", 119m)) with { InputTax = DatevInputTax.Unknown }, Plan())));
        Assert.Equal(DatevGapCode.InputTaxUnclear, DatevRules.Payment(Paid(116.62m, Money("ER-1", 116.62m), discount) with { InputTax = DatevInputTax.Unknown }, Plan()).Gaps.Single().Code);
        Assert.Equal(["116.62 H 1200/70000 ER-1", "2.38 S 70000/3730 ER-1"], Read(DatevRules.Payment(Paid(116.62m, Money("ER-1", 116.62m), discount) with { InputTax = DatevInputTax.None }, Plan())));
    }

    [Fact]
    public void Each_document_of_a_payment_stands_on_its_own_account()
    {
        // the invoice was exported while everybody shared one account; the rest belongs to no document and goes to the customer
        var payment = Received(130m, Money("RE-1", 100m) with { Party = "10000" }, Discount("RE-1", new TaxPart(TaxCaseKeys.Taxable, 19m, 2m, 0.38m, 2.38m)) with { Party = "10000" }) with { Party = "10007" };
        Assert.Equal(["100.00 S 1200/10000 RE-1", "30.00 S 1200/10007", "2.38 H 10000/8736 RE-1"], Read(DatevRules.Payment(payment, Plan())));
        Assert.Equal(DatevPurpose.DebtorCollective, DatevRules.Payment(payment with { Party = "" }, Plan()).Gaps.Single().Slot!.Purpose);
        Assert.Empty(DatevRules.Payment(payment with { Party = "", Amount = 100m }, Plan()).Gaps);
    }

    [Fact]
    public void The_bookings_add_up_to_the_document_or_there_is_a_gap()
    {
        var sale = Sale("RE-1", new DatevAmount(TaxCaseKeys.Taxable, 19m, 119m));
        Assert.Equal(DatevGapCode.SumDiffers, DatevRules.Document(sale with { Total = 119.01m }, Plan()).Gaps.Single().Code);
        Assert.Equal(DatevGapCode.SumDiffers, DatevRules.Payment(Received(5m, new DatevPaymentLine(DatevPaymentPart.Discount, "RE-1", 2m, [])), Plan()).Gaps.Single().Code);

        // the Swiss amount to pay: the cent has an account of its own
        var rounded = sale with { Total = 119.05m, Rounding = 0.05m };
        Assert.Equal(new DatevSlot(DatevPurpose.Rounding), DatevRules.Document(rounded, Plan()).Gaps.Single().Slot);
        Assert.Equal(
            ["119.00 S 10000/8400 RE-1", "0.05 S 10000/2600 RE-1"],
            Read(DatevRules.Document(rounded, Plan(more: [new(new DatevSlot(DatevPurpose.Rounding), "2600")]))));

        // a document of nothing has no booking; one whose rates outweigh each other has two
        Assert.Empty(Read(DatevRules.Document(Sale("RE-2", new DatevAmount(TaxCaseKeys.Taxable, 19m, 0m)), Plan())));
        Assert.Equal(2, Read(DatevRules.Document(Sale("RE-3", new(TaxCaseKeys.Taxable, 19m, 10m), new(TaxCaseKeys.Taxable, 7m, -10m)), Plan())).Length);
    }

    [Fact]
    public void Write_offs_and_fees_without_an_account_are_left_out_whole()
    {
        var parts = new TaxPart[] { new(TaxCaseKeys.Taxable, 19m, 10m, 1.9m, 11.9m), new(TaxCaseKeys.Taxable, 7m, 10m, 0.7m, 10.7m) };
        var payment = Received(0m, new DatevPaymentLine(DatevPaymentPart.WriteOff, "RE-1", 22.6m, parts));
        var nineteen = new DatevAccountRow(new DatevSlot(DatevPurpose.WriteOff, TaxCaseKeys.Taxable, 19m), "2406", true);
        var half = DatevRules.Payment(payment, Plan(more: [nineteen]));
        Assert.Empty(half.Bookings);
        Assert.Equal((DatevPurpose.WriteOff, 22.6m), half.LeftOut.Single());

        var both = DatevRules.Payment(payment, Plan(more: [nineteen, new(new DatevSlot(DatevPurpose.WriteOff, TaxCaseKeys.Taxable, 7m), "2401", true)]));
        Assert.Equal(["11.90 H 10000/2406 RE-1", "10.70 H 10000/2401 RE-1"], Read(both));
        Assert.All(both.Bookings, b => Assert.Equal(DatevRecordKind.WriteOff, b.Kind));

        var fee = Received(0m) with { Fee = 5m };
        Assert.Equal((DatevPurpose.Fee, 5m), DatevRules.Payment(fee, Plan()).LeftOut.Single());
        Assert.Equal(["5.00 S 10000/2650"], Read(DatevRules.Payment(fee, Plan(more: [new(new DatevSlot(DatevPurpose.Fee), "2650")]))));
    }

    [Fact]
    public void A_sale_in_the_eu_names_the_vat_id_and_a_distance_sale_country_and_rate()
    {
        var supply = Sale("RE-1", new DatevAmount(TaxCaseKeys.IntraEuSupply, 0m, 100m)) with { Destination = new DatevDestination("GR", "GR123456789") };
        Assert.Equal("EL123456789", DatevRules.Document(supply, Plan()).Bookings.Single().Destination);
        var distance = Sale("RE-2", new DatevAmount(TaxCaseKeys.Oss, 25.5m, 125.5m)) with { Destination = new DatevDestination("FI", null) };
        var booking = DatevRules.Document(distance, Plan()).Bookings.Single();
        Assert.Equal(("8320", "FI", 25.5m), (booking.Contra, booking.Destination, booking.DestinationPercent));
    }

    [Fact]
    public void A_tax_rounded_per_line_is_told_and_one_that_does_not_fit_the_rate_is_not_booked()
    {
        static DatevAmount Taxed(decimal percent, decimal gross, decimal tax, int lines = 1) => new(TaxCaseKeys.Taxable, percent, gross, Tax: tax, Lines: lines);
        DatevTaxDifference[] Of(DatevInputTax inputTax, params DatevAmount[] amounts) => [.. Plan().TaxDifferences(amounts, inputTax)];
        Assert.Empty(Of(DatevInputTax.Deducted, Taxed(19m, 119m, 19m)));
        Assert.Equal((-0.02m, true), (Of(DatevInputTax.Deducted, Taxed(19m, 119m, 18.98m)).Single().Difference, Of(DatevInputTax.Deducted, Taxed(19m, 119m, 18.98m)).Single().IsRounding));
        Assert.Single(Read(DatevRules.Document(Sale("RE-1", Taxed(19m, 119m, 18.98m)), Plan())));

        // a cent per line, not more
        Assert.True(Of(DatevInputTax.Deducted, Taxed(19m, 119m, 19.08m, 8)).Single().IsRounding);
        Assert.False(Of(DatevInputTax.Deducted, Taxed(19m, 119m, 19.08m, 7)).Single().IsRounding);

        // two rates do not make up for each other
        var both = Sale("RE-2", Taxed(19m, 119m, 24m), Taxed(7m, 107m, 2m));
        Assert.Equal([5m, -5m], Of(DatevInputTax.Deducted, [.. both.Amounts]).Select(d => d.Difference));
        var outcome = DatevRules.Document(both, Plan());
        Assert.Equal((0, 0, 226m), (outcome.Bookings.Count, outcome.Gaps.Count, outcome.LeftOut.Single().Amount));

        // no tax is taken out of what one owes oneself, nor by who takes none off
        var wrong = new DatevAmount(TaxCaseKeys.Input, 19m, 110m, "goods", 10m, 1);
        Assert.Empty(Of(DatevInputTax.Deducted, new DatevAmount(TaxCaseKeys.InputReverseCharge, 19m, 100m, "goods", 0m, 1)));
        Assert.Empty(Of(DatevInputTax.None, wrong));
        Assert.Equal((DatevPurpose.Expense, 110m), DatevRules.Document(Purchase("ER-1", wrong), Plan()).LeftOut.Single());

        // the cash discount of such a document neither; the money is booked
        var paid = DatevRules.Payment(Paid(107.8m, Money("ER-1", 107.8m), Discount("ER-1", new TaxPart(TaxCaseKeys.Input, 19m, 20m, 2m, 22m))), Plan());
        Assert.Equal((1, (DatevPurpose.DiscountReceived, 22m)), (paid.Bookings.Count, paid.LeftOut.Single()));
    }

    [Theory]
    [InlineData("DE 123456789", "DE123456789")]
    [InlineData("GR123456789", "EL123456789")]
    [InlineData("EL123456789", "EL123456789")]
    [InlineData("XI123456789", "XI123456789")]
    [InlineData("CHE-123.456.789", null)]
    [InlineData("GB123456789", null)]
    [InlineData("NO123456789MVA", null)]
    public void The_columns_of_the_eu_hold_no_vat_id_of_another_country(string entered, string? expected)
    {
        var written = ExtfWriter.VatIdOf(entered);
        Assert.Equal(expected, written is { } id ? id.Country + id.Number : null);
        var supply = Sale("RE-1", new DatevAmount(TaxCaseKeys.EuService, 0m, 100m)) with { Destination = new DatevDestination("FR", entered) };
        Assert.Equal(expected ?? string.Empty, DatevRules.Document(supply, Plan()).Bookings.Single().Destination);
    }

    [Fact]
    public void A_file_is_a_month_and_never_lies_in_two_fiscal_years()
    {
        DatevBooking On(int year, int month, int day) => new() { Amount = 1m, Currency = "EUR", Account = "10000", Contra = "8400", Date = new DateOnly(year, month, day) };
        var batches = DatevRules.Batches([On(2027, 1, 2), On(2026, 12, 31), On(2026, 12, 30), On(2026, 12, 29)], new(2026, 11, 15), new(2027, 1, 10), 1, max: 2);
        Assert.Equal(
            [(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), 2026, 1, 2), (new(2026, 12, 1), new(2026, 12, 31), 2026, 2, 1), (new(2027, 1, 1), new(2027, 1, 10), 2027, 1, 1)],
            batches.Select(b => (b.From, b.To, b.FiscalYearStart.Year, b.Part, b.Bookings.Count)));
    }

    [Fact]
    public void Two_numbers_that_look_the_same_in_the_file_are_a_gap()
    {
        Assert.Empty(DatevRules.SameNumbers([Sale("RE-1"), Sale("RE-2"), Purchase("RE-1")]));
        Assert.Equal(2, DatevRules.SameNumbers([Sale("RE 1"), Sale("RE.1"), Sale("RE-2")]).Count);
    }
}
