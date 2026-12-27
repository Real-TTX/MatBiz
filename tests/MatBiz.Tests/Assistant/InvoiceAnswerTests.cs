using System.Text.Json;
using MatBiz.Assistant.Business;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Documents.Reading;

namespace MatBiz.Tests.Assistant;

/// <summary>What is made of the answer about an invoice (C-06): what is not known stays open, and what MatBiz read itself stays. Pure, without an app.</summary>
public sealed class InvoiceAnswerTests
{
    [Theory]
    [InlineData("reverseCharge", "AE")]
    [InlineData("intraEu", "K")]
    [InlineData("export", "G")]
    [InlineData("exempt", "E")]
    [InlineData("smallBusiness", "E")]
    public void Why_there_is_no_tax_goes_to_the_lines_and_the_amounts(string says, string category)
    {
        const string Reason = "Tax liability transfers to the recipient";
        var read = Read($$"""
            { "number": "1", "lines": [ { "name": "Licence", "net": 1000, "taxPercent": 0 }, { "name": "Support", "net": 500 } ],
              "taxes": [ { "percent": 0, "net": 1500, "tax": 0 } ], "totals": { "net": 1500, "tax": 0, "gross": 1500 }, "noTaxCase": "{{says}}", "noTaxReason": "{{Reason}}" }
            """)!;
        Assert.All(read.Lines, l => Assert.Equal((category, 0m), (l.TaxCategory, l.TaxPercent)));
        Assert.Equal(new ReadTaxDto(category, 0m, 1500m, 0m, Reason), Assert.Single(read.Taxes));

        // without amounts per tax the sentence still gets to the document
        read = Read($$"""{ "number": "1", "lines": [ { "name": "Licence", "net": 1000 } ], "totals": { "gross": 1000 }, "noTaxCase": "{{says}}", "noTaxReason": "{{Reason}}" }""")!;
        Assert.Equal(new ReadTaxDto(category, 0m, 1000m, 0m, Reason), Assert.Single(read.Taxes));
    }

    [Fact]
    public void A_reason_that_is_not_printed_or_not_named_is_none()
    {
        const string Json = """{ "number": "1", "lines": [ { "name": "Licence", "net": 1000 } ], "totals": { "gross": 1000 }, "noTaxCase": "reverseCharge", "noTaxReason": "Reverse charge" }""";
        Assert.Null(Assert.Single(Read(Json, "Rechnung 1 Licence 1.000,00")!.Lines).TaxCategory);
        Assert.Equal("AE", Assert.Single(Read(Json, "Rechnung 1 Licence 1.000,00 Reverse-Charge")!.Lines).TaxCategory);
        Assert.Null(Assert.Single(Read(Json.Replace("Reverse charge", "", StringComparison.Ordinal))!.Lines).TaxCategory);

        // beside a tax the reason is for the lines without one
        var mixed = Read("""
            { "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 }, { "name": "B", "net": 50, "taxPercent": 0 } ],
              "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 0, "net": 50, "tax": 0 } ], "noTaxCase": "exempt", "noTaxReason": "Exempt" }
            """)!;
        Assert.Equal([(null, 19m), ("E", 0m)], mixed.Lines.Select(l => (l.TaxCategory, l.TaxPercent)));
        Assert.Equal([("S", 19m, null), ("E", 0m, "Exempt")], mixed.Taxes.Select(t => (t.Category, t.Percent, t.ExemptionReason)));
    }

    [Fact]
    public void A_rate_that_stands_at_the_totals_only_is_the_rate_of_the_lines()
    {
        // left out at the lines, or written as the zero of the form
        foreach (var line in new[] { """{ "name": "A", "net": 100 }""", """{ "name": "A", "net": 100, "taxPercent": 0 }""" })
        {
            var read = Read($$"""{ "number": "1", "lines": [ {{line}} ], "taxes": [ { "percent": 19, "net": 100, "tax": 19 } ], "totals": { "gross": 119 } }""")!;
            Assert.Equal((19m, 100m), (Assert.Single(read.Lines).TaxPercent, read.Lines[0].Net));
        }

        // with two of them nobody knows whose they are: the amounts per rate stand for the lines
        var two = Read("""
            { "number": "1", "lines": [ { "name": "A", "net": 100 }, { "name": "B", "net": 50 } ],
              "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 7, "net": 50, "tax": 3.5 } ] }
            """)!;
        Assert.Empty(two.Lines);
        Assert.True(two.LinesOmitted);
        Assert.Equal(2, two.Taxes.Count);
    }

