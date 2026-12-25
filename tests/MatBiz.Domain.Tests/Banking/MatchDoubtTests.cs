using MatBiz.Domain.Banking;

namespace MatBiz.Domain.Tests.Banking;

/// <summary>When in doubt a person decides (E-06): what speaks against an item keeps it a suggestion, however well the rest fits.</summary>
public sealed class MatchDoubtTests
{
    private static readonly DateOnly Day = new(2026, 10, 15);

    private static OpenItem Item(string number, DateOnly? date = null) => new(new Guid("00000000-0000-0000-0000-000000000001"), "invoice", number, 100m, "Studio Nord GmbH", date ?? Day.AddDays(-10));

    /// <summary>The amount and the name are right and nothing else is open: only the purpose decides.</summary>
    private static MatchCandidate? Auto(string? purpose, OpenItem item) => PaymentMatcher.Auto(PaymentMatcher.Candidates(new PaymentInfo(100m, Day, "Studio Nord GmbH", null, purpose), [item]));

    [Theory]
    [InlineData("Danke")]
    [InlineData(null)]
    [InlineData("Rechnung RE-2026-0042")]
    [InlineData("re 2026 0042 vom 03.10.2026, Kundennummer 10815")]
    [InlineData("Rechnung RE-2026-0042 / 100,00 EUR")]
    [InlineData("Rechnung vom 03.10.2026")]
    [InlineData("Lieferung Kabel 12 Stueck, Danke")]
    [InlineData("Miete Oktober 2026")]
    [InlineData("Miete Oktober 2026 100,00")]
    [InlineData("Rechnung vom 03.10.2026, Kd.-Nr. 10815")]
    [InlineData("RE-2026-0042 Studio Nord, 22605 Hamburg")]
    [InlineData("RE-2026-0042 20261003123456")]
    [InlineData("Kundennummer 10815 Auftrag Nr. 12")]
    public void What_names_no_other_document_is_booked(string? purpose) => Assert.NotNull(Auto(purpose, Item("RE-2026-0042")));

    [Theory]
    [InlineData("Rechnung RE-2026-0041")]
    [InlineData("RE 2026/0041")]
    [InlineData("RE-2026-00421")]
    [InlineData("RE-2026-0041 und RE-2026-0042")]
    [InlineData("RE-2026-0042, 0043")]
    [InlineData("RE-2026-0042 + 0043")]
    [InlineData("Rechnung Nr. 41")]
    [InlineData("Rg.Nr. 4711")]
    [InlineData("RE4711 Danke")]
    [InlineData("Invoice INV-88")]
    [InlineData("Nr. 41")]
    [InlineData("Rechnung vom 03.10.2026 Nr. 41")]
    [InlineData("Rechnung 0041")]
    [InlineData("Nr. 2026-0041 vom 01.11.2026")]
    [InlineData("Rechnung vom 01.11.2026 Nr. 2026-0041")]
    [InlineData("Rechnung November Nr. 2026-0041")]
    [InlineData("Rechnung vom 03.10. 2026-0041")]
    [InlineData("2026-0042 und 2026-0041")]
    [InlineData("RE-2026-0042 2026-0041")]
    [InlineData("2026-0042, 0041")]
    [InlineData("Kundennr. 10815, 2026-0041,42 EUR 100,00")]
    public void What_names_another_one_waits(string purpose)
    {
        Assert.Null(Auto(purpose, Item("RE-2026-0042")));
        var match = Assert.Single(PaymentMatcher.Candidates(new PaymentInfo(100m, Day, "Studio Nord GmbH", null, purpose), [Item("RE-2026-0042")]));
        Assert.Contains(MatchReason.OtherNumber, match.Reasons);
    }

