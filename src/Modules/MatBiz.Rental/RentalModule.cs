using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rental;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Rental.Business;
using MatBiz.Rental.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Rental;

/// <summary>
/// The extension "Vermietung" (id <c>rental</c>, E-12): units that are rented out by days, contracts that hold them, hand them out and take them back, the deposit, and the rent that
/// becomes drafts of invoices section by section. While the module stock is on, what is out is out of the stock too.
/// </summary>
public sealed class RentalModule : BizModule
{
    /// <summary>Reading units, contracts and the calendar with their prices (every default role).</summary>
    public const string Read = "rental.read";

    /// <summary>Making contracts, handing out, taking back and booking the deposit; it brings <see cref="Read"/> along.</summary>
    public const string Write = "rental.write";

    /// <summary>Changing units and their prices; it brings <see cref="Read"/> along.</summary>
    public const string Units = "rental.units";

    /// <summary>Making invoices of the rent (with <see cref="WriteInvoices"/>); it brings <see cref="Read"/> along.</summary>
    public const string Bill = "rental.bill";

    /// <summary>The right of the module invoicing to read invoices.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module invoicing to write invoices.</summary>
    public const string WriteInvoices = "invoicing.write";

    /// <summary>The feature of contracts (a feature is never the bare id of its module).</summary>
    public const string ContractsFeature = "rental.contracts";

    /// <summary>The feature of the calendar.</summary>
    public const string CalendarFeature = "rental.calendar";

    /// <summary>The number range of units.</summary>
    public const string UnitRange = "rental.unit";

    /// <summary>The number range of contracts.</summary>
    public const string ContractRange = "rental.contract";

    /// <summary>When the rent of a new contract is billed (<see cref="RentalCycle"/>).</summary>
    public const string CycleKey = "rental.defaultBillingCycle";

    /// <summary>The hour something has to be back; it is only shown.</summary>
    public const string ReturnHourKey = "rental.returnDueHour";

    /// <summary>What <see cref="ReturnHourKey"/> is until somebody changes it.</summary>
    public const int DefaultReturnHour = 10;

    /// <summary>Whether nothing is handed out before the deposit is there.</summary>
    public const string DepositRequiredKey = "rental.depositRequired";

    /// <summary>The icon of the module and of a contract.</summary>
    public const string ContractIcon = "key";

    /// <summary>The icon of a unit.</summary>
    public const string UnitIcon = "shapes";

    /// <summary>The icon of the calendar (the icon of that name belongs to the absences).</summary>
    public const string CalendarIcon = "table";

    /// <summary>The list of contracts.</summary>
    public const string ContractPages = "/rental/Contracts";

    /// <summary>The list of units.</summary>
    public const string UnitPages = "/rental/Units";

    /// <summary>The calendar.</summary>
    public const string CalendarPage = "/rental/Calendar";

    /// <summary>The page of the tab "Mietvertr\u00e4ge" at a contact (<c>?id=</c>).</summary>
    public const string ContactPage = ContractPages + "/Contact";

    public override string Id => ModuleIds.Rental;

