using MatBiz.Accounting.Business;
using MatBiz.Accounting.Data;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Accounting;

/// <summary>
/// The bookkeeping (id <c>accounting</c>, E-11): double entry for a company that keeps its own books. Invoices, supplier invoices, payments and closed tills are booked by themselves, on the accounts the
/// DATEV export names (S-02); everything else by hand. An entry is never changed, months are closed for good, and four reports read the journal. It owns no document and changes none.
/// </summary>
public sealed class AccountingModule : BizModule
{
    /// <summary>The number range of the entries: one running number per company.</summary>
    public const string EntryRange = "accounting.entry";

    /// <summary>What clients ask for: accounts, journal, reports.</summary>
    public const string AccountingFeature = "accounting.journal";

    /// <summary>The icon of the module.</summary>
    public const string AccountingIcon = "sum";

    /// <summary>The start of the pages of the module.</summary>
    public const string Pages = "/accounting";

    /// <summary>The journal.</summary>
    public const string JournalPage = Pages + "/Journal";

    /// <summary>An entry (<c>?id=</c>).</summary>
    public const string EntryPage = Pages + "/Entry";

    /// <summary>An account (<c>?id=</c>).</summary>
    public const string AccountPage = Pages + "/Accounts/Edit";

    /// <summary>What is not booked.</summary>
    public const string UnpostedPage = Pages + "/Unposted";

    /// <summary>The reports (<c>?report=</c>).</summary>
    public const string ReportsPage = Pages + "/Reports";

    /// <summary>The entries of an invoice (<c>?type=…&amp;id=</c>).</summary>
    public const string DocumentPage = Pages + "/Document";

    /// <summary>The key of the tab at invoices.</summary>
    public const string DocumentTab = DocumentEntriesTab.Key;

    public override string Id => ModuleIds.Accounting;

    public override string Icon => AccountingIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 85;

    /// <summary>The accounts and the locked months come from "tax": without it journal and export would name different accounts, and a month could be closed while its documents are open.</summary>
    public override IReadOnlyList<string> Requires => [ModuleIds.Invoicing, ModuleIds.Tax];

    public override IReadOnlyList<string> Uses => [ModuleIds.Payments, ModuleIds.Purchasing, ModuleIds.Pos];

    public override void Describe(ModuleBuilder module) => module
        .Database<AccountingDbContext>()

