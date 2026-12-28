using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using MatBiz.Pos.Business;
using MatBiz.Pos.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Pos;

/// <summary>
/// The till (id <c>pos</c>, E-10): sales on the spot with one issued receipt each, shifts with counted cash and closings numbered without gaps. The receipts are documents of the core
/// (tax, number, PDF); what was paid stays here, because nothing is left open. A technical security device is the seam <see cref="IReceiptSigner"/> (X-05): without one the till is for
/// practice in Germany and says so.
/// </summary>
public sealed class PosModule : BizModule
{
    /// <summary>The last words of a receipt.</summary>
    public const string ReceiptFooterKey = "pos.receiptFooter";

    /// <summary>The number of the customer for sales without one.</summary>
    public const string DefaultContactKey = "pos.defaultContact";

    /// <summary>Whether the till asks who buys.</summary>
    public const string AskCustomerKey = "pos.askCustomer";

    /// <summary>What clients ask for: tills, shifts and sales.</summary>
    public const string TillFeature = "pos.till";

    /// <summary>Whether receipts are signed by a device.</summary>
    public const string SignedFeature = "pos.signed";

    /// <summary>The icon of the module and of a till.</summary>
    public const string TillIcon = "grid";

    /// <summary>The icon of the receipts.</summary>
    public const string SalesIcon = "print";

    /// <summary>The icon of the closings.</summary>
    public const string ShiftsIcon = "lock";

    /// <summary>The till itself (<c>?register=</c>); the other pages lie under it.</summary>
    public const string Pages = "/pos";

    /// <summary>The list of receipts.</summary>
    public const string SalesPage = Pages + "/Sales";

    /// <summary>The page of a sale (<c>?id=</c>).</summary>
    public const string SalePage = SalesPage + "/Details";

    /// <summary>The list of shifts.</summary>
    public const string ShiftsPage = Pages + "/Shifts";

    /// <summary>The page of a shift (<c>?id=</c>).</summary>
    public const string ShiftPage = ShiftsPage + "/Details";

    /// <summary>The list of tills.</summary>
    public const string RegistersPage = Pages + "/Registers";

    /// <summary>The page of a till (<c>?id=</c>).</summary>
    public const string RegisterPage = RegistersPage + "/Edit";

