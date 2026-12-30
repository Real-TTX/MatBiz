using System.Text;
using MatBiz.Domain.Banking;

namespace MatBiz.Domain.Tests.Banking;

/// <summary>
/// The files of the banks as they are written (E-06): the headers follow the exports of each bank, every name and number in them is invented. What cannot be read is
/// named with its line, and nothing of another account comes in.
/// </summary>
public sealed class BankExportTests
{
    private const string Own = "DE89370400440532013000";

    private const string Customer = "DE02120300000000202051";

    private const string Supplier = "DE75512108001245126199";

    private static StatementFile Read(string text, string? account = null) => StatementFile.Read(Encoding.UTF8.GetBytes(text), account: account);

    private static (string Key, string Line, string Text)[] Problems(StatementFile file) =>
        [.. file.Problems.Select(p => StatementProblem.Split(p)).Select(p => (p.Key, p.Arguments.ElementAtOrDefault(0) ?? "", p.Arguments.ElementAtOrDefault(1) ?? ""))];

    // ------------------------------------------------------------------------------------------------ the tables of the banks

    private const string Sparkasse = $"""
        "Auftragskonto";"Buchungstag";"Valutadatum";"Buchungstext";"Verwendungszweck";"Glaeubiger ID";"Mandatsreferenz";"Kundenreferenz (End-to-End)";"Sammlerreferenz";"Lastschrift Ursprungsbetrag";"Auslagenersatz Ruecklastschrift";"Beguenstigter/Zahlungspflichtiger";"Kontonummer/IBAN";"BIC (SWIFT-Code)";"Betrag";"Waehrung";"Info"
        "{Own}";"15.10.26";"15.10.26";"GUTSCHR. UEBERWEISUNG";"Rechnung RE-2026-0004";"";"";"NOTPROVIDED";"";"";"";"Studio Nord GmbH";"{Customer}";"TESTDEFFXXX";"238,00";"EUR";"Umsatz gebucht"
        "{Own}";"14.10.26";"14.10.26";"FOLGELASTSCHRIFT";"Beitrag";"DE00ZZZ00000000000";"M-1";"B-1";"";"";"";"Funknetz Musterland GmbH";"{Supplier}";"TESTDEFFXXX";"-59,95";"EUR";"Umsatz gebucht"
        """;

    private const string Dkb = $"""
        "Girokonto";"{Own}"
        "Kontostand vom 17.10.2026:";"1.234,56 €"
        ""
        "Buchungsdatum";"Wertstellung";"Status";"Zahlungspflichtige*r";"Zahlungsempfänger*in";"Verwendungszweck";"Umsatztyp";"IBAN";"Betrag (€)";"Gläubiger-ID";"Mandatsreferenz";"Kundenreferenz"
        "15.10.26";"15.10.26";"Gebucht";"Studio Nord GmbH";"Klangwerk HiFi GmbH";"Rechnung RE-2026-0004";"Eingang";"{Customer}";"238";"";"";""
        "14.10.26";"14.10.26";"Gebucht";"Klangwerk HiFi GmbH";"Funknetz Musterland GmbH";"Beitrag";"Ausgang";"{Supplier}";"-59,95";"";"";""
        """;

    private const string Commerzbank = $"""
        Buchungstag;Wertstellung;Umsatzart;Buchungstext;Betrag;Währung;IBAN Kontoinhaber;Kategorie
        15.10.2026;15.10.2026;Gutschrift;Studio Nord GmbH Rechnung RE-2026-0004;238,00;EUR;{Own};Einnahmen
        14.10.2026;14.10.2026;Lastschrift;Funknetz Musterland GmbH Beitrag;-59,95;EUR;{Own};Kommunikation
        """;

    private const string CommerzbankOld = $"""
        Buchungstag;Wertstellung;Umsatzart;Buchungstext;Betrag;Währung;Auftraggeberkonto;Bankleitzahl Auftraggeberkonto;IBAN Auftraggeberkonto;Kategorie
        15.10.2026;15.10.2026;Gutschrift;Studio Nord GmbH Rechnung RE-2026-0004;238,00;EUR;532013000;37040044;{Own};
        14.10.2026;14.10.2026;Lastschrift;Funknetz Musterland GmbH Beitrag;-59,95;EUR;532013000;37040044;{Own};
        """;

