using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MatBiz.Bank.Business;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Purchasing.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Bank;

/// <summary>The app of the tests of the bank (E-06): the module with the real invoices, payments and supplier invoices. Every IBAN is invented.</summary>
public sealed class BankFactory : InvoicingFactory
{
    /// <summary>The API of the module.</summary>
    public const string BankApi = "/api/apps/v1/bank/";

    /// <summary>The account of the company.</summary>
    public const string OwnIban = "DE89370400440532013000";

    /// <summary>The account of a customer.</summary>
    public const string CustomerIban = "DE02120300000000202051";

    public BankFactory()
        : base(services =>
        {
            services.AddSingleton<PeriodProbe>();
            services.AddScoped<IPeriodLocks>(sp => new TestPeriodLocks(sp.GetRequiredService<PeriodProbe>(), sp.GetRequiredService<IBizHost>()));
        })
    {
    }

    /// <summary>The last closed day of a company.</summary>
    public ConcurrentDictionary<long, DateOnly> Locks => Services.GetRequiredService<PeriodProbe>().Until;

    /// <summary>A company with the bank on: its account is <see cref="OwnIban"/>.</summary>
    public async Task<(BizActor Admin, StatementAccountDto Account)> BankAsync()
    {
        var admin = TestActors.Admin(await CompanyAsync("Bank"));
        await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Bank, true));
        return (admin, Assert.Single(await AccountsAsync(admin, a => a.ListAsync())));
    }

    public Task<T> AccountsAsync<T>(BizActor actor, Func<BankAccountService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<BankAccountService>()));

    public Task<T> ImportsAsync<T>(BizActor actor, Func<StatementImportService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<StatementImportService>()));

    public Task<T> MatchAsync<T>(BizActor actor, Func<MatchingService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<MatchingService>()));

    /// <summary>Every movement of the company, the oldest first.</summary>
    public async Task<List<BankTransactionDto>> MovementsAsync(BizActor actor) =>
        [.. (await MatchAsync(actor, m => m.ListAsync(new Contracts.Lists.ListRequest { PageSize = 200, Sort = "date" }))).Items.OrderBy(t => t.BookingDate).ThenBy(t => t.Purpose, StringComparer.Ordinal)];

    /// <summary>Reads one movement into the account and hands it out as it stands after that.</summary>
    public async Task<BankTransactionDto> MoveAsync(BizActor actor, Guid account, decimal amount, string purpose, string name = "Irgendwer", string? iban = null, DateOnly? day = null)
    {
        // consonants only: digits can look like the number of another document ("T2028652938aa"), then nothing is booked by itself
        var tag = "T" + string.Concat(Guid.NewGuid().ToString("N")[..12].Select(c => "bcdfghjklmpqstvw"[Convert.ToInt32(c.ToString(), 16)]));
        await ImportsAsync(actor, i => i.ImportAsync(account, Csv((day ?? Today, name, iban, purpose + " " + tag, amount)), "umsatz.csv"));
        return Assert.Single(await MovementsAsync(actor), t => t.Purpose!.EndsWith(tag, StringComparison.Ordinal));
    }

    /// <summary>A statement as a bank writes it as CSV.</summary>
    public static byte[] Csv(params (DateOnly Day, string Name, string? Iban, string Purpose, decimal Amount)[] lines) => Encoding.UTF8.GetBytes(
        "Buchungstag;Beguenstigter/Zahlungspflichtiger;Kontonummer/IBAN;Verwendungszweck;Betrag;Waehrung\r\n"
        + string.Concat(lines.Select(l => string.Create(CultureInfo.GetCultureInfo("de-DE"), $"{l.Day:dd.MM.yyyy};{l.Name};{l.Iban};{l.Purpose};{l.Amount:0.00};EUR\r\n"))));

    /// <summary>A statement as CAMT.053.</summary>
    public static byte[] Camt(string iban, decimal balance, params (DateOnly Day, string Name, string? Iban, string Purpose, decimal Amount, string Reference)[] lines)
    {
        static string N(decimal amount) => Math.Abs(amount).ToString("0.00", CultureInfo.InvariantCulture);
        static string Mark(decimal amount) => amount < 0m ? "DBIT" : "CRDT";
        var entries = string.Concat(lines.Select(l =>
        {
            var party = l.Amount < 0m ? "Cdtr" : "Dbtr";
            return $"""
                <Ntry><Amt Ccy="EUR">{N(l.Amount)}</Amt><CdtDbtInd>{Mark(l.Amount)}</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>{l.Day:yyyy-MM-dd}</Dt></BookgDt><AcctSvcrRef>{l.Reference}</AcctSvcrRef>
                <NtryDtls><TxDtls><RltdPties><{party}><Nm>{l.Name}</Nm></{party}>{(l.Iban is null ? null : $"<{party}Acct><Id><IBAN>{l.Iban}</IBAN></Id></{party}Acct>")}</RltdPties>
                <RmtInf><Ustrd>{l.Purpose}</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>
                """;
        }));
        return Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.08"><BkToCstmrStmt><Stmt><Id>1</Id><Acct><Id><IBAN>{iban}</IBAN></Id></Acct>
            <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="EUR">{N(balance)}</Amt><CdtDbtInd>{Mark(balance)}</CdtDbtInd><Dt><Dt>2026-06-15</Dt></Dt></Bal>
            {entries}</Stmt></BkToCstmrStmt></Document>
            """);
    }

    /// <summary>An issued invoice over <paramref name="gross"/> for <paramref name="contact"/>, or for a new customer.</summary>
    public async Task<DocumentDto> InvoiceForAsync(BizActor actor, decimal gross, Guid? contact = null, Func<DocumentInput, DocumentInput>? change = null)
    {
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, contact ?? await CustomerAsync(actor), Line("Lautsprecher", 1m, Math.Round(gross / 1.19m, 2, MidpointRounding.AwayFromZero)));
        var invoice = await IssueAsync(actor, await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, change?.Invoke(input) ?? input)));
        Assert.Equal(gross, invoice.Totals.Payable);
        await PaymentsFactory.DispatchAsync(this);
        return invoice;
    }

    /// <summary>The open item of an invoice and what is open of it.</summary>
    public Task<OpenItemDetailDto> ItemAsync(BizActor actor, Guid invoice) => AsAsync(actor, async sp => (await sp.GetRequiredService<MatBiz.Payments.Business.OpenItemService>().ForDocumentAsync(invoice))!);

    /// <summary>What is open of an invoice, and the bookings on it that are no reversal of each other.</summary>
    public async Task<(decimal Open, int Bookings)> OpenAsync(BizActor actor, Guid invoice)
    {
        var item = await ItemAsync(actor, invoice);
        return (item.Open, item.Bookings.Select(b => b.PaymentId).Distinct().Count());
    }

    /// <summary>An approved invoice of a supplier.</summary>
    public Task<DocumentDto> IncomingAsync(BizActor actor, SupplierPaper paper) => AsAsync(actor, async sp =>
    {
        var contacts = sp.GetRequiredService<ContactService>();
        if (!(await contacts.ListAsync(new Contracts.Lists.ListRequest { Search = paper.Seller })).Items.Any())
        {
            await contacts.CreateAsync(new ContactInput
            {
                Kind = ContactKind.Company, Name = paper.Seller, IsSupplier = true, Street = "Landsberger Str. 101", PostalCode = "80339", City = "Muenchen", Country = "DE", VatId = paper.SellerVat, Iban = paper.Iban,
            });
        }

        var content = paper.Xml();
        var invoices = sp.GetRequiredService<IncomingInvoiceService>();
        var draft = (await invoices.ImportAsync(new FileUpload("rechnung.xml", content.Length, new MemoryStream(content)))).Document;
        return await invoices.ApproveAsync(draft.Id, null, draft.Revision);
    });

    /// <summary>What is open of an invoice of a supplier; zero when it is no longer listed.</summary>
    public Task<decimal> PayableAsync(BizActor actor, Guid invoice) => AsAsync(actor, async sp =>
        (await sp.GetRequiredService<IPayablesReader>().OpenAsync()).FirstOrDefault(p => p.InvoiceId == invoice)?.Open ?? 0m);

    /// <summary>One number straight from the tables of the company.</summary>
    public Task<long> CountAsync(BizActor actor, string table, string where = "TRUE") => AsAsync(actor, async sp =>
        await sp.GetRequiredService<KernelDbContext>().Database.SqlQueryRaw<long>(Of(actor, $"SELECT count(*) AS \"Value\" FROM {table}", where)).SingleAsync());

    /// <summary>Changes the tables of the company by hand: what a crash leaves behind.</summary>
    public Task ExecuteAsync(BizActor actor, string table, string set, string where = "TRUE") => AsAsync(actor, sp =>
        sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync(Of(actor, $"UPDATE {table} SET {set}", where)));

    private static string Of(BizActor actor, string statement, string where) => $"{statement} WHERE \"CompanyId\" = {actor.CompanyId} AND {where}";

    /// <summary>The events of the module, the oldest first.</summary>
    public Task<List<(string Type, string Payload)>> BankEventsAsync(BizActor actor) => AsAsync(actor, async sp =>
        (await sp.GetRequiredService<KernelDbContext>().Database.SqlQueryRaw<string>(Of(actor, "SELECT \"Type\" || '|' || \"Payload\"::text AS \"Value\" FROM bank.\"OutboxMessage\"", "TRUE ORDER BY \"Id\"")).ToListAsync())
            .Select(m => (m[..m.IndexOf('|')], m[(m.IndexOf('|') + 1)..])).ToList());

    /// <summary>Whether clear matches are booked by themselves.</summary>
    public Task SetAutoAsync(BizActor actor, bool on) => AsAsync(actor, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
        ModuleIds.Bank, Contracts.Settings.SettingScope.Company, new Contracts.Settings.SettingsInput(new Dictionary<string, string?> { ["bank.autoMatch"] = on ? "true" : "false" })));

    /// <summary>One part of an assignment to an own invoice.</summary>
    public async Task<BankAllocationInput> PartAsync(BizActor actor, DocumentDto invoice, decimal amount, decimal discount = 0m, decimal credit = 0m) =>
        new() { Id = Guid.CreateVersion7(), Kind = BankItemKind.Invoice, ItemId = (await ItemAsync(actor, invoice.Id)).Item.Id, Amount = amount, Discount = discount, Credit = credit };

    /// <summary>The movement, its allocations and the bookings behind them tell the same story, to the cent.</summary>
    public async Task<BankTransactionDto> AgreeAsync(BizActor actor, Guid movement)
    {
        var t = (await MatchAsync(actor, m => m.FindAsync(movement)))!;
        var stands = t.Allocations.Where(a => !a.TakenBack).ToList();
        Assert.All(stands, a => Assert.NotNull(a.PaymentId));
        Assert.Equal(stands.Sum(a => a.Amount + a.Credit), t.Assigned);
        Assert.Equal(Math.Abs(t.Amount), t.Assigned + t.Rest);
        if (t.State != BankTransactionState.Ignored)
        {
            Assert.Equal(t.Rest == 0m ? BankTransactionState.Matched : BankTransactionState.Open, t.State);
        }

        foreach (var a in t.Allocations.Where(a => a.PaymentId is not null))
        {
            if (a.Kind == BankItemKind.Invoice)
            {
                var payment = (await AsAsync(actor, sp => sp.GetRequiredService<MatBiz.Payments.Business.PaymentService>().GetAsync(a.PaymentId!.Value)))!;
                Assert.Equal((a.Amount + a.Credit, t.BookingDate, a.TakenBack, "transfer"), (payment.Amount, payment.Date, payment.ReversedById is not null, payment.Method));
                Assert.True(a.TakenBack || payment.Unallocated == a.Credit, $"{payment.Unallocated} is not {a.Credit}");
            }
            else
            {
                var payment = (await AsAsync(actor, sp => sp.GetRequiredService<PayablesService>().PaymentAsync(a.PaymentId!.Value)))!;
                Assert.Equal((-Math.Sign(t.Amount) * a.Amount, t.BookingDate, a.TakenBack, "bank"), (payment.Amount, payment.Date, payment.ReversedById is not null, payment.Source));
            }
        }

        return t;
    }

    /// <summary>The JSON of an event.</summary>
    public static T Read<T>(string payload) => JsonSerializer.Deserialize<T>(payload, PageKit.Json)!;
}

/// <summary>The test classes that share one <see cref="BankFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class BankCollection : ICollectionFixture<BankFactory>
{
    public const string Name = "bank";
}
