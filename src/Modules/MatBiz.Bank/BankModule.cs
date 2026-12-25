using MatBiz.Bank.Business;
using MatBiz.Bank.Data;
using MatBiz.Contracts.Bank;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Bank;

/// <summary>
/// The bank (id <c>bank</c>, E-06): statement files of the accounts, the movements in them, and which invoices these paid. The payments are booked by the modules that own
/// the invoices, through <see cref="IPaymentBooking"/> and <see cref="Contracts.Purchasing.IPayablesBooking"/>; other modules learn of movements through <see cref="BankEvents"/>.
/// </summary>
public sealed class BankModule : BizModule
{
    /// <summary>Whether clear matches are booked right after an import.</summary>
    public const string AutoMatchKey = "bank.autoMatch";

    /// <summary>What clients ask for: statement files, movements and their assignments.</summary>
    public const string StatementsFeature = "bank.statements";

    /// <summary>The icon of the module and of a movement.</summary>
    public const string BankIcon = "book";

    /// <summary>The start page: accounts and movements; the other pages lie under it.</summary>
    public const string Pages = "/bank";

    /// <summary>The page of a movement (<c>?id=</c>).</summary>
    public const string TransactionPage = Pages + "/Transaction";

    /// <summary>The page that reads a file (<c>?account=</c>).</summary>
    public const string ImportPage = Pages + "/Import";

    /// <summary>The page of an account (<c>?id=</c>).</summary>
    public const string AccountPage = Pages + "/Accounts/Edit";

    /// <summary>The movements of an invoice (<c>?kind=…&amp;id=</c>).</summary>
    public const string DocumentPage = Pages + "/Document";

    public override string Id => ModuleIds.Bank;

    public override string Icon => BankIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 30;

    public override IReadOnlyList<string> Requires => [ModuleIds.Payments];

    public override IReadOnlyList<string> Uses => [ModuleIds.Purchasing, ModuleIds.Contacts];

    public override void Describe(ModuleBuilder module) => module
        .Database<BankDbContext>()

        // a statement shows wages and private transfers: nobody sees it only because they may look at the rest
        .Right(BankRights.Read, "bank.Right.Read", RightLevel.Staff)
        .Right(BankRights.Import, "bank.Right.Import", RightLevel.Staff)
        .Right(BankRights.Match, "bank.Right.Match", RightLevel.Staff)
        .Right(BankRights.Manage, "bank.Right.Manage", RightLevel.Manager)
        .Feature(StatementsFeature)
        .Menu(new MenuEntry("bank.Menu.Bank", Pages, BankIcon, BankRights.Read, Order: 40))
        .Setting(new SettingDefinition(AutoMatchKey, "bank.Setting.AutoMatch", SettingType.Bool) { Default = "true", HintKey = "bank.Setting.AutoMatch.Hint" })
        .Event<BankStatementEvent>(BankEvents.StatementImported, 1, "bank.Event.StatementImported", BankRights.Read)
        .Event<BankTransactionEvent>(BankEvents.TransactionMatched, 1, "bank.Event.TransactionMatched", BankRights.Read)
        .Event<BankTransactionEvent>(BankEvents.TransactionUnmatched, 1, "bank.Event.TransactionUnmatched", BankRights.Read)
        .On<ReversalHandler>(PaymentsEvents.PaymentReversed)
        .On<ReversalHandler>(PurchasingEvents.PaymentReversed)
        .Job<StatementCleanup>(StatementCleanup.Every)
        .RecordType(BankNames.TransactionRecord, "bank.Record.Transaction", BankIcon, TransactionPage + "?id={id}", BankRights.Read)
        .RecordSource<TransactionSource>()
        .RecordType(BankNames.AccountRecord, "bank.Record.Account", BankIcon, AccountPage + "?id={id}", BankRights.Read)
        .RecordSource<AccountSource>()
        .RecordTabs<InvoiceMovementsTab>()
        .RecordTabs<IncomingMovementsTab>()
        .RecordTabs<CreditNoteMovementsTab>()
        .ExportSource<TransactionExport>()
        .Tile<OpenMovementsTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new BankScope(
            sp, sp.GetRequiredService<BankDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<BankModule>>()));
        services.AddScoped(sp => new BankItems(sp.GetRequiredService<BankScope>()));
        services.AddScoped(sp => new BankAccountService(sp.GetRequiredService<BankScope>()));
        services.AddScoped(sp => new MatchingService(sp.GetRequiredService<BankScope>(), sp.GetRequiredService<BankItems>(), sp.GetRequiredService<ILogger<MatchingService>>()));
        services.AddScoped(sp => new StatementImportService(sp.GetRequiredService<BankScope>(), sp.GetRequiredService<MatchingService>()));
        services.AddScoped(sp => new ReversalHandler(sp.GetRequiredService<MatchingService>()));
        services.AddScoped(sp => new StatementCleanup(sp.GetRequiredService<IBizHost>()));

        // who may not read them is not offered the list
        services.AddSingleton(new ListSource(TransactionList.Id, Pages, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(BankRights.Read) ? await sp.GetRequiredService<MatchingService>().ListDefinitionAsync(ct) : null));
        services.AddDemoData<BankDemo>();
    }

    /// <summary>The business account of the company as the first account; and what happened to the payments of the movements while the module was off, which no event told it.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.Services.GetRequiredService<BankAccountService>().EnsureFirstAsync(ct);
        await context.Services.GetRequiredService<MatchingService>().CatchUpAsync(ct);
        await context.Services.GetRequiredService<StatementCleanup>().RunAsync(ct);
    }
}