    // Deutsche Bank, and Postbank since it uses the same system
    private const string DeutscheBank = $"""
        Umsätze Girokonto;;;Kundennummer: 000 0000000
        01.10.2026 - 17.10.2026
        Buchungstag;Wert;Umsatzart;Begünstigter / Auftraggeber;Verwendungszweck;IBAN / Kontonummer;BIC;Kundenreferenz;Mandatsreferenz;Gläubiger ID;Fremde Gebühren;Betrag;Abweichender Empfänger;Anzahl der Aufträge;Anzahl der Schecks;Soll;Haben;Währung
        15.10.2026;15.10.2026;SEPA-Gutschrift;Studio Nord GmbH;Rechnung RE-2026-0004;{Customer};TESTDEFFXXX;NOTPROVIDED;;;;;;;;;238,00;EUR
        14.10.2026;14.10.2026;SEPA-Lastschrift;Funknetz Musterland GmbH;Beitrag;{Supplier};TESTDEFFXXX;B-1;M-1;DE00ZZZ00000000000;;12,34;Jemand anders;;;-59,95;;EUR
        """;

    private const string PostbankOld = $"""
        Umsatzauskunft
        Name;Klangwerk HiFi GmbH
        IBAN;{Own}

        Buchungsdatum;Wertstellung;Umsatzart;Buchungsdetails;Auftraggeber;Empfänger;Betrag (€);Saldo (€)
        15.10.2026;15.10.2026;Gutschrift;Rechnung RE-2026-0004;Studio Nord GmbH;Klangwerk HiFi GmbH;238,00 €;1.000,00 €
        14.10.2026;14.10.2026;Lastschrift;Beitrag;Klangwerk HiFi GmbH;Funknetz Musterland GmbH;-59,95 €;762,00 €
        """;

    private const string Ing = $"""
        Umsatzanzeige;Datei erstellt am: 17.10.2026 09:00

        IBAN;{Own}
        Kontoname;Girokonto
        Bank;ING
        Kunde;Klangwerk HiFi GmbH
        Zeitraum;01.10.2026 - 17.10.2026
        Saldo;1.234,56;EUR

        Buchung;Wertstellungsdatum;Auftraggeber/Empfänger;Buchungstext;Verwendungszweck;Saldo;Währung;Betrag;Währung
        15.10.2026;15.10.2026;Studio Nord GmbH;Gutschrift;Rechnung RE-2026-0004;1.000,00;EUR;238,00;EUR
        14.10.2026;14.10.2026;Funknetz Musterland GmbH;Lastschrift;Beitrag;762,00;EUR;-59,95;EUR
        """;

    private const string Volksbank = $"""
        Bezeichnung Auftragskonto;IBAN Auftragskonto;BIC Auftragskonto;Bankname Auftragskonto;Buchungstag;Valutadatum;Name Zahlungsbeteiligter;IBAN Zahlungsbeteiligter;BIC (SWIFT-Code) Zahlungsbeteiligter;Buchungstext;Verwendungszweck;Betrag;Waehrung;Saldo nach Buchung;Bemerkung;Gekennzeichneter Umsatz;Glaeubiger ID;Mandatsreferenz
        Girokonto;{Own};TESTDEFFXXX;Testbank;15.10.2026;15.10.2026;Studio Nord GmbH;{Customer};TESTDEFFXXX;Gutschrift;Rechnung RE-2026-0004;238,00;EUR;1000,00;;;;
        Girokonto;{Own};TESTDEFFXXX;Testbank;14.10.2026;14.10.2026;Funknetz Musterland GmbH;{Supplier};TESTDEFFXXX;Lastschrift;Beitrag;-59,95;EUR;762,00;;;;
        """;

