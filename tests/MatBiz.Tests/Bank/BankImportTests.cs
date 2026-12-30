using System.Text;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Files;
using MatBiz.Kernel.Files;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Bank.BankFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Bank;

/// <summary>Reading statement files: what is there already is counted and never stored twice, and a file of a stranger does no harm.</summary>
[Collection(BankCollection.Name)]
public sealed class BankImportTests(BankFactory app)
{
    private static byte[] Statement => Csv(
        (Today.AddDays(-3), "Hotel Hafenblick KG", CustomerIban, "Anzahlung", 1500m),
        (Today.AddDays(-2), "Stadtwerke", null, "Abschlag Juni", -87.45m),

        // two bookings that look the same are two
        (Today.AddDays(-2), "Kiosk", null, "Kartenzahlung", -3.50m),
        (Today.AddDays(-2), "Kiosk", null, "Kartenzahlung", -3.50m));

    [DatabaseFact]
    public async Task The_same_file_twice_adds_nothing_and_counts_duplicates()
    {
        var (admin, account) = await app.BankAsync();
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Statement, "juni.csv"));
        Assert.Equal((true, 4, 4, 0, BankStatementFormat.Csv), (preview.CanImport, preview.Total, preview.Added, preview.Duplicates, preview.Format));
        Assert.Equal(0, await app.CountAsync(admin, "bank.\"BankTransaction\""));

        var first = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, new StatementImportInput(preview.Token)));
        Assert.Equal((4, 4, 0), (first.Total, first.Added, first.Duplicates));
        var again = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Statement, "juni.csv"));
        Assert.Equal((0, 4), (again.Added, again.Duplicates));
        Assert.All(again.Lines, l => Assert.True(l.IsDuplicate));
        var second = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Statement, "juni.csv"));
        Assert.Equal((4, 0, 4), (second.Total, second.Added, second.Duplicates));
        Assert.Equal(4, await app.CountAsync(admin, "bank.\"BankTransaction\""));

        // a longer file that has the same days in it brings only what is new
        var longer = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, [.. Statement, .. Encoding.UTF8.GetBytes($"{Today:dd.MM.yyyy};Kiosk;;Kartenzahlung;-3,50;EUR\r\n")], "lang.csv"));
        Assert.Equal((5, 1, 4), (longer.Total, longer.Added, longer.Duplicates));

        // the files are kept as they came and the account says when
        var imports = await app.ImportsAsync(admin, i => i.ImportsAsync(account.Id));
        Assert.Equal([1, 0, 4], imports.Select(i => i.Added));
        await using var stored = (await app.ImportsAsync(admin, i => i.OpenFileAsync(first.Id)))!.Content;
        using var copy = new MemoryStream();
        await stored.CopyToAsync(copy);
        Assert.Equal(Statement, copy.ToArray());
        Assert.Equal(3, (await app.BankEventsAsync(admin)).Count(e => e.Type == BankEvents.StatementImported));
    }

    [DatabaseFact]
    public async Task The_same_file_at_the_same_moment_is_read_once()
    {
        var (admin, account) = await app.BankAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Statement, "juni.csv"))));
        Assert.Equal([0, 0, 0, 0, 0, 4], results.Select(r => r.Added).Order());
        Assert.All(results, r => Assert.Equal(4, r.Added + r.Duplicates));
        Assert.Equal(4, await app.CountAsync(admin, "bank.\"BankTransaction\""));
        Assert.Equal(6, await app.CountAsync(admin, "bank.\"BankImport\""));
    }

    [DatabaseFact]
    public async Task The_balance_and_the_IBAN_come_from_the_file_and_an_older_one_turns_nothing_back()
    {
        var (admin, _) = await app.BankAsync();
        var account = await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Tagesgeld" }));
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(CustomerIban, -120.55m, (Today, "Kunde", null, "Eins", 10m, "A1")), "auszug.xml"));
        account = (await app.AccountsAsync(admin, a => a.FindAsync(account.Id)))!;
        Assert.Equal((CustomerIban, -120.55m, Today, 1), (account.Iban, account.Balance, account.BalanceDate, account.OpenCount));

        var older = Encoding.UTF8.GetString(Camt(CustomerIban, 999m, (Today.AddDays(-30), "Kunde", null, "Alt", 5m, "A0"))).Replace("<Dt>2026-06-15</Dt></Dt></Bal>", "<Dt>2026-05-16</Dt></Dt></Bal>", StringComparison.Ordinal);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Encoding.UTF8.GetBytes(older), "alt.xml"));
        account = (await app.AccountsAsync(admin, a => a.FindAsync(account.Id)))!;
        Assert.Equal((-120.55m, Today), (account.Balance, account.BalanceDate));

        // the file of another account goes into none
        Assert.Equal("wrong_account", await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(OwnIban, 1m, (Today, "X", null, "Y", 1m, "B1")), "fremd.xml"))));
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Camt(OwnIban, 1m, (Today, "X", null, "Y", 1m, "B1")), "fremd.xml"));
        Assert.False(preview.CanImport);
        Assert.Equal("wrong_account", preview.Problems[0].Code);
        Assert.Equal(2, await app.CountAsync(admin, "bank.\"BankTransaction\""));
    }

    [DatabaseFact]
    public async Task What_was_read_before_the_IBAN_was_known_is_known_after_it()
    {
        var (admin, _) = await app.BankAsync();
        var account = await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Tagesgeld" }));

        // two bookings that differ in nothing but the own IBAN beside one of them
        var fee = (Today, "Bank", (string?)null, "Entgelt", -2.50m);
        var interest = (Today, "Bank", (string?)CustomerIban, "Entgelt", -2.50m);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv(fee, interest), "juni.csv"));

        // the bank writes the account above the table now: it is no counterparty any more, and the bookings are the same
        byte[] Named(params (DateOnly, string, string?, string, decimal)[] lines) => [.. Encoding.UTF8.GetBytes($"Konto;{CustomerIban}\r\n\r\n"), .. Csv(lines)];
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Named(interest, fee), "juni.csv"));
        Assert.Equal((CustomerIban, 0, 2, 0), (preview.Iban, preview.Added, preview.Duplicates, preview.Similar));
        Assert.All(preview.Lines, l => Assert.True(l is { IsDuplicate: true, CounterpartyIban: null }));
        var again = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Named(interest, fee), "juni.csv"));
        Assert.Equal((0, 2), (again.Added, again.Duplicates));
        Assert.Equal(CustomerIban, (await app.AccountsAsync(admin, a => a.FindAsync(account.Id)))!.Iban);

        // a third one is a new booking, and the same file after it brings nothing
        Assert.Equal((1, 2), (await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Named(interest, fee, interest), "juli.csv"))) is var more ? (more.Added, more.Duplicates) : default);
        Assert.Equal(0, (await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Named(interest, fee, interest), "juli.csv"))).Added);
        Assert.Equal(3, await app.CountAsync(admin, "bank.\"BankTransaction\""));
    }

    [DatabaseFact]
    public async Task A_booking_beside_an_equal_one_with_the_own_IBAN_is_not_lost()
    {
        var (admin, account) = await app.BankAsync();
        var fee = (Today, "Bank", (string?)null, "Entgelt", -2.50m);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv(fee), "eins.csv"));
        var both = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "Bank", OwnIban, "Entgelt", -2.50m), fee), "zwei.csv"));
        Assert.Equal((1, 1), (both.Added, both.Duplicates));
        Assert.Equal(2, await app.CountAsync(admin, "bank.\"BankTransaction\""));
    }

    [DatabaseFact]
    public async Task The_columns_a_person_chose_are_known_the_next_time()
    {
        var (admin, account) = await app.BankAsync();
        var odd = Encoding.UTF8.GetBytes("Spalte A;Spalte B;Spalte C;Spalte D\r\n15.06.2026;Kunde;Danke;12\r\n");
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, odd, "seltsam.csv"));
        Assert.False(preview.CanImport);
        Assert.Contains(preview.Problems, p => p.Code == "missing_columns");
        Assert.Equal(4, preview.Headers.Count);

        var mapping = new CsvMappingDto { BookingDate = 0, Name = 1, Purpose = [2], Amount = 3 };
        var chosen = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, preview.Token, mapping));
        Assert.True(chosen.CanImport);
        Assert.Equal((Today, 12m, "Kunde", "Danke"), (chosen.Lines[0].BookingDate, chosen.Lines[0].Amount, chosen.Lines[0].CounterpartyName, chosen.Lines[0].Purpose));
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, new StatementImportInput(preview.Token, mapping)));
        var next = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, odd, "seltsam.csv"));
        Assert.Equal((true, 0, 1), (next.CanImport, next.Added, next.Duplicates));

        // other headers are read by what they say
        Assert.True((await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Statement, "juni.csv"))).CanImport);

        // columns the file does not have are a problem, no crash
        foreach (var wrong in new[] { new CsvMappingDto { BookingDate = 99, Amount = 3 }, new CsvMappingDto { BookingDate = -1, Amount = int.MaxValue }, new CsvMappingDto { BookingDate = 0, Amount = 3, Purpose = [-5, 700] } })
        {
            await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, odd, "seltsam.csv", wrong));
        }
    }

    [DatabaseFact]
    public async Task Another_kind_of_file_with_the_same_days_is_pointed_out_and_not_booked_by_itself()
    {
        var (admin, account) = await app.BankAsync();
        await app.SetAutoAsync(admin, false);
        var invoice = await app.InvoiceForAsync(admin, 238m);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "Kunde", null, "Zahlung " + invoice.Number, 238m)), "juni.csv"));
        await app.SetAutoAsync(admin, true);
        var camt = Camt(OwnIban, 1m, (Today, "Kunde", null, "Zahlung " + invoice.Number, 238m, "REF1"));
        Assert.Equal((1, 1), ((await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, camt, "juni.xml"))) is var p ? (p.Added, p.Similar) : default));
        Assert.Equal(0, (await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, camt, "juni.xml"))).Matched);
        Assert.Equal((238m, 0), await app.OpenAsync(admin, invoice.Id));
    }

    [DatabaseFact]
    public async Task What_no_statement_is_becomes_an_answer_and_a_file_of_a_stranger_does_no_harm()
    {
        var (admin, account) = await app.BankAsync();
        var entity = """<?xml version="1.0"?><!DOCTYPE d [<!ENTITY x SYSTEM "file:///c:/windows/win.ini">]><Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02"><BkToCstmrStmt>&x;</BkToCstmrStmt></Document>""";
        foreach (var (content, code) in new (byte[] Content, string Code)[]
                 {
                     (Encoding.UTF8.GetBytes(entity), "unreadable"),
                     (Encoding.UTF8.GetBytes("<Document><BkToCstmrStmt>"), "unreadable"),
                     (new byte[StatementLimitsPlus], "too_large"),
                     ([], "no_lines"),
                 })
        {
            var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, content, "x"));
            Assert.False(preview.CanImport);
            Assert.Contains(preview.Problems, p => p.Code == code && p.Text.Length > 5 && !p.Text.StartsWith("bank.", StringComparison.Ordinal));
            Assert.Equal(code, await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, content, "x"))));
        }

        // zero bytes are no text of a bank
        Assert.Equal("unreadable", await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "A\0B", null, "Zweck", 5m)), "x.csv"))));

        // other signs nobody should write, texts longer than the columns: read as far as it goes, and the database takes it
        var nasty = Csv((Today, "A\u0001B" + new string('x', 5000), "keine IBAN \u001b", "Zweck\u0002 " + new string('\u00e4', 9000), 5m));
        var taken = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, nasty, "..\\..\\e\0vil<script>.csv"));
        Assert.Equal(1, taken.Added);
        var line = Assert.Single(await app.MovementsAsync(admin));
        Assert.DoesNotContain((line.Purpose + line.CounterpartyName + line.CounterpartyIban + taken.FileName).ToCharArray(), char.IsControl);
        Assert.DoesNotContain("..", taken.FileName, StringComparison.Ordinal);

        // the token of a preview is a name and no path, and it belongs to its account
        foreach (var token in new[] { null, "", "../../x", "C:\\windows\\win.ini", new string('a', 32) })
        {
            Assert.Equal("file_gone", await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, new StatementImportInput(token)))));
        }

        var waiting = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Statement, "juni.csv"));
        var other = await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Zweites" }));
        Assert.Equal("file_gone", await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(other.Id, new StatementImportInput(waiting.Token)))));
        var (stranger, own) = await app.BankAsync();
        Assert.Equal("file_gone", await CodeAsync(() => app.ImportsAsync(stranger, i => i.ImportAsync(own.Id, new StatementImportInput(waiting.Token)))));
        Assert.Equal("not_found", await CodeAsync(() => app.ImportsAsync(stranger, i => i.ImportAsync(account.Id, Statement, "juni.csv"))));
    }

    [DatabaseFact]
    public async Task An_old_code_page_and_MT940_are_read_and_kept()
    {
        var (admin, account) = await app.BankAsync();
        var latin = Encoding.Latin1.GetBytes("Buchungstag;Name;Verwendungszweck;Betrag\r\n15.06.2026;M\u00fcller GmbH;L\u00f6tkolben;-12,00\r\n");
        var csv = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, latin, "alt.csv"));
        Assert.Equal("M\u00fcller GmbH", Assert.Single(await app.MovementsAsync(admin)).CounterpartyName);
        Assert.NotNull(csv.FileId);

        const string mt940 = ":20:STARTUMSE\r\n:25:37040044/0532013000\r\n:28C:00001/001\r\n:60F:C260614EUR100,00\r\n:61:2606150615C25,00NTRFNONREF\r\n:86:166?00GUTSCHRIFT?20Danke?32KUNDE EINS\r\n:62F:C260615EUR125,00\r\n-\r\n";
        var mt = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Encoding.ASCII.GetBytes(mt940), "auszug.sta"));
        Assert.Equal((BankStatementFormat.Mt940, 1, 125m), (mt.Source, mt.Added, (await app.AccountsAsync(admin, a => a.FindAsync(account.Id)))!.Balance));
        Assert.NotNull(mt.FileId);
    }

    [DatabaseFact]
    public async Task An_account_keeps_its_IBAN_and_currency_once_it_has_movements()
    {
        var (admin, account) = await app.BankAsync();
        Assert.Equal((OwnIban, "Hausbank", "EUR", true), (account.Iban, account.Name, account.Currency, account.IsActive));
        Assert.Equal("taken", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Doppelt", Iban = "DE89 3704 0044 0532 0130 00" }))));
        Assert.Equal("invalid_iban", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Falsch", Iban = "DE00370400440532013000" }))));
        Assert.Equal("required", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = " " }))));

        // the same new account at the same moment is one
        var id = Guid.CreateVersion7();
        var made = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Id = id, Name = "Neu" }, create: true))));
        Assert.All(made, m => Assert.Equal(id, m.Id));
        Assert.Equal(2, (await app.AccountsAsync(admin, a => a.ListAsync())).Count);

        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Statement, "juni.csv"));
        var input = new StatementAccountInput { Id = account.Id, Name = "Hausbank", Iban = OwnIban };
        Assert.Equal("iban_fixed", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(input with { Iban = CustomerIban }))));
        Assert.Equal("currency_fixed", await CodeAsync(() => app.AccountsAsync(admin, a => a.SaveAsync(input with { Currency = "CHF" }))));
        var off = await app.AccountsAsync(admin, a => a.DeactivateAsync(account.Id));
        Assert.False(off.IsActive);
        Assert.Equal("inactive", await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Statement, "juni.csv"))));
        Assert.Equal(4, (await app.MovementsAsync(admin)).Count);
    }

    private const int StatementLimitsPlus = Domain.Banking.StatementLimits.Bytes + 1;
}