    public override string Icon => ContractIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 620;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts, ModuleIds.Items, ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Stock];

    public override void Describe(ModuleBuilder module) => module
        .Database<RentalDbContext>()
        .Right(Read, "rental.Right.Read", RightLevel.Viewer)
        .Right(Write, "rental.Right.Write", RightLevel.Staff, includes: [Read])
        .Right(Units, "rental.Right.Units", RightLevel.Manager, includes: [Read])
        .Right(Bill, "rental.Right.Bill", RightLevel.Manager, "rental.Right.Bill.Hint", includes: [Read])
        .Menu(
            new MenuEntry("rental.Menu.Contracts", ContractPages, ContractIcon, Read, Order: 20),
            new MenuEntry("rental.Menu.Calendar", CalendarPage, CalendarIcon, Read, Order: 21),
            new MenuEntry("rental.Menu.Units", UnitPages, UnitIcon, Read, Order: 22))
        .Create("rental.New", ContractPages + "/Edit", ContractIcon, Write, order: 620)
        .Feature(ContractsFeature)
        .Feature(CalendarFeature)
        .NumberRange(UnitRange, "rental.Range.Unit", "M-{NNNNN}")
        .NumberRange(ContractRange, "rental.Range.Contract", "MV-{YYYY}-{NNNN}")
        .Setting(new SettingDefinition(CycleKey, "rental.Setting.Cycle", SettingType.Select)
        {
            Default = nameof(RentalCycle.AtEnd),
            Options = [.. Enum.GetNames<RentalCycle>().Select(c => new SettingOption(c, "rental.Cycle." + c))],
            HintKey = "rental.Setting.Cycle.Hint",
        })
        .Setting(new SettingDefinition(ReturnHourKey, "rental.Setting.ReturnHour", SettingType.Number) { Default = "10", Min = 0, Max = 23, HintKey = "rental.Setting.ReturnHour.Hint" })
        .Setting(new SettingDefinition(DepositRequiredKey, "rental.Setting.DepositRequired", SettingType.Bool) { Default = "false", HintKey = "rental.Setting.DepositRequired.Hint" })
        .Event<RentalContractEvent>(RentalEvents.Reserved, 1, "rental.Event.Reserved", Read)
        .Event<RentalContractEvent>(RentalEvents.HandedOut, 1, "rental.Event.HandedOut", Read)
        .Event<RentalContractEvent>(RentalEvents.Returned, 1, "rental.Event.Returned", Read)
        .Event<RentalBilledEvent>(RentalEvents.Billed, 1, "rental.Event.Billed", Bill)
        .On<RentalStockHandler>(RentalEvents.HandedOut)
        .On<RentalStockHandler>(RentalEvents.Returned)
        .On<RentalStockHandler>(ModuleEvents.Enabled)
        .On<RentalBillingHandler>(InvoicingEvents.InvoiceIssued)
        .On<RentalBillingHandler>(InvoicingEvents.InvoiceCancelled)
        .On<RentalBillingHandler>(DocumentEvents.Deleted)
        .RecordType(RentalNames.ContractRecord, "rental.Record.Contract", ContractIcon, ContractPages + "/Details?id={id}", Read)
        .RecordType(RentalNames.UnitRecord, "rental.Record.Unit", UnitIcon, UnitPages + "/Details?id={id}", Read)
        .RecordSource<RentalContractSource>()
        .RecordSource<RentalUnitSource>()
        .RecordContacts<RentalContacts>(RentalNames.ContractRecord)
        .RecordTabs<ContactRentalsTab>()
        .Tile<RentalTile>()
        .Job<RentalJob>(RentalJob.Every);

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new RentalScope(
            sp, sp.GetRequiredService<RentalDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<RentalModule>>()));
        services.AddScoped(sp => new RentalStock(sp.GetRequiredService<RentalScope>(), sp.GetRequiredService<ILogger<RentalStock>>()));
        services.AddScoped(sp => new RentalUnitService(sp.GetRequiredService<RentalScope>()));
        services.AddScoped(sp => new RentalContractService(sp.GetRequiredService<RentalScope>(), sp.GetRequiredService<RentalStock>()));
        services.AddScoped(sp => new RentalBillingService(sp.GetRequiredService<RentalScope>(), sp.GetRequiredService<RentalContractService>()));
        services.AddScoped<IContactUsage>(sp => new RentalContactUsage(sp.GetRequiredService<RentalDbContext>()));
        services.AddList(ContractList.Id, ContractPages, (sp, ct) => sp.GetRequiredService<RentalContractService>().ListDefinitionAsync(null, ct));
        services.AddList(UnitList.Id, UnitPages, (sp, ct) => sp.GetRequiredService<RentalUnitService>().ListDefinitionAsync());
        services.AddDemoData<RentalDemo>();
    }

    /// <summary>What happened to the invoices while the module was off is made up for, and the stock follows what came back meanwhile.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        // whoever switched the module on need not be allowed to read invoices
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<RentalBillingService>().CatchUpAsync(ct);
            await context.Services.GetRequiredService<RentalStock>().CatchUpAsync(ct);
        }
    }
}