    [Theory]
    [InlineData("Sparkasse", Sparkasse, true, true)]
    [InlineData("DKB", Dkb, true, true)]
    [InlineData("Commerzbank", Commerzbank, false, false)]
    [InlineData("Commerzbank before", CommerzbankOld, false, false)]
    [InlineData("Deutsche Bank, Postbank", DeutscheBank, true, true)]
    [InlineData("Postbank before", PostbankOld, true, false)]
    [InlineData("ING", Ing, true, false)]
    [InlineData("Volksbank", Volksbank, true, true)]
    public void The_export_of_a_bank_names_the_other_side_and_never_the_account_itself(string bank, string text, bool names, bool ibans)
    {
        var file = Read(text, Own);
        Assert.True(file.Problems.Count == 0, bank + ": " + string.Join(", ", file.Problems));
        Assert.Equal([238m, -59.95m], file.Lines.Select(l => l.Amount));
        Assert.Equal([new DateOnly(2026, 10, 15), new DateOnly(2026, 10, 14)], file.Lines.Select(l => l.BookingDate));
        Assert.All(file.Lines, l => Assert.Equal(l.BookingDate, l.ValueDate));
        Assert.Equal(names ? ["Studio Nord GmbH", "Funknetz Musterland GmbH"] : [null, null], file.Lines.Select(l => l.CounterpartyName));
        Assert.Equal(ibans ? [Customer, Supplier] : [null, null], file.Lines.Select(l => l.CounterpartyIban));
        Assert.Contains("Rechnung RE-2026-0004", file.Lines[0].Purpose, StringComparison.Ordinal);
        Assert.All(file.Lines, l => Assert.DoesNotContain("NOTPROVIDED", l.Purpose, StringComparison.Ordinal));
        Assert.Null(file.Lines[0].Reference);
        Assert.All(file.Lines, l => Assert.Equal("EUR", l.Currency));
    }

    [Fact]
    public void The_account_itself_is_no_counterparty_whatever_column_a_person_chose()
    {
        var file = StatementFile.Read(Encoding.UTF8.GetBytes(Commerzbank), new CsvMapping { BookingDate = 0, Amount = 4, Iban = 6, Purpose = [3] });
        Assert.All(file.Lines, l => Assert.Null(l.CounterpartyIban));
        var plain = $"Buchungstag;Betrag;IBAN\n15.10.2026;1,00;{Own}\n15.10.2026;1,00;{Customer}\n";
        Assert.Equal([null, Customer], Read(plain, Own).Lines.Select(l => l.CounterpartyIban));
    }

    // ------------------------------------------------------------------------------------------------ what cannot be read