    /// <summary>
    /// The receipt of a sale: gross prices, a number when it is issued, no contact asked for. Its counter receipt is one of the same kind with the next number. It has no page and no API
    /// of its own among the documents: only the till makes one.
    /// </summary>
    public static DocumentTypeDefinition Receipt { get; } = new()
    {
        Id = PosNames.Receipt,
        ApiSegment = "receipts",
        NameKey = "pos.Receipt",
        TitleKey = "pos.Receipt",
        ContactRole = "customer",
        NeedsContact = false,
        NumberRange = PosNames.Receipt,
        DefaultPattern = "KB-{YYYY}-{NNNNNN}",
        NumberAt = NumberAt.Issued,
        MovesGoods = true,
        States =
        [
            new("Draft", DocumentPhase.Draft, "pos.State.Draft"),
            new("Issued", DocumentPhase.Issued, "pos.State.Issued", DocumentTone.Success),
            new("Cancelled", DocumentPhase.Cancelled, "pos.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(SaleService.Issue, "Draft", "Issued", DocumentEffect.Issue, LabelKey: "pos.Action.Issue"),
            new(SaleService.TakeBack, "Issued", "Cancelled", DocumentEffect.Counter, RequiresReason: true, LabelKey: "pos.Action.Cancel", Permission: PosRights.Cancel),
        ],
        CancelledState = "Cancelled",
        Facts = [PrintFacts.Number, PrintFacts.CounterOf, PrintFacts.Date],
        HasSupplyDate = false,
        HasValidUntil = false,
        HasDueDate = false,
        HasPaymentTerm = false,
        RecordType = PosNames.Receipt,
        ReadPermission = PosRights.Read,
        WritePermission = PosRights.Sell,
        IssuePermission = PosRights.Sell,
        DeletePermission = PosRights.Manage,
    };

    public override string Id => ModuleIds.Pos;

    public override string Icon => TillIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 60;

    public override IReadOnlyList<string> Requires => [ModuleIds.Items, ModuleIds.Payments];

    public override IReadOnlyList<string> Uses => [ModuleIds.Stock, ModuleIds.Contacts, ModuleIds.Tracking, ModuleIds.Used];

    public override void Describe(ModuleBuilder module) => module
        .Database<PosDbContext>()
        .Right(PosRights.Read, "pos.Right.Read", RightLevel.Viewer)
        .Right(PosRights.Sell, "pos.Right.Sell", RightLevel.Staff)
        .Right(PosRights.Cancel, "pos.Right.Cancel", RightLevel.Staff)
        .Right(PosRights.Close, "pos.Right.Close", RightLevel.Staff)
        .Right(PosRights.Manage, "pos.Right.Manage", RightLevel.Manager)
        .Feature(TillFeature)
        .Feature<SignedCondition>(SignedFeature)
        .Menu(new MenuEntry("pos.Menu.Till", Pages, TillIcon, PosRights.Sell, Order: 60))
        .Menu(new MenuEntry("pos.Menu.Sales", SalesPage, SalesIcon, PosRights.Read, Order: 61))
        .Menu(new MenuEntry("pos.Menu.Shifts", ShiftsPage, ShiftsIcon, PosRights.Read, Order: 62))
        .Setting(new SettingDefinition(ReceiptFooterKey, "pos.Setting.ReceiptFooter", SettingType.Textarea) { HintKey = "pos.Setting.ReceiptFooter.Hint", Max = 300 })
        .Setting(new SettingDefinition(DefaultContactKey, "pos.Setting.DefaultContact", SettingType.Text) { HintKey = "pos.Setting.DefaultContact.Hint", Max = 50 })
        .Setting(new SettingDefinition(AskCustomerKey, "pos.Setting.AskCustomer", SettingType.Bool) { Default = "false" })
        .Event<PosSaleEvent>(PosEvents.SaleCompleted, 1, "pos.Event.SaleCompleted", PosRights.Read)
        .Event<PosSaleEvent>(PosEvents.SaleCancelled, 1, "pos.Event.SaleCancelled", PosRights.Read)
        .Event<PosShiftEvent>(PosEvents.ShiftClosed, 1, "pos.Event.ShiftClosed", PosRights.Read)
        .DocumentType<PosReceiptHandler>(Receipt)
        .PrintCustomizer<PosReceiptPrint>()
        .Provides<IShiftReader, ShiftReader>()
        .Job<PosStockJob>(PosStockJob.Every)
        .RecordType(PosNames.Receipt, "pos.Receipt", SalesIcon, SalePage + "?id={id}", PosRights.Read)
        .RecordSource<SaleSource>()
        .RecordType(PosNames.Register, "pos.Record.Register", TillIcon, RegisterPage + "?id={id}", PosRights.Manage)
        .RecordSource<RegisterSource>()
        .RecordType(PosNames.Shift, "pos.Record.Shift", ShiftsIcon, ShiftPage + "?id={id}", PosRights.Read)
        .RecordSource<ShiftSource>()
        .ExportSource<SaleExport>()
        .Tile<TodayTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new PosScope(
            sp, sp.GetRequiredService<PosDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<PosModule>>()));
        services.AddScoped(_ => new SaleWork());
        services.AddScoped(sp => new PosStock(sp.GetRequiredService<PosScope>(), sp.GetRequiredService<ILogger<PosStock>>()));
        services.AddScoped(sp => new RegisterService(sp.GetRequiredService<PosScope>()));
        services.AddScoped(sp => new SaleQuotes(sp.GetRequiredService<PosScope>(), sp.GetRequiredService<RegisterService>()));
        services.AddScoped(sp => new ShiftService(sp.GetRequiredService<PosScope>(), sp.GetRequiredService<PosStock>()));
        services.AddScoped(sp => new SaleService(sp.GetRequiredService<PosScope>(), sp.GetRequiredService<SaleWork>(), sp.GetRequiredService<SaleQuotes>(), sp.GetRequiredService<PosStock>()));

        // who may not read them is not offered the lists
        services.AddSingleton(new ListSource(SaleList.Id, SalesPage, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(PosRights.Read) ? await sp.GetRequiredService<SaleService>().ListDefinitionAsync(ct) : null));
        services.AddSingleton(new ListSource(ShiftList.Id, ShiftsPage, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(PosRights.Read) ? await sp.GetRequiredService<ShiftService>().ListDefinitionAsync(ct) : null));
        services.AddDemoData<PosDemo>();
    }

    /// <summary>The first till, and the goods that wait for the stock since the module was switched off.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await context.Services.GetRequiredService<RegisterService>().EnsureFirstAsync(ct);
        await context.Services.GetRequiredService<PosStock>().CatchUpAsync(ct: ct);
    }
}