    [Fact]
    public void Prices_with_tax_are_taxed_once()
    {
        // three pieces of a till receipt: the lines add up to the total with tax
        const string Lines = """[ { "name": "A", "quantity": 3, "unitPrice": 9.99, "net": 29.97, "taxPercent": 19 }, { "name": "B", "net": 5, "taxPercent": 19 }, { "name": "C", "net": 5, "taxPercent": 19 } ]""";
        var read = Read($$"""{ "number": "1", "lines": {{Lines}}, "totals": { "net": 33.59, "tax": 6.38, "gross": 39.97 } }""")!;
        Assert.Equal(33.59m, read.Lines.Sum(l => l.Net));
        Assert.Equal(8.394958m, read.Lines[0].UnitPrice);

        // only the total is there, and the paper says that the prices include it
        read = Read($$"""{ "number": "1", "lines": {{Lines}}, "pricesIncludeTax": true, "taxes": [ { "percent": 19 } ], "totals": { "gross": 39.97 } }""")!;
        Assert.Equal(33.59m, read.Lines.Sum(l => l.Net));

        // net prices stay, whatever the model says of them
        read = Read("""{ "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 } ], "pricesIncludeTax": true, "totals": { "net": 100, "tax": 19, "gross": 119 } }""")!;
        Assert.Equal(100m, Assert.Single(read.Lines).Net);
    }

    [Fact]
    public void An_amount_per_rate_is_completed_by_the_totals_or_there_is_none()
    {
        Assert.Equal(new ReadTaxDto("S", 19m, 100m, 19m), Assert.Single(Read("""{ "number": "1", "taxes": [ { "percent": 19, "tax": 19 } ], "totals": { "gross": 119 } }""")!.Taxes));
        Assert.Equal(new ReadTaxDto("S", 19m, 100m, 19m), Assert.Single(Read("""{ "number": "1", "taxes": [ { "percent": 19 } ], "totals": { "gross": 119 } }""")!.Taxes));

        // a part would pass for the whole
        Assert.Empty(Read("""{ "number": "1", "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 7, "tax": 3.5 } ], "totals": { "gross": 172.50 } }""")!.Taxes);
        Assert.Empty(Read("""{ "number": "1", "taxes": [ { "percent": 19, "tax": 19 } ], "totals": { "gross": 172.50 } }""")!.Taxes);
        Assert.Empty(Read("""{ "number": "1", "taxes": [ { "net": 100, "tax": 19 } ], "totals": { "gross": 119 } }""")!.Taxes);
    }

    [Fact]
    public void The_cash_discount_has_both_numbers_and_stands_in_the_file()
    {
        const string Json = """{ "number": "1", "cashDiscountPercent": 2, "cashDiscountDays": 14 }""";
        Assert.Equal((2m, 14), DiscountOf(Read(Json)!));
        Assert.Equal((2m, 14), DiscountOf(Read(Json, "Rechnung 1, 14 Tage 2 % Skonto")!));
        Assert.Equal((0m, 0), DiscountOf(Read(Json, "Rechnung 1, zahlbar sofort")!));
        Assert.Equal((0m, 0), DiscountOf(Read("""{ "number": "1", "cashDiscountPercent": 2 }""")!));
        Assert.Equal((0m, 0), DiscountOf(Read("""{ "number": "1", "cashDiscountPercent": 25, "cashDiscountDays": 14 }""")!));

        static (decimal, int) DiscountOf(ReadInvoiceDto read) => (read.CashDiscountPercent, read.CashDiscountDays);
    }