    [Fact]
    public void A_value_date_that_is_none_is_missing_and_30_February_is_the_end_of_the_month()
    {
        var file = Read("Buchungstag;Wertstellung;Betrag\n02.03.2026;abc;1,00\n02.03.2026;30.02.2026;2,00\n02.03.2026;2026-02-31;3,00\n02.03.2026;;4,00\n02.03.2026;32.01.2026;5,00\n");
        Assert.Empty(file.Problems);
        Assert.Equal([null, new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28), null, null], file.Lines.Select(l => l.ValueDate));
    }

    [Fact]
    public void A_row_that_cannot_be_read_is_named_with_the_line_of_the_file()
    {
        var file = Read("Konto;Test\n\nBuchungstag;Name;Verwendungszweck;Betrag\n01.10.2026;A;\"zwei\nZeilen\";1,00\n;B;ohne Tag;2,00\n03.10.2026;C;ohne Betrag;\n04.10.2026;D\n05.10.2026;E;gut;1,005\n");
        Assert.Equal(1m, Assert.Single(file.Lines).Amount);
        Assert.Equal(
            [(StatementProblem.BadDate, "6", ""), (StatementProblem.BadAmount, "7", ""), (StatementProblem.BadAmount, "8", ""), (StatementProblem.BadAmount, "9", "1.005")],
            Problems(file));
        Assert.Equal((StatementProblem.BadAmount, "2", ""), Assert.Single(Problems(Read("Buchungstag;Name;Soll;Haben\n01.10.2026;A;;\n02.10.2026;B;;3,00\n"))));
    }

    [Fact]
    public void A_remark_is_no_booking_and_a_row_with_an_amount_is_named()
    {
        var file = Read("Buchungstag;Name;Betrag\n01.10.2026;A;1,00\nEnde der Liste\n;Hinweis;\n;B;2,00\n");
        Assert.Equal(1m, Assert.Single(file.Lines).Amount);
        Assert.Equal((StatementProblem.BadDate, "5", ""), Assert.Single(Problems(file)));
    }

    [Fact]
    public void An_MT940_booking_on_30_February_stays_and_an_unreadable_one_is_named_with_its_line()
    {
        var file = Read($":20:A\n:25:{Own}\n:60F:C260227EUR0,00\n:61:2602300302C10,00NTRFNONREF\n:86:Zins\n:61:2602310231D5,00NTRFNONREF\n:86:Miete\n:61:2613010101C1,00NTRF\n:86:zweite\nZeile\n:61:260301C1.00NTRF\n:62F:C260302EUR5,00\n");
        Assert.Equal([(10m, new DateOnly(2026, 3, 2), new DateOnly(2026, 2, 28)), (-5m, new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28))], file.Lines.Select(l => (l.Amount, l.BookingDate, l.ValueDate!.Value)));
        Assert.Equal([(StatementProblem.BadDate, "8", "261301"), (StatementProblem.BadAmount, "11", "260301C1.00NTRF")], Problems(file));
    }

    [Fact]
    public void A_booked_entry_of_CAMT_without_a_day_or_an_amount_is_named_with_its_line()
    {
        static string Entry(string day, string amount) => $"<Ntry><Amt Ccy=\"EUR\">{amount}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts>BOOK</Sts>{day}</Ntry>\n";
        var file = Read("<Document xmlns=\"camt.053\"><BkToCstmrStmt><Stmt>\n" + Entry("<BookgDt><Dt>2026-10-15</Dt></BookgDt><ValDt><Dt>2026-02-30</Dt></ValDt>", "1.00") + Entry("<BookgDt><Dt>morgen</Dt></BookgDt>", "2.00")
            + Entry("<BookgDt><Dt>2026-10-15</Dt></BookgDt>", "drei") + Entry("", "4.00") + "</Stmt></BkToCstmrStmt></Document>");
        Assert.Equal(new DateOnly(2026, 2, 28), Assert.Single(file.Lines).ValueDate);
        Assert.Equal([(StatementProblem.BadDate, "3", "morgen"), (StatementProblem.BadAmount, "4", "drei"), (StatementProblem.BadDate, "5", "")], Problems(file));
    }

    [Theory]
    [InlineData("166?00GUTSCHR. UEBERWEISUNG?20EREF+NOTPROVIDED?21SVWZ+Rechnung RE-2026-0004 Danke?32Studio Nord GmbH", "Rechnung RE-2026-0004 Danke", null)]
    [InlineData("166?00GUTSCHRIFT?20EREF+ABC?21KREF+NONREF?22SVWZ+Rechnung RE-2026-?230004?32Studio Nord GmbH", "Rechnung RE-2026-0004", "ABC")]
    [InlineData("166?20EREF+TK-554210?21MREF+M-ABC?22CRED+DE00ZZZ?23SVWZ+Zwei?24teilig?60er Text", "Zweiteiliger Text", "TK-554210")]
    [InlineData("EREF+NOTPROVIDED\nSVWZ+Rechnung RE-2026-\n0004", "Rechnung RE-2026-0004", null)]
    public void The_purpose_of_MT940_stays_whatever_stands_before_it(string field, string purpose, string? endToEnd)
    {
        var line = Assert.Single(Read($":20:A\n:25:{Own}\n:61:2610151015C238,00NTRFNONREF\n:86:{field}\n:62F:C261015EUR238,00\n", Own).Lines);
        Assert.Equal((purpose, endToEnd), (line.Purpose, line.EndToEndId));
    }

    [Fact]
    public void Two_payments_of_MT940_that_differ_only_in_the_purpose_are_told_apart()
    {
        static string Payment(string number) => $":61:2610151015C238,00NTRFNONREF\n:86:166?20EREF+NOTPROVIDED?21SVWZ+Rechnung {number}?32Studio Nord GmbH\n";
        var lines = Read($":20:A\n:25:{Own}\n" + Payment("RE-2026-0004") + Payment("RE-2026-0005"), Own).Lines;
        Assert.Equal(2, lines.Select(l => l.Fingerprint()).Distinct().Count());
    }

    [Fact]
    public void The_parts_of_a_batch_know_its_total()
    {
        static string Tx(string amount) => $"<TxDtls><Amt Ccy=\"EUR\">{amount}</Amt></TxDtls>";
        static string Entry(string amount, string parts) =>
            $"<Ntry><Amt Ccy=\"EUR\">{amount}</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2026-10-15</Dt></BookgDt><NtryDtls>{parts}</NtryDtls></Ntry>";
        var lines = Read("<Document xmlns=\"camt.053\"><BkToCstmrStmt><Stmt>" + Entry("300.00", Tx("100.00") + Tx("120.00") + Tx("80.00")) + Entry("50.00", Tx("50.00")) + "</Stmt></BkToCstmrStmt></Document>").Lines;
        Assert.Equal([(-100m, -300m), (-120m, -300m), (-80m, -300m), (-50m, null)], lines.Select(l => (l.Amount, l.BatchTotal)));
        Assert.Equal(lines[0].Fingerprint(), (lines[0] with { BatchTotal = null }).Fingerprint());
    }

    // ------------------------------------------------------------------------------------------------ whose bookings

    [Theory]
    [InlineData("DE16370400440532013053")]
    [InlineData("NL02INGB0123456055")]
    [InlineData(Own)]
    public void The_currency_behind_an_IBAN_is_no_part_of_it(string iban)
    {
        // with "EUR" behind them the first two are valid too
        var file = Read(Swift((iban + "EUR", "1,00")), iban);
        Assert.Equal((iban, false), (file.Info.Iban, file.Info.IsOther));
        Assert.Equal(iban, Read(Swift((iban + "EUR", "1,00"))).Info.Iban);
        Assert.True(Read(Swift((iban + "EUR", "1,00")), Customer).Info.IsOther);
    }

    private static string Swift(params (string Id, string Amount)[] statements) =>
        string.Concat(statements.Select(s => $":20:A\n:25:{s.Id}\n:61:2610151015C{s.Amount}NTRF\n:62F:C261015EUR{s.Amount}\n-\n"));

    [Fact]
    public void Statements_with_bank_code_and_number_are_told_apart()
    {
        // the account asked for, written as bank code and number, among another one
        var mine = Read(Swift(("37040044/532013000EUR", "1,00"), ("37040044/999999", "2,00")), Own);
        Assert.Equal((1m, Own, false, false), (Assert.Single(mine.Lines).Amount, mine.Info.Iban, mine.Info.HasSeveral, mine.Info.IsOther));

        // none of them can be the one: nothing is mixed
        Assert.True(Read(Swift(("37040044/111111", "1,00"), ("37040044/999999", "2,00")), Own).Info.HasSeveral);
        Assert.True(Read(Swift(("37040044/111111", "1,00"), ("37040044/999999", "2,00"))).Info.HasSeveral);

        // one account, clearly another one; one nobody can compare is read
        Assert.True(Read(Swift(("37040044/999999", "2,00")), Own).Info.IsOther);
        Assert.True(Read(Swift(("50010517/0532013000", "2,00")), Own).Info.IsOther);
        var unknown = Read(Swift(("KUNDE77", "2,00")), Own).Info;
        Assert.False(unknown.IsOther || unknown.HasSeveral);

        // a message without an account goes on with the one before it
        var next = Read(Swift(("37040044/532013000", "1,00")) + ":20:B\n:61:2610151015C3,00NTRF\n-\n" + Swift(("37040044/999999", "2,00")), Own);
        Assert.Equal([1m, 3m], next.Lines.Select(l => l.Amount));

        static string Stmt(string id, string amount) => $"<Stmt><Acct><Id><Othr><Id>{id}</Id></Othr></Id></Acct><Ntry><Amt Ccy=\"EUR\">{amount}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2026-10-15</Dt></BookgDt></Ntry></Stmt>";
        var camt = "<Document xmlns=\"camt.053\"><BkToCstmrStmt>" + Stmt("370400440532013000", "1.00") + Stmt("370400440000999999", "2.00") + "</BkToCstmrStmt></Document>";
        Assert.Equal(1m, Assert.Single(Read(camt, Own).Lines).Amount);
        Assert.True(Read(camt, Customer).Info.HasSeveral);
    }

    [Fact]
    public void A_table_with_several_accounts_gives_the_rows_of_the_one_asked_for()
    {
        var text = $"Auftragskonto;Buchungstag;Name;Betrag\n{Own};15.10.2026;A;1,00\n{Customer};15.10.2026;B;2,00\n;15.10.2026;C;3,00\n";
        var file = Read(text, Own);
        Assert.Equal(1m, Assert.Single(file.Lines).Amount);
        Assert.Equal((StatementProblem.NoAccount, "4", ""), Assert.Single(Problems(file)));
        Assert.Equal(3, file.Table!.Rows.Count);
        Assert.True(Read(text, Supplier).Info.HasSeveral);
        Assert.True(Read(text).Info.HasSeveral);
        Assert.True(Read($"Auftragskonto;Buchungstag;Name;Betrag\n{Customer};15.10.2026;B;2,00\n", Own).Info.IsOther);
    }

    [Theory]
    [InlineData("DKB", Dkb)]
    [InlineData("Postbank before", PostbankOld)]
    [InlineData("ING", Ing)]
    public void The_account_above_the_table_is_the_account_of_the_file(string bank, string text)
    {
        var mine = Read(text, Own).Info;
        Assert.True(mine is { Iban: Own, IsOther: false, HasSeveral: false }, bank);
        Assert.Equal(Own, Read(text).Info.Iban);
        Assert.True(Read(text, Supplier).Info is { Iban: Own, IsOther: true }, bank);
    }

    [Theory]
    [InlineData($"\"Kontonummer:\";\"{Own} / Girokonto\"", Own)]
    [InlineData("IBAN: DE89 3704 0044 0532 0130 00;", Own)]
    [InlineData($"{Own};{Customer}", null)]
    [InlineData("Kunde;DE00 0000", null)]
    public void An_account_above_the_table_counts_only_when_it_is_the_only_one(string above, string? iban) =>
        Assert.Equal(iban, Read(above + "\n\nBuchungstag;Name;Betrag\n15.10.2026;A;1,00\n").Info.Iban);

    [Theory]
    [InlineData("Kontostand;17.10.2026;;1.234,56;EUR")]
    [InlineData("Neuer Saldo vom 17.10.2026:;;;1.234,56;EUR")]
    [InlineData(";;Endsaldo;1.234,56;EUR")]
    public void A_line_with_the_balance_is_neither_a_booking_nor_a_problem(string balance)
    {
        var file = Read("Buchungstag;Wertstellung;Name;Betrag;Währung\n15.10.2026;15.10.2026;Saldo GmbH;1,00;EUR\n" + balance + "\n");
        Assert.Empty(file.Problems);
        Assert.Equal(1m, Assert.Single(file.Lines).Amount);

        // beside a column with the own account it is no second account either
        file = Read($"Auftragskonto;Buchungstag;Name;Betrag;Währung\n{Own};15.10.2026;A;1,00;EUR\n" + balance + "\n");
        Assert.True(file is { Problems.Count: 0, Lines.Count: 1, Info.HasSeveral: false });
    }

    // ------------------------------------------------------------------------------------------------ the keys against reading twice

    [Fact]
    public void Two_payments_under_one_reference_keep_their_keys_whatever_else_the_file_holds()
    {
        var a = new StatementLine(new DateOnly(2026, 10, 1), null, 50m, "EUR", "Anna", null, "Kurs", "SAMMLER");
        var b = a with { CounterpartyName = "Bernd" };
        Assert.Equal(StatementDedup.Keys([a])[0], StatementDedup.Keys([b, a])[1]);
        Assert.NotEqual(StatementDedup.Keys([a])[0], StatementDedup.Keys([b, a])[0]);
        foreach (var none in new[] { "NOTPROVIDED", "nonref", "NICHT ANGEGEBEN", "N/A", " - ", "" })
        {
            Assert.Equal(StatementDedup.Keys([a with { Reference = null }]), StatementDedup.Keys([a with { Reference = none }]));
        }

        Assert.Null(Assert.Single(Read("Buchungstag;Betrag;Kundenreferenz\n01.10.2026;1,00;NICHT ANGEGEBEN\n").Lines).Reference);
    }
}
