using System.Text.Json;
using MatBiz.Accounting.Business;
using MatBiz.Contacts.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Payments.Business;
using MatBiz.Purchasing.Business;
using MatBiz.Tax.Business;
using MatBiz.Tests.Invoicing;
using MatBiz.Tests.Payments;
using MatBiz.Tests.Pos;
using MatBiz.Tests.Purchasing;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Accounting;

/// <summary>
/// The app of the tests of the books (E-11): the module with the real invoices, payments, supplier invoices, tills and taxes. Today is 15 June 2026, so May is the last month that is over. Events go out when a
/// test says so (<see cref="DispatchAsync"/>).
/// </summary>
public sealed class AccountingFactory : InvoicingFactory
{
    public AccountingFactory()
        : base(services =>
        {
            services.AddSingleton<SignerProbe>();
            services.AddScoped<IReceiptSigner>(sp => new ShamSigner(sp.GetRequiredService<SignerProbe>(), sp.GetRequiredService<IBizHost>()));
        })
    {
    }

    /// <summary>The API of the module.</summary>
    public const string AccountingApi = "/api/apps/v1/accounting/";

    /// <summary>The place of the account for what no category names.</summary>
    public const string OtherCosts = "Expense~~~-~";

    /// <summary>The first day of the books.</summary>
    public static readonly DateOnly NewYear = new(2026, 1, 1);

    /// <summary>A day in May.</summary>
    public static DateOnly InMay(int day) => new(2026, 5, day);

    /// <summary>A company with the module on, but not set up.</summary>
    public async Task<BizActor> SwitchedOnAsync(string country = "DE")
    {
        var admin = TestActors.Admin(await CompanyAsync("Buecher", country));
        await SwitchAsync(admin, ModuleIds.Accounting, true);
        return admin;
    }

    /// <summary>A company whose books are set up; <paramref name="from"/> is their first day.</summary>
    public async Task<BizActor> BooksAsync(DatevChart chart = DatevChart.Skr03, DateOnly? from = null, bool auto = true, string country = "DE")
    {
        var admin = await SwitchedOnAsync(country);
        await SetUpAsync(admin, chart, from, auto);
        return admin;
    }

    /// <summary>Sets the books up, with an account for costs without a category.</summary>
    public async Task<BooksDto> SetUpAsync(BizActor admin, DatevChart chart = DatevChart.Skr03, DateOnly? from = null, bool auto = true)
    {
        var books = await AsAsync(admin, sp => sp.GetRequiredService<BooksService>().SaveAsync(new BooksInput { Chart = chart, BookFrom = from ?? NewYear, AutoPost = auto }));
        if (chart != DatevChart.None)
        {
            await DatevAsync(admin, OtherCosts, chart == DatevChart.Skr03 ? "4900" : "6300");
        }

        return books;
    }