    [Fact]
    public void What_MatBiz_read_itself_stays()
    {
        var guess = new ReadInvoiceDto
        {
            Source = InvoiceSources.Pdf, Kind = ReadInvoiceKind.Invoice, Number = "RE-1", InvoiceDate = new DateOnly(2026, 6, 10), Currency = "EUR",
            Seller = new ReadPartyDto { Name = "HiFi-Versand", VatId = "DE136695976", Iban = "DE02120300000000202051" },
            Taxes = [new ReadTaxDto("S", 19m, 100m, 19m)], Totals = new ReadTotalsDto(null, 100m, 19m, 119m, 0m, 0m, 119m),
            CashDiscountPercent = 2m, CashDiscountDays = 14,
        };
        var read = Read("""{ "number": "RE-1", "seller": { "street": "Weg 1" }, "lines": [ { "name": "A", "net": 100 } ] }""", guess: guess)!;
        Assert.Equal(("HiFi-Versand", "Weg 1", "DE136695976", "DE02120300000000202051"), (read.Seller!.Name, read.Seller.Street, read.Seller.VatId, read.Seller.Iban));
        Assert.Equal((guess.InvoiceDate, "EUR", 2m, 14, false), (read.InvoiceDate, read.Currency, read.CashDiscountPercent, read.CashDiscountDays, read.IsPartial));
        Assert.Equal((119m, 19m), (read.Totals!.Gross, Assert.Single(read.Lines).TaxPercent));

        // another total than the one in the text does not hide the difference; the discount the answer names counts, percent and days together
        read = Read("""{ "number": "RE-1", "lines": [ { "name": "A", "net": 200, "taxPercent": 19 } ], "totals": { "gross": 238 }, "cashDiscountPercent": 5, "cashDiscountDays": 30 }""", guess: guess)!;
        Assert.Equal((119m, 5m, 30), (read.Totals!.Gross, read.CashDiscountPercent, read.CashDiscountDays));

        // one that adds up is not replaced by what the text calls a total (a weight, the sum of an order)
        read = Read("""{ "number": "RE-1", "lines": [ { "name": "A", "net": 200, "taxPercent": 19 } ], "totals": { "net": 200, "tax": 38, "gross": 238 } }""", guess: guess)!;
        Assert.Equal((200m, 38m, 238m), (read.Totals!.Net, read.Totals.Tax, read.Totals.Gross));

        // a credit note keeps its sign, whoever saw that it is one
        read = Read("""{ "kind": "creditNote", "number": "GS-1", "lines": [ { "name": "A", "net": 100 } ] }""", guess: guess)!;
        Assert.Equal((ReadInvoiceKind.CreditNote, -119m, -100m), (read.Kind, read.Totals!.Gross, Assert.Single(read.Lines).Net));
        Assert.Null(Read("{}", guess: guess));
    }

    [Fact]
    public void What_was_paid_before_and_the_rounding_stay_with_the_answer()
    {
        var guess = new ReadInvoiceDto { Source = InvoiceSources.Pdf, Totals = new ReadTotalsDto(null, null, null, 1250m, 0m, 0m, 1250m) };
        var found = new ReadInvoiceDto { Source = InvoiceSources.Recognized, Totals = new ReadTotalsDto(null, null, null, 119m, 50m, 0.01m, 69.01m) };
        Assert.Equal(new ReadTotalsDto(null, null, null, 1250m, 50m, 0.01m, 1200.01m), InvoiceTerms.Completed(found, guess).Totals);
        found = found with { Totals = new ReadTotalsDto(null, null, null, null, 50m, 0.01m) };
        Assert.Equal(new ReadTotalsDto(null, null, null, 1250m, 50m, 0.01m, 1200.01m), InvoiceTerms.Completed(found, guess).Totals);
        found = found with { Totals = new ReadTotalsDto(null, 100m, 19m, 119m, 50m, 0m, 69m) };
        Assert.Equal(found.Totals, InvoiceTerms.Completed(found, guess).Totals);
        Assert.False(InvoiceTerms.Completed(found, guess with { IsPartial = true }).IsPartial);
    }

