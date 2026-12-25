using System.Globalization;
using System.Text;
using MatBiz.Domain.Banking;

namespace MatBiz.Domain.Tests.Banking;

/// <summary>Files of strangers (E-06): whatever a file holds, it is read or refused with a problem, never with an exception; and what is read is right to the cent.</summary>
public sealed class HostileStatementTests
{
    private const string Own = "DE40123456780000123456";

    private static StatementFile Read(string text, string? account = null) => StatementFile.Read(Encoding.UTF8.GetBytes(text), account: account);

    private static string Camt(string body, string root = "urn:iso:std:iso:20022:tech:xsd:camt.053.001.08") =>
        $"<Document xmlns=\"{root}\"><BkToCstmrStmt>{body}</BkToCstmrStmt></Document>";

    private static string Entry(string amount, string more = "", string mark = "CRDT", string status = "<Cd>BOOK</Cd>") =>
        $"<Ntry><Amt Ccy=\"EUR\">{amount}</Amt><CdtDbtInd>{mark}</CdtDbtInd><Sts>{status}</Sts><BookgDt><Dt>2026-10-15</Dt></BookgDt>{more}</Ntry>";

    private static string Problem(StatementFile file) => StatementProblem.Split(Assert.Single(file.Problems)).Key;

    [Fact]
    public void A_document_type_no_xml_and_no_text_are_refused()
    {
        const string Laughs = "<?xml version=\"1.0\"?><!DOCTYPE Document [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;\">]><Document xmlns=\"camt.053\"><BkToCstmrStmt>&b;</BkToCstmrStmt></Document>";
        const string Outside = "<?xml version=\"1.0\"?><!DOCTYPE Document SYSTEM \"file:///etc/passwd\"><Document xmlns=\"camt.053\"/>";
        foreach (var text in new[] { Laughs, Outside, Camt("<Stmt>"), "<html><body>camt.053</body>", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>", "%PDF-1.7 trailer" })
        {
            var file = Read(text);
            Assert.Empty(file.Lines);
            Assert.Equal(StatementProblem.Unreadable, Problem(file));
        }

        Assert.Equal(StatementProblem.Unreadable, Problem(StatementFile.Read([0x50, 0x4B, 3, 4, 0, 0, 0, 0, 8, 0])));
        Assert.Equal(StatementProblem.MissingColumns, Problem(StatementFile.Read([])));
    }

    [Fact]
    public void Deep_wide_long_and_large_files_stop_at_their_limit()
    {
        Assert.Equal(StatementProblem.Unreadable, Problem(Read(Camt(string.Concat(Enumerable.Repeat("<a>", 5000)) + string.Concat(Enumerable.Repeat("</a>", 5000))))));
        Assert.Equal(StatementProblem.Unreadable, Problem(Read("Datum;Betrag;Name\n" + new string(';', 100_000))));
        Assert.Equal(StatementProblem.TooLarge, Problem(StatementFile.Read(new byte[StatementLimits.Bytes + 1])));

        var rows = new StringBuilder("Buchungstag;Betrag;Name\n");
        for (var i = 0; i < StatementLimits.Lines + 100; i++)
        {
            rows.Append("01.10.2026;1,00;A\n");
        }

        Assert.Equal(StatementProblem.TooManyLines, Problem(Read(rows.ToString())));
        var entries = string.Concat(Enumerable.Repeat(Entry("1.00"), StatementLimits.Lines + 1));
        Assert.Equal(StatementProblem.TooManyLines, Problem(Read(Camt("<Stmt>" + entries + "</Stmt>"))));
        Assert.Equal(StatementProblem.TooManyLines, Problem(Read(":20:A\n" + string.Concat(Enumerable.Repeat(":61:2610151015C1,00NTRF\n", StatementLimits.Lines + 1)))));
    }

    [Fact]
    public void Amounts_and_days_nobody_can_book_are_named_and_do_not_stop_the_others()
    {
        var file = Read("Buchungstag;Betrag;Name\n01.10.2026;1,005;A\n01.10.2026;99999999999999999999999999999999999;B\n31.02.2026;5,00;C\n01.10.2026;abc;D\n01.10.2026;0,00;E\n02.10.2026;12,34-;F\n02.10.2026;EUR 1.200,50;G\n");
        Assert.Equal([-12.34m, 1200.50m], file.Lines.Select(l => l.Amount));
        Assert.Equal(4, file.Problems.Count);
        Assert.Equal((StatementProblem.BadDate, "31.02.2026"), (StatementProblem.Split(file.Problems[1]).Key, StatementProblem.Split(file.Problems[1]).Arguments[1]));

        var debit = Read("Date,Name,Debit,Credit\n2026-10-01,A,oops,\n2026-10-02,B,,7.00\n");
        Assert.Equal(7m, Assert.Single(debit.Lines).Amount);
        Assert.Equal(StatementProblem.BadAmount, Problem(debit));

        var swift = Read(":20:X\n:25:12345678/123456\n:60F:C261001CHF0,\n:61:2610151015C99999999999999999999999999999999,00NTRF\n:61:269999C1,00NTRF\n:61:2610159999C5,00NTRFX//NONREF\n:86:Miete\n:62F:C261017CHF1,\n");
        var line = Assert.Single(swift.Lines);
        Assert.Equal((5m, "CHF", new DateOnly(2026, 10, 15), "Miete", null), (line.Amount, line.Currency, line.BookingDate, line.Purpose, line.Reference));
        Assert.Null(swift.Info.Iban);
    }

    [Fact]
    public void Texts_are_cleaned_and_cut_without_splitting_a_character()
    {
        var name = string.Concat(Enumerable.Repeat("\U0001F3A7", 200));
        var file = Read($"Buchungstag;Betrag;Name;Verwendungszweck\n01.10.2026;1,00;{name};\"a\u0001\u0007b\n\tc\"\n");
        var line = Assert.Single(file.Lines);
        Assert.Equal(StatementFile.NameLength, line.CounterpartyName!.Length);
        Assert.False(char.IsHighSurrogate(line.CounterpartyName[^1]));
        Assert.Equal("a b c", line.Purpose);
    }

    [Fact]
    public void Columns_somebody_made_up_are_no_reason_to_fall_over()
    {
        var content = Encoding.UTF8.GetBytes("Buchungstag;Betrag;Name\n01.10.2026;1,00;A\n");
        Assert.Empty(StatementFile.Read(content, new CsvMapping { BookingDate = -1, Amount = 1 }).Lines);
        Assert.Empty(StatementFile.Read(content, new CsvMapping { BookingDate = 0, Amount = int.MaxValue }).Lines);
        var line = Assert.Single(StatementFile.Read(content, new CsvMapping { BookingDate = 0, Amount = 1, Purpose = [.. Enumerable.Repeat(2, 5000), -5, int.MinValue] }).Lines);
        Assert.Equal("A", line.Purpose);
    }

    [Fact]
    public void The_encodings_of_the_banks_are_read()
    {
        const string Text = "Buchungstag;Betrag;Name\n01.10.2026;1,00;M\u00fcller\n";
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), new UnicodeEncoding(false, true), new UnicodeEncoding(true, true) })
        {
            Assert.Equal("M\u00fcller", Assert.Single(StatementFile.Read([.. encoding.GetPreamble(), .. encoding.GetBytes(Text)]).Lines).CounterpartyName);
        }