    /// <summary>What stands around the number of an invoice in real purposes; {0} is the number.</summary>
    private static readonly string[] Around =
    [
        "{0}", "Rechnung {0}", "Rechnung Nr. {0}", "Rechnungsnummer: {0}", "Rech.-Nr. {0}", "Rech.Nr.{0}", "Rg.-Nr. {0}", "RgNr {0}", "R-Nr. {0}", "RNr {0}", "Nr. {0}", "Invoice {0}", "Danke, {0}",
        "{0} vom 03.10.2026", "Nr. {0} v. 03.10.26", "Rechnung vom 03.10.2026 Nr. {0}", "Rechnung vom 3. Oktober 2026, {0}", "Rechnung Oktober Nr. {0}", "Rechnung Oktober 2026 Nr. {0}",
        "Kundennummer 10815, Rechnung {0}", "{0} Kd.-Nr. 10815", "KdNr. K-10815 {0}", "{0} Kunde 10815", "{0} Mandat M-2026-0815", "Mandatsreferenz MREF-2026-0815 {0}",
        "{0} / 100,00 EUR", "{0} EUR 100,00", "Betrag 1.100,00 EUR {0}", "{0} \u00fcber 100,00 \u20ac", "{0} IBAN DE89 3704 0044 0532 0130 00", "DE89370400440532013000 {0}", "{0} Studio Nord GmbH",
    ];

    /// <summary>Each number as it is on the invoice, then its own and another one in the ways payers write them.</summary>
    private static readonly (string Number, string[] Own, string[] Other)[] Written =
    [
        ("RE-2026-0042",
            ["RE-2026-0042", "RE 2026 0042", "re2026/0042", "RE20260042", "RE 2026 / 0042", "2026-0042", "2026/0042", "2026 0042", "20260042", "R2026-0042"],
            ["RE-2026-0041", "RE 2026 0041", "re2026/0041", "RE20260041", "RE 2026 / 0041", "2026-0041", "2026/0041", "2026 0041", "20260041", "R2026-0041", "2025-0042", "AR-2025-0041", "GS-2026-0042"]),
        ("2026-0042", ["2026-0042", "RE-2026-0042", "2026/0042", "20260042"], ["2026-0041", "RE-2026-0041", "2026/0041", "20260041"]),
        ("RE-10042", ["RE-10042", "RE 10042", "RE10042", "10042"], ["RE-10041", "RE 10041", "RE10041", "10041"]),
        ("10042", ["10042", "RE 10042", "RE10042"], ["10041", "RE 10041", "RE10041"]),
        ("INV-26-0042", ["INV-26-0042", "INV 26/0042", "26-0042", "260042"], ["INV-26-0041", "INV 26/0041", "26-0041", "260041"]),
    ];