    public Task SwitchAsync(BizActor admin, string module, bool on) => AsAsync(admin, sp => on
        ? sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, withRequirements: true)
        : (Task)sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));

    /// <summary>Gives the tills of a company a device that signs: without one their receipts are practice.</summary>
    public void Sign(BizActor admin) => Services.GetRequiredService<SignerProbe>().On[admin.CompanyId!.Value] = true;

    /// <summary>Says which account DATEV and the journal take for a place.</summary>
    public Task DatevAsync(BizActor admin, string key, string? account) => AsAsync(admin, sp => sp.GetRequiredService<DatevSettingsService>().SaveAccountsAsync([new DatevAccountInput(key, account)]));

    public Task<BooksDto> BooksOfAsync(BizActor actor) => AsAsync(actor, sp => sp.GetRequiredService<BooksService>().GetAsync());

    public Task<T> JournalAsync<T>(BizActor actor, Func<JournalService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<JournalService>()));

    public Task<T> AccountsAsync<T>(BizActor actor, Func<AccountService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<AccountService>()));

    public Task<T> RulesAsync<T>(BizActor actor, Func<PostingRuleService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<PostingRuleService>()));

    public Task<T> UnpostedAsync<T>(BizActor actor, Func<UnpostedService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<UnpostedService>()));

    public Task<T> PeriodsAsync<T>(BizActor actor, Func<PeriodService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<PeriodService>()));

    public Task<T> ReportsAsync<T>(BizActor actor, Func<LedgerReportService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<LedgerReportService>()));

    /// <summary>Every entry with its lines, the first one first. Every one of them balances, and the numbers have no gap.</summary>
    public async Task<List<JournalEntryDto>> EntriesAsync(BizActor actor)
    {
        var found = await JournalAsync(actor, async j =>
        {
            List<JournalEntryDto> all = [];
            foreach (var e in (await j.ListAsync(new ListRequest { PageSize = 200, Sort = "number" })).Items)
            {
                all.Add((await j.FindAsync(e.Id))!);
            }

            return all.OrderBy(e => e.Number, StringComparer.Ordinal).ToList();
        });
        Assert.Equal(Enumerable.Range(1, found.Count).Select(n => n.ToString("000000", System.Globalization.CultureInfo.InvariantCulture)), found.Select(e => e.Number));
        Assert.All(found, e =>
        {
            Assert.Equal(e.Lines.Sum(l => l.Debit), e.Lines.Sum(l => l.Credit));
            Assert.Equal(e.Total, e.Lines.Sum(l => l.Debit));
            Assert.All(e.Lines, l => Assert.True(l.Debit >= 0m && l.Credit >= 0m && (l.Debit == 0m) != (l.Credit == 0m), $"{e.Text}: {l.Account} {l.Debit} {l.Credit}"));
        });
        return found;
    }

    /// <summary>The entries of a record.</summary>
    public async Task<List<JournalEntryDto>> OfAsync(BizActor actor, Guid record) => [.. (await EntriesAsync(actor)).Where(e => e.ReferenceId == record)];

    /// <summary>The lines of an entry as account and signed amount: above zero on the debit side.</summary>
    public static IEnumerable<(string Account, decimal Amount)> Lines(JournalEntryDto entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Lines.Select(l => (l.Account, l.Debit - l.Credit)).OrderBy(l => l.Account, StringComparer.Ordinal);
    }

    /// <summary>What is not booked and open, the oldest first.</summary>
    public async Task<List<UnpostedDto>> OpenAsync(BizActor actor) => [.. (await UnpostedAsync(actor, u => u.ListAsync(new ListRequest { PageSize = 200 }))).Items.Where(u => u.State == UnpostedState.Open)];

    /// <summary>The balance of an account over all time: above zero on the debit side.</summary>
    public async Task<decimal> BalanceOfAsync(BizActor actor, string account) =>
        (await ReportsAsync(actor, r => r.BalancesAsync(NewYear, new DateOnly(2026, 12, 31)))).Accounts.FirstOrDefault(a => a.Number == account)?.Closing ?? 0m;

    /// <summary>Hands out every event that waits.</summary>
    public Task DispatchAsync() => PaymentsFactory.DispatchAsync(this);

    /// <summary>An issued invoice over <paramref name="net"/> before tax; its event waits.</summary>
    public async Task<DocumentDto> SellAsync(BizActor actor, decimal net, DateOnly? day = null, Guid? contact = null, Func<DocumentInput, DocumentInput>? change = null, string rate = "standard") =>
        await SellAsync(actor, day, contact, change, Line("Lautsprecher", 1m, net, rate: rate));

    /// <summary>The same with lines.</summary>
    public async Task<DocumentDto> SellAsync(BizActor actor, DateOnly? day, Guid? contact, Func<DocumentInput, DocumentInput>? change, params DocumentLineInput[] lines)
    {
        var on = day ?? Today;
        var input = await InputAsync(actor, InvoicingDocuments.Invoice, contact ?? await CustomerAsync(actor), lines) with { DocumentDate = on, SupplyDate = on, SupplyDateTo = null };
        return await IssueAsync(actor, await DocsAsync(actor, d => d.CreateAsync(InvoicingDocuments.Invoice, change?.Invoke(input) ?? input)));
    }

    /// <summary>A document with another tax case for the whole of it.</summary>
    public static Func<DocumentInput, DocumentInput> Case(string taxCase, string? reason = null) => d => d with { TaxCase = taxCase, ExemptionReason = reason, EInvoiceFormat = EInvoiceFormat.None };

    /// <summary>A business customer in France.</summary>
    public Task<Guid> FrenchAsync(BizActor actor) =>
        CustomerAsync(actor, c => c with { Name = "Son et Vin", Street = "Rue de Rivoli 1", PostalCode = "75001", City = "Paris", Country = "FR", VatId = "FR40303265045" });

    public Task<T> PayAsync<T>(BizActor actor, Func<PaymentService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<PaymentService>()));

    /// <summary>A payment on an invoice.</summary>
    public Task<PaymentDto> PayAsync(BizActor actor, Guid invoice, decimal amount, decimal discount = 0m, DateOnly? day = null, string method = "transfer") => AsAsync(actor, async sp =>
    {
        var item = (await sp.GetRequiredService<OpenItemService>().ForDocumentAsync(invoice))!.Item;
        return await sp.GetRequiredService<PaymentService>().RecordAsync(
            new PaymentInput { Date = day ?? Today, Amount = amount, Method = method, Allocations = [new AllocationInput(item.Id, amount, discount)] });
    });

    /// <summary>Two suppliers the papers know: one at home, one in France.</summary>
    public Task VendorsAsync(BizActor actor) => AsAsync(actor, async sp =>
    {
        var contacts = sp.GetRequiredService<ContactService>();
        foreach (var (name, street, code, city, country, vat) in new[]
                 {
                     ("HiFi-Versand", "Landsberger Str. 101", "80339", "Muenchen", "DE", "DE136695976"), ("Son et Lumiere", "Rue de Rivoli 1", "75001", "Paris", "FR", "FR40303265045"),
                 })
        {
            await contacts.CreateAsync(new ContactInput
            {
                Kind = ContactKind.Company, Name = name, IsSupplier = true, Street = street, PostalCode = code, City = city, Country = country, VatId = vat, Iban = "DE89370400440532013000",
            });
        }
    });

    /// <summary>An approved invoice of a supplier.</summary>
    public async Task<DocumentDto> BuyAsync(BizActor actor, SupplierPaper paper, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(paper);
        var bytes = paper.Xml();
        var draft = (await AsAsync(actor, sp => sp.GetRequiredService<IncomingInvoiceService>().ImportAsync(new FileUpload("rechnung.xml", bytes.Length, new MemoryStream(bytes))))).Document;
        return await AsAsync(actor, sp => sp.GetRequiredService<IncomingInvoiceService>().ApproveAsync(draft.Id, reason));
    }

    public Task<T> PayablesAsync<T>(BizActor actor, Func<PayablesService, Task<T>> action) => AsAsync(actor, sp => action(sp.GetRequiredService<PayablesService>()));

    /// <summary>Changes the master data of the company.</summary>
    public Task MasterAsync(BizActor admin, Func<CompanyInput, CompanyInput> change) => AsAsync(admin, async sp =>
    {
        var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
        await sp.GetRequiredService<CompanyService>().SaveAsync(master.Id, change(master.ToInput()), master.Revision);
    });

    /// <summary>Locks the documents of every month from January to <paramref name="month"/> (S-03).</summary>
    public async Task LockAsync(BizActor admin, int month)
    {
        for (var m = 1; m <= month; m++)
        {
            try
            {
                await AsAsync(admin, sp => sp.GetRequiredService<PeriodLockService>().LockAsync(new PeriodLockInput(2026, m)));
            }
            catch (Contracts.BizException ex) when (ex.Code == "not_next")
            {
                // the first month to lock is the one of the first document
            }
        }
    }

    /// <summary>An entry by hand over <paramref name="amount"/>: rent from the bank, unless said otherwise.</summary>
    public static PostingInput Rent(decimal amount, DateOnly? day = null, string text = "Miete", string debit = "4210", string credit = "1200") => new()
    {
        EntryDate = day ?? Today, Text = text, Lines = [new PostingLineInput(debit, Debit: amount), new PostingLineInput(credit, Credit: amount)],
    };

    /// <summary>The events of a module as they go out, the oldest first.</summary>
    internal Task<List<EventEnvelope>> EnvelopesAsync(BizActor actor, string module, params string[] types) => AsAsync(actor, async sp =>
    {
        var sql = $"SELECT \"EventId\"::text || '|' || \"Type\" || '|' || \"Version\"::text || '|' || \"Payload\"::text AS \"Value\" FROM {module}.\"OutboxMessage\" WHERE \"CompanyId\" = {actor.CompanyId} ORDER BY \"Id\"";
        var rows = await sp.GetRequiredService<KernelDbContext>().Database.SqlQueryRaw<string>(sql).ToListAsync();
        return rows.Select(r => r.Split('|', 4)).Where(r => types.Length == 0 || types.Contains(r[1]))
            .Select(r => new EventEnvelope(Guid.Parse(r[0]), r[1], int.Parse(r[2], System.Globalization.CultureInfo.InvariantCulture), Start.UtcDateTime, null, null, module, null, JsonDocument.Parse(r[3]).RootElement)).ToList();
    });

    /// <summary>Hands an event to the books, as the worker does.</summary>
    internal Task TellAsync(BizActor actor, EventEnvelope envelope) => AsAsync(BizActor.System(actor.CompanyId), sp => sp.GetRequiredService<DocumentBooker>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>What runs once a day.</summary>
    internal Task SweepAsync(BizActor actor) => AsAsync(BizActor.System(actor.CompanyId), sp => sp.GetRequiredService<LedgerSweep>().RunAsync(CancellationToken.None));

    /// <summary>One number straight from the tables of the company.</summary>
    public Task<long> CountAsync(BizActor actor, string table, string where = "TRUE") => AsAsync(actor, async sp =>
    {
        var sql = $"SELECT count(*) AS \"Value\" FROM {table} WHERE \"CompanyId\" = {actor.CompanyId} AND {where}";
        return await sp.GetRequiredService<KernelDbContext>().Database.SqlQueryRaw<long>(sql).SingleAsync();
    });

    /// <summary>Runs SQL in the tables of the company: what a stop in between leaves behind, or somebody who changes the database itself.</summary>
    public Task<int> ExecuteAsync(BizActor actor, string sql) => AsAsync(actor, sp => sp.GetRequiredService<KernelDbContext>().Database.ExecuteSqlRawAsync(sql));
}

/// <summary>The test classes that share one <see cref="AccountingFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class AccountingCollection : ICollectionFixture<AccountingFactory>
{
    public const string Name = "accounting";
}