        Assert.Equal("M\u00fcller", Assert.Single(StatementFile.Read(Encoding.Latin1.GetBytes(Text)).Lines).CounterpartyName);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var xml = "<?xml version=\"1.0\" encoding=\"ISO-8859-15\"?>" + Camt("<Stmt>" + Entry("1.00", "<AddtlNtryInf>10 \u20ac M\u00fcller</AddtlNtryInf>") + "</Stmt>");
        Assert.Equal("10 \u20ac M\u00fcller", Assert.Single(StatementFile.Read(Encoding.GetEncoding(28605).GetBytes(xml)).Lines).Purpose);
    }

    [Fact]
    public void A_batch_is_split_only_when_its_parts_are_the_entry_to_the_cent()
    {
        static string Tx(string amount) => $"<TxDtls><Amt Ccy=\"EUR\">{amount}</Amt><RltdPties><Dbtr><Nm>P{amount}</Nm></Dbtr></RltdPties></TxDtls>";
        var whole = Read(Camt("<Stmt>" + Entry("30.00", "<AcctSvcrRef>B1</AcctSvcrRef><NtryDtls>" + Tx("10.00") + Tx("20.00") + "</NtryDtls>") + "</Stmt>"));
        Assert.Equal([10m, 20m], whole.Lines.Select(l => l.Amount));
        Assert.Equal(["B1/1", "B1/2"], whole.Lines.Select(l => l.Reference));
        var fee = Read(Camt("<Stmt>" + Entry("29.50", "<AcctSvcrRef>B1</AcctSvcrRef><AddtlNtryInf>Sammler</AddtlNtryInf><NtryDtls>" + Tx("10.00") + Tx("20.00") + "</NtryDtls>") + "</Stmt>"));
        var line = Assert.Single(fee.Lines);
        Assert.Equal((29.50m, null, "Sammler"), (line.Amount, line.CounterpartyName, line.Purpose));
    }

    [Fact]
    public void Open_entries_are_left_out_and_an_overdrawn_balance_is_below_zero()
    {
        const string Balance = "<Bal><Tp><CdOrPrtry><Cd>CLAV</Cd></CdOrPrtry></Tp><Amt Ccy=\"EUR\">5.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-10-17</Dt></Dt></Bal>"
            + "<Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy=\"EUR\">120.00</Amt><CdtDbtInd>DBIT</CdtDbtInd><Dt><DtTm>2026-10-17T23:30:00+02:00</DtTm></Dt></Bal>";
        var file = Read(Camt("<Stmt>" + Balance + Entry("1.00", status: "PDNG") + Entry("2.00", status: "<Cd>INFO</Cd>") + Entry("3.00", mark: "DBIT") + "</Stmt>"));
        Assert.Equal(-3m, Assert.Single(file.Lines).Amount);
        Assert.Equal((-120m, new DateOnly(2026, 10, 17)), (file.Info.Balance, file.Info.BalanceDate));
    }

    [Fact]
    public void A_file_with_two_accounts_gives_the_bookings_of_the_one_asked_for()
    {
        const string Other = "DE89370400440532013000";
        var xml = Camt($"<Stmt><Acct><Id><IBAN>{Own}</IBAN></Id></Acct>{Entry("1.00")}</Stmt><Stmt><Acct><Id><IBAN>{Other}</IBAN></Id></Acct>{Entry("2.00")}</Stmt>");
        var file = Read(xml, Other);
        Assert.Equal((2m, Other), (Assert.Single(file.Lines).Amount, file.Info.Iban));
        Assert.Equal([Own, Other], file.Info.Accounts);
        Assert.Equal(2, Read(xml).Lines.Count);

        var swift = $":20:A\n:25:{Other}EUR\n:61:2610151015C1,00NTRF\n:62F:C261015EUR1,00\n-\n:20:B\n:25:{Own}\n:61:2610151015C2,00NTRF\n:62F:C261016EUR9,00\n-\n";
        Assert.Equal((1m, 1m), (Assert.Single(Read(swift, Other).Lines).Amount, Read(swift, Other).Info.Balance));
        Assert.Equal((2, 9m), (Read(swift).Lines.Count, Read(swift).Info.Balance));
    }

    [Fact]
    public void Two_bookings_under_one_reference_of_the_bank_stay_two()
    {
        var one = new StatementLine(new DateOnly(2026, 10, 1), null, 10m, "EUR", "A", null, null, "SAMMLER");
        var keys = StatementDedup.Keys([one, one with { Amount = 11m }, one, one with { BookingDate = new DateOnly(2026, 10, 2) }, one with { Reference = new string('x', 5000) }]);
        Assert.Equal(5, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.InRange(k.Length, 10, 200));
    }

    [Fact]
    public void Random_bytes_and_broken_copies_of_real_files_never_throw()
    {
        var random = new Random(4711);
        var seeds = new[]
        {
            Camt($"<Stmt><Acct><Id><IBAN>{Own}</IBAN></Id></Acct>" + Entry("10.00", "<NtryDtls><TxDtls><RmtInf><Ustrd>RE-1</Ustrd></RmtInf></TxDtls></NtryDtls>") + "</Stmt>"),
            $":20:A\n:25:{Own}\n:60F:C261001EUR0,00\n:61:2610151015CR2856,00NTRFNONREF//1\n:86:166?00X?20SVWZ+Rechnung?31{Own}?32Nord\n:62F:C261017EUR1,05\n-",
            "\"Buchungstag\";\"Betrag\";\"Name\"\n\"01.10.2026\";\"1.234,56\";\"A \"\"B\"\"\"\n\"02.10.2026\";\"-5\";\"C\"\n",
        };
        for (var i = 0; i < 3000; i++)
        {
            var bytes = Encoding.UTF8.GetBytes(seeds[i % seeds.Length]);
            for (var n = random.Next(1, 8); n > 0; n--)
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            var file = StatementFile.Read(bytes[..random.Next(bytes.Length / 2, bytes.Length + 1)]);
            Assert.Equal(file.Lines.Count, StatementDedup.Keys(file.Lines).Distinct(StringComparer.Ordinal).Count());
            Assert.All(file.Lines, l => Assert.True(l.Amount != 0m && decimal.Round(l.Amount, 2) == l.Amount, l.Amount.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