        // the books show wages and what the company earns: nobody below a manager sees them by a default role
        .Right(AccountingRights.Read, "accounting.Right.Read", RightLevel.Manager)
        .Right(AccountingRights.Book, "accounting.Right.Book", RightLevel.Manager)
        .Right(AccountingRights.Manage, "accounting.Right.Manage", RightLevel.Manager)
        .Right(AccountingRights.Close, "accounting.Right.Close", RightLevel.Manager)
        .Right(AccountingRights.Export, "accounting.Right.Export", RightLevel.Manager)
        .Feature(AccountingFeature)
        .Menu(new MenuEntry("accounting.Menu.Accounting", JournalPage, AccountingIcon, AccountingRights.Read, Order: 85))
        .NumberRange(EntryRange, "accounting.Range.Entry", "{NNNNNN}")
        .Event<JournalEntryEvent>(AccountingEvents.EntryPosted, 1, "accounting.Event.EntryPosted", AccountingRights.Read)
        .Event<BooksClosedEvent>(AccountingEvents.PeriodClosed, 1, "accounting.Event.PeriodClosed", AccountingRights.Read)
        .On<DocumentBooker>(InvoicingEvents.InvoiceIssued)
        .On<DocumentBooker>(InvoicingEvents.CreditNoteIssued)
        .On<DocumentBooker>(PaymentsEvents.PaymentRecorded)
        .On<DocumentBooker>(PaymentsEvents.PaymentReversed)
        .On<DocumentBooker>(PurchasingEvents.InvoiceApproved)
        .On<DocumentBooker>(PurchasingEvents.PaymentRecorded)
        .On<DocumentBooker>(PurchasingEvents.PaymentReversed)
        .On<DocumentBooker>(PosEvents.ShiftClosed)
        .Job<LedgerSweep>(LedgerSweep.Every)
        .RecordType(AccountingNames.Entry, "accounting.Record.Entry", AccountingIcon, EntryPage + "?id={id}", AccountingRights.Read)
        .RecordSource<JournalEntryRecords>()
        .RecordType(AccountingNames.Account, "accounting.Record.Account", AccountingIcon, AccountPage + "?id={id}", AccountingRights.Read)
        .RecordSource<LedgerAccountSource>()
        .RecordTabs<InvoiceEntriesTab>()
        .RecordTabs<CreditNoteEntriesTab>()
        .RecordTabs<PurchaseEntriesTab>()
        .RecordTabs<PurchaseCreditEntriesTab>()
        .ExportSource<JournalFile>()
        .ExportSource<BalancesFile>()
        .ExportSource<SheetFile>()
        .ExportSource<VatFile>()
        .ExportSource<ResultFile>()
        .Tile<ResultTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new AccountingScope(sp, sp.GetRequiredService<AccountingDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>()));
        services.AddScoped(sp => new EntryWriter(sp.GetRequiredService<AccountingScope>()));
        services.AddScoped(sp => new LedgerSources(sp.GetRequiredService<AccountingScope>()));
        services.AddScoped(sp => new Booker(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<LedgerSources>(), sp.GetRequiredService<EntryWriter>(), sp.GetRequiredService<IBizHost>()));
        services.AddScoped(sp => new BooksService(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<Booker>()));
        services.AddScoped(sp => new AccountService(sp.GetRequiredService<AccountingScope>()));
        services.AddScoped(sp => new PostingRuleService(sp.GetRequiredService<AccountingScope>()));
        services.AddScoped(sp => new JournalService(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<EntryWriter>()));
        services.AddScoped(sp => new UnpostedService(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<LedgerSources>(), sp.GetRequiredService<Booker>()));
        services.AddScoped(sp => new PeriodService(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<Booker>()));
        services.AddScoped(sp => new LedgerReportService(sp.GetRequiredService<AccountingScope>()));
        services.AddScoped(sp => new DocumentBooker(sp.GetRequiredService<AccountingScope>(), sp.GetRequiredService<LedgerSources>(), sp.GetRequiredService<Booker>()));
        services.AddScoped(sp => new LedgerSweep(sp.GetRequiredService<Booker>()));
        services.AddTodoSource<UnpostedTodoSource>();
        services.AddDemoData<AccountingDemo>();

        // who may not read the books is not offered their lists
        AddList(services, JournalList.Id, JournalPage, (sp, ct) => sp.GetRequiredService<JournalService>().ListDefinitionAsync(ct));
        AddList(services, AccountList.Id, Pages + "/Accounts", (sp, _) => Task.FromResult(sp.GetRequiredService<AccountService>().ListDefinition()));
        AddList(services, UnpostedList.Id, UnpostedPage, (sp, _) => Task.FromResult(sp.GetRequiredService<UnpostedService>().ListDefinition()));
        foreach (var (id, title) in new[]
                 {
                     (ReportLists.Balances, "accounting.Reports.Balances"), (ReportLists.Ledger, "accounting.Reports.Ledger"), (ReportLists.Vat, "accounting.Reports.Vat"), (ReportLists.Result, "accounting.Reports.Result"),
                 })
        {
            AddList(services, id, ReportsPage, (sp, _) => Task.FromResult(ReportLists.Definition(id, Text.In(sp.GetRequiredService<IBizHost>().Actor.Language, title))));
        }
    }

    private static void AddList(IServiceCollection services, string id, string href, Func<IServiceProvider, CancellationToken, Task<Contracts.Lists.ListDefinitionDto>> describe) =>
        services.AddSingleton(new ListSource(id, href, async (sp, ct) => sp.GetRequiredService<IBizHost>().Actor.Has(AccountingRights.Read) ? await describe(sp, ct) : null));

    /// <summary>Whatever happened while the module was off is booked: no event told of it.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.Services.GetRequiredService<Booker>().CatchUpAsync(null, null, ct);
    }
}