    public static TheoryData<string, string, bool> Purposes()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var (number, own, other) in Written)
        {
            foreach (var around in Around)
            {
                foreach (var said in own)
                {
                    data.Add(number, around.Replace("{0}", said, StringComparison.Ordinal), true);
                }

                foreach (var said in other)
                {
                    data.Add(number, around.Replace("{0}", said, StringComparison.Ordinal), false);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Purposes))]
    public void The_own_number_is_booked_and_another_one_waits_however_it_is_written(string number, string purpose, bool booked) => Assert.Equal(booked, Auto(purpose, Item(number)) is not null);

    [Theory]
    [InlineData("10042", "Rechnung 10042 vom 03.10.2026", true)]
    [InlineData("10042", "10041", false)]
    [InlineData("10042", "10042 10043", false)]
    [InlineData("HV-1", "Rechnung HV-1 Danke", true)]
    [InlineData("HV-1", "Rechnung HV-2", false)]
    [InlineData("HV-1", "HV-1 HV-2", false)]
    [InlineData("12", "Rechnung 0012", true)]
    [InlineData("12", "Rechnung 13", false)]
    [InlineData("12", "Danke, 13.10.", true)]
    public void Short_numbers_and_numbers_of_digits_only_are_told_apart_too(string number, string purpose, bool booked) => Assert.Equal(booked, Auto(purpose, Item(number)) is not null);

    /// <summary>The own number is there: only another one with its letters, behind a word for a document or in a list with it is a doubt.</summary>
    [Theory]
    [InlineData("RE-2026-0042", "RE-2026-0042, Auftrag AU-2026-0017", true)]
    [InlineData("RE-2026-0042", "Auftrag AU-2026-0017, RE-2026-0042", true)]
    [InlineData("RE-2026-0042", "Auftrag Nr. 2026-0017, RE-2026-0042", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Lieferschein LS-2026-0031", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 zu Angebot AN-2026-0012", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Vertrag 2026-0815", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Projekt 2026-0017", true)]
    [InlineData("RE-2026-0042", "Projekt 2026-0017 / RE-2026-0042", true)]
    [InlineData("RE-2026-0042", "2026-0042 Bestellung 4500123456", true)]
    [InlineData("RE-2026-0042", "Rechnung 10/2026, RE-2026-0042", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 vom 20261003", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 03102026", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 01067 Dresden", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042, 01067 Dresden", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 0171 1234567", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042, 0171 1234567", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042, 1190,00", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042, 1190 EUR", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042, 2026", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Wartung 2026/2027", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 2026/2027", true)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Schuljahr 2025/2026", true)]
    [InlineData("RE-26-0042", "RE-26-0042 Leistung 10/2026", true)]
    [InlineData("RE-26-0042", "RE-26-0042, 10/2026", true)]
    [InlineData("RE-26-0042", "RE-26-0042 KW 41/2026", true)]
    [InlineData("RE-26-0042", "RE-26-0042 Bestellung 123456", true)]
    [InlineData("RE-26-0042", "RE-26-0042 123456", true)]
    [InlineData("42/2026", "42/2026 Leistungszeitraum 10/2026", true)]
    [InlineData("RE-2026-0042", "Rechnung 2026-0041 bezahlt, jetzt RE-2026-0042", false)]
    [InlineData("RE-2026-0042", "Rechnung vom 03.10.2026 Nr. 2026-0041 bezahlt, jetzt RE-2026-0042", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Kundennr. 10815RE-2026-0041", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 Auftrag 12 RE-2026-0041", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 und 2026-0043", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042/0043", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 und Nr. 0043", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 bis 0045", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042; 0043", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 + 0043 0051001234", false)]
    [InlineData("RE-2026-0042", "RE-2026-0042 20260043", false)]
    [InlineData("RE-2026-0042", "2026-0042 2026-0043", false)]
    [InlineData("RE-2026-0042", "2026-0041, RE-2026-0042", false)]
    [InlineData("RE-2026-0042", "0041 + RE-2026-0042", false)]
    [InlineData("RE-26-0042", "RE-26-0042, 26/0043", false)]
    [InlineData("RE-26-0042", "RE-26-0042 260043", false)]
    [InlineData("42/2026", "42/2026 41/2026", false)]
    [InlineData("42/2026", "42/2026 und 143/2026", false)]
    [InlineData("42/2026", "42/2026, 43", false)]
    public void Beside_the_own_number_only_another_document_is_a_doubt(string number, string purpose, bool booked) => Assert.Equal(booked, Auto(purpose, Item(number)) is not null);

    /// <summary>The own number is not there: whatever could be another one is a doubt.</summary>
    [Theory]
    [InlineData("RE-2026-0042", "Kundennr. 10815RE-2026-0041", false)]
    [InlineData("RE-2026-0042", "KdNr.10815RE2026-0041", false)]
    [InlineData("RE-2026-0042", "Kundennummer 10815RE-2026-0041 vom 03.10.2026", false)]
    [InlineData("RE-2026-0042", "Mandat 17RE-2026-0041", false)]
    [InlineData("RE-2026-0042", "Kundennr. 10815-RE20260041", false)]
    [InlineData("2026-0042", "Kundennr. 10815RE-2026-0041", false)]
    [InlineData("AR-2026-0042", "Kundennr. 10815AR-2026-0041", false)]
    [InlineData("RE-10042", "Kundennr. 10815RE-10041", false)]
    [InlineData("INV-26-0042", "Kundennr. 10815INV-26-0041", false)]
    [InlineData("RE-2026-0042", "Kundennr. 10815RE-2026-0042", true)]
    [InlineData("RE-2026-0042", "Kundennr. 10815", true)]
    [InlineData("10042", "Glaeubiger-ID DE98ZZZ09999999999", true)]
    [InlineData("RE-2026-10-04", "Rechnungsnummer 2026-10-03", false)]
    [InlineData("RE-2026-10-04", "RE-Nr. 2026-10-03", false)]
    [InlineData("RE-2026-10-04", "2026-10-03", false)]
    [InlineData("2026-10-04", "RE 2026-10-03", false)]
    [InlineData("RE-2026-10-04", "Rechnung 2026-10-04", true)]
    [InlineData("RE-2026-10-04", "RE-2026-10-04 vom 03.10.2026", true)]
    [InlineData("RE-2026-10-04", "Rechnung vom 03.10.2026", true)]
    [InlineData("RE-2026-10-04", "2026-10-03 vom 2026-10-04", false)]
    [InlineData("RE-2026-0042", "Rechnung vom 2026-10-03", true)]
    [InlineData("RE-26-0042", "Miete 10/2026", true)]
    [InlineData("RE-26-0042", "Miete 10/2026 11/2026", true)]
    [InlineData("RE-26-0042", "26/0041", false)]
    [InlineData("RE-26-0042", "Rechnung 10/2026", false)]
    [InlineData("42/2026", "Rechnung 42/2026", true)]
    [InlineData("42/2026", "41/2026", false)]
    [InlineData("42/2026", "143/2026", false)]
    [InlineData("42/2026", "9/2026", false)]
    [InlineData("R-2026-101", "R-2026-98", false)]
    [InlineData("R-2026-101", "2026-98", false)]
    [InlineData("RE-2026-0042", "Rechnung 2026/2027", false)]
    [InlineData("RE-2026-0042", "Rechnung Oktober 2026", true)]
    [InlineData("RE-2026-0042", "Auftrag AU-2026-0042", false)]
    public void Without_the_own_number_any_other_of_the_kind_is_a_doubt(string number, string purpose, bool booked) => Assert.Equal(booked, Auto(purpose, Item(number)) is not null);

    /// <summary>The end-to-end reference stands behind the purpose, with a space only.</summary>
    [Theory]
    [InlineData("0051001234", true)]
    [InlineData("000012345", true)]
    [InlineData("20261003-0001", true)]
    [InlineData("PAY-20261003-17", true)]
    [InlineData("20261003", true)]
    [InlineData("20261003T123456", true)]
    [InlineData("20261003123456", true)]
    [InlineData("2000012345", true)]
    [InlineData("1900012345", true)]
    [InlineData("4500123456", true)]
    [InlineData("0001", true)]
    [InlineData("RE-2026-0042", true)]
    [InlineData("RE-2026-0041", false)]
    [InlineData("2026-0041", false)]
    [InlineData("20260041", false)]
    public void A_reference_behind_the_own_number_is_a_doubt_only_as_another_document(string reference, bool booked)
    {
        Assert.Equal(booked, Auto("RE-2026-0042 " + reference, Item("RE-2026-0042")) is not null);
    }

    [Fact]
    public void A_long_purpose_is_searched_in_time()
    {
        foreach (var part in new[] { "re ", "0", "2026-", "rechnung nr. ", "Kundennr. 10815re ", ", und ", "a1 ", "2026-0815 x ", "      ", "0171 " })
        {
            var purpose = string.Concat(Enumerable.Repeat(part, 2000 / part.Length));
            Assert.NotNull(Auto("RE-2026-0042 Danke " + purpose + "Ende", Item("RE-2026-0042")));
        }
    }

    [Fact]
    public void Money_that_came_before_the_document_needs_its_number()
    {
        Assert.Null(Auto("Danke", Item("RE-2026-0042", Day.AddDays(1))));
        Assert.NotNull(Auto("Rechnung RE-2026-0042", Item("RE-2026-0042", Day.AddDays(1))));
        Assert.NotNull(Auto("Danke", Item("RE-2026-0042", Day)));
    }
}