    [Fact]
    public void The_zero_of_the_form_is_no_rate_beside_several_others()
    {
        const string Taxes = """ "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 7, "net": 50, "tax": 3.5 } ] """;
        var read = Read($$"""{ "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 0 }, { "name": "B", "net": 50, "taxPercent": 0 } ], {{Taxes}} }""")!;
        Assert.Equal((0, true, 2, false), (read.Lines.Count, read.LinesOmitted, read.Taxes.Count, read.IsTaxOpen));

        // a line without an amount takes the others nothing, and one with a reason for its zero keeps it
        read = Read($$"""{ "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 }, { "name": "B", "net": 50, "taxPercent": 7 }, { "name": "Gift", "net": 0, "taxPercent": 0 } ], {{Taxes}} }""")!;
        Assert.Equal([19m, 7m, 19m], read.Lines.Select(l => l.TaxPercent));
        read = Read("""
            { "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 }, { "name": "B", "net": 50, "taxPercent": 0 } ],
              "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 0, "net": 50, "tax": 0 } ] }
            """)!;
        Assert.Equal([19m, 0m], read.Lines.Select(l => l.TaxPercent));
        Assert.True(read.IsTaxOpen);
    }

    [Fact]
    public void The_total_of_a_text_that_is_cut_off_counts_when_it_adds_up()
    {
        const string Json = """{ "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 } ], "totals": { "net": 100, "tax": 19, "gross": 119 } }""";
        const string Text = "Rechnung 1 A 100,00 Netto 100,00 MwSt 19,00 Gesamtbetrag 119,00";
        var read = Read(Json, Text, partial: true)!;
        Assert.Equal((true, 119m), (read.IsPartial, read.Totals?.Gross));

        // with two rates the paper prints the tax of each and not their sum
        read = Read("""
            { "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 }, { "name": "B", "net": 50, "taxPercent": 7 } ],
              "taxes": [ { "percent": 19, "net": 100, "tax": 19 }, { "percent": 7, "net": 50, "tax": 3.5 } ], "totals": { "net": 150, "tax": 22.5, "gross": 172.5 } }
            """, "Rechnung 1 Netto 150,00 19 % auf 100,00 19,00 7 % auf 50,00 3,50 Gesamtbetrag 172,50", partial: true)!;
        Assert.Equal((22.50m, 172.50m), (read.Totals!.Tax, read.Totals.Gross));

        // what is carried over is no total: without its tax, or with one that only MatBiz worked out
        Assert.Null(Read("""{ "number": "1", "totals": { "gross": 119 } }""", Text, partial: true)!.Totals);
        Assert.Null(Read("""{ "number": "1", "totals": { "net": 119, "tax": 0, "gross": 119 } }""", Text, partial: true)!.Totals);
        var guess = new ReadInvoiceDto { Source = InvoiceSources.Pdf, Taxes = [new ReadTaxDto("S", 19m, 420.17m, 79.83m)], Totals = new ReadTotalsDto(null, 420.17m, 79.83m, 500m, 0m, 0m, 500m) };
        read = Read("""{ "number": "1", "lines": [ { "name": "A", "net": 100, "taxPercent": 19 } ] }""", "Rechnung 1 inkl. 19 % MwSt Summe Seite 1 500,00", guess, partial: true)!;
        Assert.Null(read.Totals);
        Assert.Equal(500m, Read("""{ "number": "1" }""", "Rechnung 1 inkl. 19 % MwSt Summe 500,00", guess)!.Totals!.Gross);
    }

    private static ReadInvoiceDto? Read(string json, string? source = null, ReadInvoiceDto? guess = null, bool partial = false)
    {
        using var document = JsonDocument.Parse(json);
        return InvoiceAnswer.Read(document.RootElement, [], source, guess, partial);
    }
}
