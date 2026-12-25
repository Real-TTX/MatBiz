using System.Text;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;

namespace MatBiz.Domain.Tests.Datev;

/// <summary>The files as DATEV reads them (S-02): the first two tests are those of generation 2, character by character.</summary>
public sealed class ExtfWriterTests
{
    private static readonly DatevHeader October = new()
    {
        CreatedAt = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc), Consultant = 1234567, Client = 12345, FiscalYearStart = new DateOnly(2026, 1, 1), From = new DateOnly(2026, 10, 1),
        To = new DateOnly(2026, 10, 31), Chart = DatevChart.Skr03,
    };

    private static string[] Lines(string text) => text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The fields of a line, quotes and all.</summary>
    private static List<string> Fields(string line)
    {
        List<string> fields = [];
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            quoted ^= c == '"';
            if (c == ';' && !quoted)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }

    private static DatevBooking Booking(string? text = null, string reference = "RE-1") => new()
    {
        Amount = 1m, Debit = true, Currency = "EUR", Account = "10000", Contra = "8400", Date = DatevRulesTests.October30, Reference = reference, Text = text ?? string.Empty,
    };

    [Fact]
    public void Each_rate_of_an_invoice_is_one_booking_from_the_debtor_to_the_revenue_account()
    {
        var plan = DatevRulesTests.Plan();
        var invoice = DatevRulesTests.Sale("RE-00001", new(TaxCaseKeys.Taxable, 19m, 119m), new(TaxCaseKeys.Taxable, 7m, 10.70m), new(TaxCaseKeys.Margin, 0m, 449m));
        var credit = DatevRulesTests.Sale("GS-00001", new DatevAmount(TaxCaseKeys.Taxable, 19m, -119m)) with { CounterOf = "RE-00001" };
        DatevBooking[] bookings = [.. DatevRules.Document(invoice, plan).Bookings, .. DatevRules.Document(credit, plan).Bookings];

        var lines = Lines(ExtfWriter.Bookings(October, bookings));
        Assert.Equal(6, lines.Length);
        Assert.StartsWith("\"EXTF\";700;21;\"Buchungsstapel\";13;20261101080000000;;\"MB\";\"MatBiz\";\"\";1234567;12345;20260101;4;20261001;20261031;", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;", lines[1], StringComparison.Ordinal);
        Assert.StartsWith("119,00;\"S\";\"EUR\";;;;10000;8400;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[2], StringComparison.Ordinal);
        Assert.StartsWith("10,70;\"S\";\"EUR\";;;;10000;8300;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[3], StringComparison.Ordinal);
        Assert.StartsWith("449,00;\"S\";\"EUR\";;;;10000;8200;\"\";3010;\"RE-00001\";\"\";;\"Klangfreund, Bremen\"", lines[4], StringComparison.Ordinal);
        Assert.StartsWith("119,00;\"H\";\"EUR\";;;;10000;8400;\"\";3010;\"GS-00001\";\"RE-00001\";;\"Klangfreund, Bremen\"", lines[5], StringComparison.Ordinal);
    }

    [Fact]
    public void The_fiscal_year_starts_in_the_month_of_the_settings()
    {
        var march = October with { FiscalYearStart = DatevRules.FiscalYearStart(new DateOnly(2026, 3, 1), 7), From = new DateOnly(2026, 3, 1), To = new DateOnly(2026, 3, 31) };
        var text = ExtfWriter.Bookings(march, []);
        Assert.Contains(";20250701;4;20260301;20260331;", text, StringComparison.Ordinal);
        Assert.Equal(2, Lines(text).Length);
        Assert.Equal(new DateOnly(2026, 7, 1), DatevRules.FiscalYearStart(new DateOnly(2026, 7, 1), 7));
    }

    [Fact]
    public void Every_line_has_every_column_and_nothing_is_locked()
    {
        var lines = Lines(ExtfWriter.Bookings(October, [Booking() with { TaxDay = new DateOnly(2026, 9, 28), Destination = "FI", DestinationPercent = 25.5m }]));
        var header = Fields(lines[0]);
        Assert.Equal((31, "\"MatBiz 2026-10-01 - 2026-10-31\"", "1", "0", "0", "\"EUR\"", "\"03\""), (header.Count, header[16], header[18], header[19], header[20], header[21], header[26]));
        Assert.Equal(125, Fields(lines[1]).Count);
        var row = Fields(lines[2]);
        Assert.Equal((125, "\"FI\"", "25,50", "0", "28092026", "28092026"), (row.Count, row[39], row[40], row[113], row[114], row[115]));
        Assert.Equal(("EU-Land u. UStID (Bestimmung)", "Festschreibung", "Leistungsdatum", "Datum Zuord. Steuerperiode"),
            (ExtfWriter.BookingColumns[39], ExtfWriter.BookingColumns[113], ExtfWriter.BookingColumns[114], ExtfWriter.BookingColumns[115]));
    }

    [Fact]
    public void Text_is_quoted_and_cut_to_the_field_length()
    {
        string TextOf(string text) => Fields(Lines(ExtfWriter.Bookings(October, [Booking(text)]))[2])[13];
        Assert.Equal("\"Zoll 12\"\" \"\"HiFi\"\", K\u00f6ln\"", TextOf("Zoll 12\" \"HiFi\"; K\u00f6ln"));
        Assert.Equal("\"a b c\"", TextOf("a\r\nb\tc\u0007"));
        Assert.Equal("\"=1+1\"", TextOf("=1+1"));

        // characters windows-1252 does not have: the nearest one, never another meaning
        Assert.Equal("\"Lodz Dvorak \u20ac ? s\"", TextOf("\u0141\u00f3d\u017a Dvo\u0159\u00e1k \u20ac \u65e5 \u015b").Replace("\u00f3", "o", StringComparison.Ordinal).Replace("\u00e1", "a", StringComparison.Ordinal));
        Assert.Equal("\"?\"", TextOf("\U0001F600"));

        // sixty characters count, a doubled quote as one
        Assert.Equal("\"" + new string('x', 59) + "\"\"\"", TextOf(new string('x', 59) + "\"yz"));
        Assert.All(TextOf(string.Concat(Enumerable.Range(1, 0xD7FF).Select(c => (char)c).Where(c => c % 97 == 0))), c => Assert.True(DatevText.Has(c)));
    }

    [Fact]
    public void A_number_keeps_what_tells_it_apart()
    {
        Assert.Equal("RE-2026/0001", DatevText.Reference("RE-2026/0001"));
        Assert.Equal("RE-Mu-1-2", DatevText.Reference("RE M\u00fc.1;2"));
        var number = new string('9', 30) + "-ABCDEF-01";
        Assert.Equal((36, true), (DatevText.Reference(number).Length, number.EndsWith(DatevText.Reference(number), StringComparison.Ordinal)));
    }

    [Fact]
    public void What_the_format_cannot_hold_is_refused()
    {
        Assert.Throws<ArgumentException>(() => ExtfWriter.Bookings(October, [Booking() with { Amount = 0m }]));
        Assert.Throws<ArgumentException>(() => ExtfWriter.Bookings(October, [Booking() with { Amount = 10_000_000_000m }]));
        Assert.Throws<ArgumentException>(() => ExtfWriter.Bookings(October, [Booking() with { Date = new DateOnly(2026, 11, 1) }]));
        Assert.Throws<ArgumentException>(() => ExtfWriter.Bookings(October, [Booking() with { Account = "1;2" }]));
        Assert.Throws<ArgumentException>(() => ExtfWriter.Bookings(October, [.. Enumerable.Repeat(Booking(), ExtfWriter.MaxBookings + 1)]));
    }

    [Fact]
    public void Customers_and_suppliers_have_a_file_of_their_own()
    {
        var lines = Lines(ExtfWriter.Parties(October,
        [
            new DatevPartyRow { Account = "10001", IsBusiness = true, Name = "Klangfreund GmbH", VatId = "DE 136695976", Street = "Am Markt 1", PostalCode = "28195", City = "Bremen", Country = "DE" },
            new DatevPartyRow { Account = "70001", Name = "Sound Ltd", PostalCode = "SW1A 1AA", City = "London", Country = "GB" },
        ]));
        Assert.StartsWith("\"EXTF\";700;16;\"Debitoren/Kreditoren\";5;20261101080000000;;\"MB\";\"MatBiz\";\"\";1234567;12345;20260101;4;;;\"\";\"\";;;;\"\";;\"\";;;\"03\";;;\"\";\"\"", lines[0], StringComparison.Ordinal);
        Assert.Equal((31, 254), (Fields(lines[0]).Count, Fields(lines[1]).Count));
        var business = Fields(lines[2]);
        Assert.Equal((254, "10001", "\"Klangfreund GmbH\"", "\"2\"", "\"DE\"", "\"136695976\""), (business.Count, business[0], business[1], business[6], business[8], business[9]));
        Assert.Equal(("\"STR\"", "\"Am Markt 1\"", "\"28195\"", "\"Bremen\"", "\"DE\""), (business[14], business[15], business[17], business[18], business[19]));
        var abroad = Fields(lines[3]);
        Assert.Equal(("\"Sound Ltd\"", "\"0\"", "\"\"", "\"SW1A 1AA London\""), (abroad[5], abroad[6], abroad[17], abroad[18]));
    }
}
