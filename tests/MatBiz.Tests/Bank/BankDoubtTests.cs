using System.Text;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Bank.BankFactory;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Bank;

/// <summary>When in doubt a person decides (E-06): what is not booked by itself, which files an account does not take, and payments that were taken back elsewhere.</summary>
[Collection(BankCollection.Name)]
public sealed class BankDoubtTests(BankFactory app)
{
    /// <summary>The name of the customer of <see cref="Invoicing.InvoicingFactory.CustomerAsync"/>.</summary>
    private const string Cafe = "Caf\u00e9 Elbblick";

    private const string ServiceIban = "DE75512108001245126199";

    [DatabaseFact]
    public async Task A_purpose_that_names_another_invoice_is_not_booked_by_itself()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var paid = await app.InvoiceForAsync(admin, 238m, contact);
        Assert.Equal(BankTransactionState.Matched, (await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + paid.Number, Cafe, day: Today.AddDays(-1))).State);

        // the invoice it names is paid, another one of the same customer has the same amount
        var open = await app.InvoiceForAsync(admin, 238m, contact, d => d with { DocumentDate = Today.AddDays(-5) });
        var twice = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + paid.Number, Cafe);
        Assert.Equal(BankTransactionState.Open, twice.State);
        var match = Assert.Single(await app.MatchAsync(admin, m => m.CandidatesAsync(twice.Id)));
        Assert.Equal(open.Id, match.DocumentId);
        Assert.Contains(match.Reasons, r => r is { Code: "other_number", Text.Length: > 5 } && !r.Text.StartsWith("bank.", StringComparison.Ordinal));

        // without its letters it is the same number
        Assert.Equal(BankTransactionState.Open, (await app.MoveAsync(admin, account.Id, 238m, "Nr. " + paid.Number!.Split('-', 2)[1], Cafe, day: Today.AddDays(-3))).State);

        // a purpose without a number is as clear as before
        await app.MatchAsync(admin, m => m.IgnoreAsync(twice.Id, "Doppelt gezahlt"));
        Assert.Equal(BankTransactionState.Matched, (await app.MoveAsync(admin, account.Id, 238m, "Danke", Cafe, day: Today.AddDays(-2))).State);
    }

    [DatabaseFact]
    public async Task One_invoice_paid_twice_in_one_file_leaves_the_second_payment_open()
    {
        var (admin, account) = await app.BankAsync();
        var contact = await app.CustomerAsync(admin);
        var first = await app.InvoiceForAsync(admin, 238m, contact);
        var second = await app.InvoiceForAsync(admin, 238m, contact);
        var done = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, Cafe, null, "Rechnung " + first.Number, 238m), (Today, Cafe, null, "Rechnung " + first.Number + " nochmal", 238m)), "juni.csv"));
        Assert.Equal((2, 1), (done.Added, done.Matched));
        Assert.Equal((0m, 1), await app.OpenAsync(admin, first.Id));
        Assert.Equal((238m, 0), await app.OpenAsync(admin, second.Id));
    }

    [DatabaseFact]
    public async Task An_account_many_pay_from_books_nothing_and_that_of_one_contact_does()
    {
        var (admin, account) = await app.BankAsync();
        var one = await app.CustomerAsync(admin);
        var two = await app.CustomerAsync(admin);

        // assigned by hand once: the next money from there may be anybody's
        await AssignAsync(one, 100m);
        var wrong = await app.InvoiceForAsync(admin, 321m, one);
        var next = await app.MoveAsync(admin, account.Id, 321m, "Danke", "Bezahldienst", ServiceIban);
        Assert.Equal(BankTransactionState.Open, next.State);
        Assert.Contains((await app.MatchAsync(admin, m => m.CandidatesAsync(next.Id)))[0].Reasons, r => r.Code == "partner_iban");
        Assert.Equal((321m, 0), await app.OpenAsync(admin, wrong.Id));

        // after a second customer it says nothing at all
        await AssignAsync(two, 120m);
        Assert.DoesNotContain((await app.MatchAsync(admin, m => m.CandidatesAsync(next.Id))).SelectMany(m => m.Reasons), r => r.Code == "partner_iban");
        Assert.Equal(0, (await app.MatchAsync(admin, m => m.AutoMatchAsync())).Matched);

        // the account a contact has is no guess
        var own = await app.CustomerAsync(admin, c => c with { Name = "Studio Nord GmbH", Iban = CustomerIban });
        var invoice = await app.InvoiceForAsync(admin, 476m, own);
        Assert.Equal(BankTransactionState.Matched, (await app.MoveAsync(admin, account.Id, 476m, "Danke", "Privatkonto", CustomerIban)).State);
        Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));

        async Task AssignAsync(Guid contact, decimal amount)
        {
            var invoice = await app.InvoiceForAsync(admin, amount, contact);
            var movement = await app.MoveAsync(admin, account.Id, amount, "Danke", "Bezahldienst", ServiceIban);
            Assert.Equal(BankTransactionState.Open, movement.State);
            await app.MatchAsync(admin, async m => await m.AssignAsync(movement.Id, [await app.PartAsync(admin, invoice, amount)]));
        }
    }

    [DatabaseFact]
    public async Task The_same_booking_in_another_export_of_the_bank_waits_and_a_second_payment_does_not()
    {
        var (admin, account) = await app.BankAsync();
        var invoice = await app.InvoiceForAsync(admin, 238m);
        await app.SetAutoAsync(admin, false);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "Kundin", null, "Rechnung " + invoice.Number, 238m)), "kurz.csv"));
        await app.SetAutoAsync(admin, true);

        // the same kind of file, only the purpose is written differently
        var longer = Csv((Today, "Kundin", null, "SEPA Rechnung " + invoice.Number + " vielen Dank", 238m));
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, longer, "lang.csv"));
        Assert.Equal((1, 0, 1), (preview.Added, preview.Duplicates, preview.Similar));
        Assert.Equal((1, 0), await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, longer, "lang.csv")) is var done ? (done.Added, done.Matched) : default);
        var movements = await app.MovementsAsync(admin);
        Assert.Equal([false, true], movements.Select(t => t.MaybeDuplicate));
        using (var client = app.ClientAs(admin))
        {
            Assert.Contains("data-maybe-duplicate", await client.AssertPageAsync("/bank/Transaction?id=" + movements[1].Id), StringComparison.Ordinal);
            Assert.DoesNotContain("data-maybe-duplicate", await client.AssertPageAsync("/bank/Transaction?id=" + movements[0].Id), StringComparison.Ordinal);
        }

        // only the first of the two is booked by itself, whoever starts it
        Assert.Equal(1, (await app.MatchAsync(admin, m => m.AutoMatchAsync())).Matched);
        Assert.Equal((0m, 1), await app.OpenAsync(admin, invoice.Id));

        // a file that has the known booking too says that the other one is a payment of its own
        var other = await app.InvoiceForAsync(admin, 119m);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "Kunde", null, "Anzahlung", 119m)), "eins.csv"));
        var both = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Csv((Today, "Kunde", null, "Anzahlung", 119m), (Today, "Kunde", null, "Rechnung " + other.Number, 119m)), "beide.csv"));
        Assert.Equal((1, 1, 1), (both.Added, both.Duplicates, both.Matched));
    }

    [DatabaseFact]
    public Task A_batch_read_in_one_sum_and_then_in_its_parts_is_pointed_out() => BatchAsync(sumFirst: true);

    [DatabaseFact]
    public Task A_batch_read_in_its_parts_and_then_in_one_sum_is_pointed_out() => BatchAsync(sumFirst: false);

    private async Task BatchAsync(bool sumFirst)
    {
        var (admin, account) = await app.BankAsync();
        await app.IncomingAsync(admin, new SupplierPaper { Number = "HV-2026-0815", Iban = ServiceIban });
        static string Tx(string name, string amount) => $"<TxDtls><Amt Ccy=\"EUR\">{amount}</Amt><RltdPties><Cdtr><Nm>{name}</Nm></Cdtr></RltdPties></TxDtls>";
        var parts = Encoding.UTF8.GetBytes(
            $"<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:camt.053.001.08\"><BkToCstmrStmt><Stmt><Acct><Id><IBAN>{OwnIban}</IBAN></Id></Acct><Ntry><Amt Ccy=\"EUR\">438.00</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts>"
            + $"<BookgDt><Dt>{Today:yyyy-MM-dd}</Dt></BookgDt><NtryDtls>{Tx("HiFi-Versand", "238.00")}{Tx("Funknetz", "120.00")}{Tx("Stadtwerke", "80.00")}</NtryDtls></Ntry></Stmt></BkToCstmrStmt></Document>");
        var sum = Csv((Today, "Sammler", null, "Sammelbuchung 3 Posten", -438m));

        // nothing is booked by itself at first: the second file must hold back what would be clear
        await app.SetAutoAsync(admin, false);
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, sumFirst ? sum : parts, "eins"));
        await app.SetAutoAsync(admin, true);
        var (second, fresh) = sumFirst ? (parts, 3) : (sum, 1);
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, second, "zwei"));
        Assert.Equal((fresh, 0, fresh), (preview.Added, preview.Duplicates, preview.Similar));
        var done = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, second, "zwei"));
        Assert.Equal((fresh, 0), (done.Added, done.Matched));
        var movements = await app.MovementsAsync(admin);
        Assert.Equal(4, movements.Count);
        Assert.All(movements, t => Assert.Equal(sumFirst ? t.Amount != -438m : t.Amount == -438m, t.MaybeDuplicate));

        // the same files again bring nothing
        foreach (var file in new[] { parts, sum })
        {
            var again = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, file, "noch einmal"));
            Assert.Equal((0, again.Total, 0), (again.Added, again.Duplicates, again.Similar));
        }
    }

    [DatabaseFact]
    public async Task An_account_gets_its_IBAN_without_the_currency_behind_it()
    {
        var (admin, _) = await app.BankAsync();
        const string iban = "DE16370400440532013053";
        var bare = await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Tagesgeld" }));
        static byte[] Swift(int day) => Encoding.ASCII.GetBytes($":20:A\r\n:25:{iban}EUR\r\n:61:2606{day}06{day}C25,00NTRF\r\n:62F:C2606{day}EUR125,00\r\n-\r\n");
        await app.ImportsAsync(admin, i => i.ImportAsync(bare.Id, Swift(12), "eins.sta"));
        Assert.Equal(iban, (await app.AccountsAsync(admin, a => a.FindAsync(bare.Id)))!.Iban);
        Assert.Equal(1, (await app.ImportsAsync(admin, i => i.ImportAsync(bare.Id, Swift(15), "zwei.sta"))).Added);
        Assert.Equal(1, (await app.ImportsAsync(admin, i => i.ImportAsync(bare.Id, Camt(iban, 1m, (Today, "A", null, "B", 3m, "C1")), "drei.xml"))).Added);
    }

    [DatabaseFact]
    public async Task Two_payments_under_one_reference_are_two_movements()
    {
        var (admin, account) = await app.BankAsync();
        var a = (Today, "Anna", (string?)null, "Kurs", 50m, "SAMMLER");
        var b = (Today, "Bernd", (string?)null, "Kurs", 50m, "SAMMLER");
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(OwnIban, 1m, a), "eins.xml"));
        var second = await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Camt(OwnIban, 1m, b, a), "zwei.xml"));
        Assert.Equal((1, 1), (second.Added, second.Duplicates));
        Assert.Equal(["Anna", "Bernd"], (await app.MovementsAsync(admin)).Select(t => t.CounterpartyName!).Order(StringComparer.Ordinal));
    }

    [DatabaseFact]
    public async Task The_account_of_the_company_is_nobody_else()
    {
        var (admin, account) = await app.BankAsync();
        var csv = $"Buchungstag;Buchungstext;Betrag;W\u00e4hrung;IBAN Kontoinhaber\r\n15.06.2026;Studio Nord;238,00;EUR;{OwnIban}\r\n";
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Encoding.UTF8.GetBytes(csv), "commerzbank.csv"));
        Assert.Null(Assert.Single(await app.MovementsAsync(admin)).CounterpartyIban);

        // money between two accounts of the company: a contact that has one of them by mistake is not the payer
        await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Tagesgeld", Iban = CustomerIban }));
        var contact = await app.CustomerAsync(admin, c => c with { Name = "Studio Nord GmbH", Iban = CustomerIban });
        await app.InvoiceForAsync(admin, 476m, contact);
        var transfer = await app.MoveAsync(admin, account.Id, 476m, "Umbuchung", "Klangwerk", CustomerIban);
        Assert.Equal(BankTransactionState.Open, transfer.State);
        Assert.DoesNotContain((await app.MatchAsync(admin, m => m.CandidatesAsync(transfer.Id))).SelectMany(m => m.Reasons), r => r.Code == "partner_iban");
    }

    [DatabaseFact]
    public async Task A_file_of_another_account_or_of_several_is_not_taken()
    {
        var (admin, account) = await app.BankAsync();
        static byte[] Swift(params string[] accounts) => Encoding.ASCII.GetBytes(string.Concat(accounts.Select(a => $":20:A\r\n:25:{a}\r\n:61:2606150615C25,00NTRF\r\n:62F:C260615EUR125,00\r\n-\r\n")));
        await RefusedAsync(account.Id, Swift("37040044/999999"), "wrong_account");
        await RefusedAsync(account.Id, Swift("37040044/111111", "37040044/999999"), "several_accounts");

        // an account that has no IBAN yet cannot say no, another one of the company can
        var bare = await app.AccountsAsync(admin, a => a.SaveAsync(new StatementAccountInput { Name = "Tagesgeld" }));
        await RefusedAsync(bare.Id, Camt(OwnIban, 1m, (Today, "X", null, "Y", 1m, "B1")), "wrong_account");
        await RefusedAsync(bare.Id, Swift("37040044/532013000"), "wrong_account");
        await RefusedAsync(bare.Id, Encoding.UTF8.GetBytes($"Auftragskonto;Buchungstag;Name;Betrag\r\n{OwnIban};15.06.2026;A;1,00\r\n"), "wrong_account");
        Assert.Null((await app.AccountsAsync(admin, a => a.FindAsync(bare.Id)))!.Iban);

        // a table of all accounts gives this one its own rows
        var all = $"Auftragskonto;Buchungstag;Name;Betrag\r\n{OwnIban};15.06.2026;A;1,00\r\n{CustomerIban};15.06.2026;B;2,00\r\n";
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, Encoding.UTF8.GetBytes(all), "alle.csv"));
        Assert.Equal(1m, Assert.Single(await app.MovementsAsync(admin)).Amount);

        async Task RefusedAsync(Guid into, byte[] content, string code)
        {
            var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(into, content, "x"));
            Assert.Equal((false, code), (preview.CanImport, preview.Problems[0].Code));
            Assert.Equal(code, await CodeAsync(() => app.ImportsAsync(admin, i => i.ImportAsync(into, content, "x"))));
        }
    }

    [DatabaseFact]
    public async Task Two_columns_with_names_are_one_counterparty_and_columns_kept_before_are_read()
    {
        var (admin, account) = await app.BankAsync();
        static byte[] Dkb(int day) => Encoding.UTF8.GetBytes(
            "Buchungsdatum;Wertstellung;Status;Zahlungspflichtige*r;Zahlungsempf\u00e4nger*in;Verwendungszweck;Umsatztyp;IBAN;Betrag (\u20ac);Gl\u00e4ubiger-ID;Mandatsreferenz;Kundenreferenz\r\n"
            + $"{day}.06.26;{day}.06.26;Gebucht;Studio Nord GmbH;Klangwerk HiFi GmbH;Danke;Eingang;{CustomerIban};238;;;\r\n{day}.06.26;abc;Gebucht;Klangwerk HiFi GmbH;Funknetz Musterland GmbH;Beitrag;Ausgang;{ServiceIban};-59,95;;;\r\n");
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Dkb(12), "dkb.csv"));
        Assert.Equal((3, 4), (preview.Mapping!.Name, preview.Mapping.Payee));
        await app.ImportsAsync(admin, i => i.ImportAsync(account.Id, new StatementImportInput(preview.Token, preview.Mapping)));
        var movements = await app.MovementsAsync(admin);
        Assert.Equal(["Funknetz Musterland GmbH", "Studio Nord GmbH"], movements.Select(t => t.CounterpartyName));

        // a day that cannot be read is missing, never the first day of all
        Assert.Equal([null, new DateOnly(2026, 6, 12)], movements.Select(t => t.ValueDate));

        // columns kept without the second name
        await app.ExecuteAsync(admin, "bank.\"BankAccount\"", "\"CsvMapping\" = \"CsvMapping\" #- ARRAY['mapping','payee']");
        Assert.True((await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, Dkb(13), "dkb.csv"))).CanImport);
    }

    [DatabaseFact]
    public async Task What_cannot_be_read_is_named_with_its_line()
    {
        var (admin, account) = await app.BankAsync();
        var file = Encoding.UTF8.GetBytes("Buchungstag;Name;Betrag\r\n15.06.2026;A;1,00\r\n;B;2,00\r\n15.06.2026;C;\r\n");
        var preview = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, file, "x.csv"));
        Assert.Equal((true, 1), (preview.CanImport, preview.Added));
        Assert.Equal(["bad_date", "bad_amount"], preview.Problems.Select(p => p.Code));
        Assert.Contains("3", preview.Problems[0].Text, StringComparison.Ordinal);
        Assert.Contains("4", preview.Problems[1].Text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Files_that_wait_are_gone_after_an_hour()
    {
        var (admin, account) = await app.BankAsync();
        var file = Csv((Today, "A", null, "B", 1m));
        var old = await app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, file, "alt.csv"));
        var root = Path.Combine(app.DataDirectory, "tmp", "bank");
        foreach (var path in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(path, app.Clock.GetUtcNow().UtcDateTime.AddMinutes(-61));
        }

        // nobody reads a file again in the other company: the job alone removes what it left
        var (stranger, own) = await app.BankAsync();
        var fresh = await app.ImportsAsync(stranger, i => i.PreviewAsync(own.Id, file, "neu.csv"));
        await app.AsAsync(stranger, async sp =>
        {
            await sp.GetRequiredService<MatBiz.Bank.Business.StatementCleanup>().RunAsync(default);
            return true;
        });
        Assert.Equal(fresh.Token, Path.GetFileName(Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories))));
        Assert.Equal("file_gone", await CodeAsync(() => app.ImportsAsync(admin, i => i.PreviewAsync(account.Id, old.Token))));

        // a file taken over waits on until its hour is over: the form sent twice finds it and counts
        Assert.Equal(1, (await app.ImportsAsync(stranger, i => i.ImportAsync(own.Id, new StatementImportInput(fresh.Token)))).Added);
        Assert.Equal((0, 1), await app.ImportsAsync(stranger, i => i.ImportAsync(own.Id, new StatementImportInput(fresh.Token))) is var again ? (again.Added, again.Duplicates) : default);
    }

    // ------------------------------------------------------------------------------------------------ taken back elsewhere

    [DatabaseFact]
    public async Task A_supplier_payment_reversed_in_purchasing_opens_the_movement()
    {
        var (admin, account) = await app.BankAsync();
        var (invoice, movement) = await SupplierAsync(admin, account.Id);
        await ReverseAsync(admin, movement, BankItemKind.Incoming);
        await PaymentsFactory.DispatchAsync(app);
        var open = await app.AgreeAsync(admin, movement.Id);
        Assert.Equal((BankTransactionState.Open, 238m, true), (open.State, open.Rest, open.Allocations[0].TakenBack));
        Assert.Equal(238m, await app.PayableAsync(admin, invoice));
        Assert.Equal(1, (await app.BankEventsAsync(admin)).Count(e => e.Type == BankEvents.TransactionUnmatched));
    }

    [DatabaseFact]
    public async Task What_was_reversed_while_the_bank_was_off_is_made_up_for()
    {
        var (admin, account) = await app.BankAsync();
        var (_, supplier) = await SupplierAsync(admin, account.Id);
        var invoice = await app.InvoiceForAsync(admin, 238m);
        var customer = await app.MoveAsync(admin, account.Id, 238m, "Rechnung " + invoice.Number);
        var kept = await app.InvoiceForAsync(admin, 119m);
        var stays = await app.MoveAsync(admin, account.Id, 119m, "Rechnung " + kept.Number);
        Assert.Equal([BankTransactionState.Matched, BankTransactionState.Matched], [customer.State, stays.State]);

        await SwitchAsync(false);
        await ReverseAsync(admin, supplier, BankItemKind.Incoming);
        await ReverseAsync(admin, customer, BankItemKind.Invoice);
        await PaymentsFactory.DispatchAsync(app);
        await SwitchAsync(true);
        foreach (var movement in new[] { supplier, customer })
        {
            var open = await app.AgreeAsync(admin, movement.Id);
            Assert.Equal((BankTransactionState.Open, 238m, true), (open.State, open.Rest, open.Allocations[0].TakenBack));
        }

        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, stays.Id)).State);

        // what is open again can be assigned again
        await app.MatchAsync(admin, async m => await m.AssignAsync(customer.Id, [await app.PartAsync(admin, invoice, 238m)]));
        Assert.Equal(BankTransactionState.Matched, (await app.AgreeAsync(admin, customer.Id)).State);

        Task SwitchAsync(bool on) => app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Bank, on));
    }

    private async Task<(Guid Invoice, BankTransactionDto Movement)> SupplierAsync(BizActor admin, Guid account)
    {
        var invoice = await app.IncomingAsync(admin, new SupplierPaper { Number = "HV-2026-0815", Iban = ServiceIban });
        var movement = await app.MoveAsync(admin, account, -238m, "Rechnung HV-2026-0815", "HiFi-Versand", ServiceIban);
        Assert.Equal(BankTransactionState.Matched, movement.State);
        return (invoice.Id, movement);
    }

    private Task ReverseAsync(BizActor admin, BankTransactionDto movement, BankItemKind kind)
    {
        var (payment, reason) = (movement.Allocations[0].PaymentId!.Value, new ReverseInput("Verbucht"));
        return app.AsAsync(admin, async sp =>
        {
            if (kind == BankItemKind.Invoice)
            {
                await sp.GetRequiredService<PaymentService>().ReverseAsync(payment, reason, default);
            }
            else
            {
                await sp.GetRequiredService<PayablesService>().ReverseAsync(payment, reason);
            }

            return true;
        });
    }
}
