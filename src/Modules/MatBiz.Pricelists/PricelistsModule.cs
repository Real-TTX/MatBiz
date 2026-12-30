using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using MatBiz.Pricelists.Business;
using MatBiz.Pricelists.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Pricelists;

/// <summary>
/// Price lists and wholesale (id <c>pricelists</c>, E-15): prices agreed with customers and price groups that a sales document takes by itself, a credit limit an order
/// is held against before it is confirmed, and the storage bin of an item in every location.
/// </summary>
public sealed class PricelistsModule : BizModule
{
    /// <summary>What an order over the credit limit gets (<see cref="CreditLimitModes"/>).</summary>
    public const string LimitModeKey = "pricelists.creditLimitMode";

    /// <summary>The limit of a customer without one of its own; empty for none.</summary>
    public const string DefaultLimitKey = "pricelists.defaultCreditLimit";

    /// <summary>What clients ask for: the price lists.</summary>
    public const string ListsFeature = "pricelists.lists";

    /// <summary>What clients ask for: credit limits and delivery blocks.</summary>
    public const string CreditFeature = "pricelists.creditLimit";

    /// <summary>What clients ask for: the storage bins, only with the module stock.</summary>
    public const string BinsFeature = "pricelists.bins";

    /// <summary>The icon of the module and of a price list.</summary>
    public const string ListIcon = "columns";

    /// <summary>The icon of the credit limit.</summary>
    public const string CreditIcon = "shield";

    /// <summary>The icon of a storage bin.</summary>
    public const string BinIcon = "pin";

    /// <summary>The price lists; a list <c>…/Details?id=</c>, its form <c>…/Edit</c>, a price <c>…/Lines/Edit</c>.</summary>
    public const string Pages = "/pricelists";

    /// <summary>The credit of the customers.</summary>
    public const string CreditPage = Pages + "/Credit";

    /// <summary>The storage bins.</summary>
    public const string BinsPage = Pages + "/Bins";

    /// <summary>The tab "Preise" at a contact (<c>?id=</c>).</summary>
    public const string ContactPage = Pages + "/Contact";

    /// <summary>The tab "Kreditlimit" at a contact (<c>?id=</c>).</summary>
    public const string ContactCreditPage = Pages + "/ContactCredit";

    /// <summary>The tab "Preislisten" at an item (<c>?id=</c>).</summary>
    public const string ItemPage = Pages + "/Item";

    /// <summary>The tab "Lagerplatz" at an item (<c>?id=</c>).</summary>
    public const string ItemBinsPage = Pages + "/ItemBins";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";

    /// <summary>The kind of record of the module items.</summary>
    public const string ItemType = "items.item";

    /// <summary>The value list of the price groups, of the module contacts.</summary>
    public const string GroupLookup = "contacts.group";

    internal const string LineType = "pricelists.line";

    internal const string AssignmentType = "pricelists.assignment";

    internal const string CreditType = "pricelists.credit";

    internal const string ExceptionType = "pricelists.creditException";

    internal const string ItemBinType = "pricelists.itemBin";

    internal const string ContactDeleted = "contacts.contact.deleted";

    internal const string ItemDeleted = "items.item.deleted";

    public override string Id => ModuleIds.Pricelists;

    public override string Icon => ListIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 40;

    public override IReadOnlyList<string> Requires => [ModuleIds.Items, ModuleIds.Contacts];

    /// <summary>The documents that take the prices, what stands against the credit limit, and the locations of the bins.</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Sales, ModuleIds.Invoicing, ModuleIds.Payments, ModuleIds.Stock];

    public override void Describe(ModuleBuilder module) => module
        .Database<PricelistsDbContext>()
        .Right(PricelistRights.Read, "pricelists.Right.Read", RightLevel.Viewer)
        .Right(PricelistRights.Write, "pricelists.Right.Write", RightLevel.Manager, includes: [PricelistRights.Read])
        .Right(PricelistRights.Credit, "pricelists.Right.Credit", RightLevel.Manager, "pricelists.Right.Credit.Hint")
        .Right(PricelistRights.OverrideLimit, "pricelists.Right.OverrideLimit", RightLevel.Manager, "pricelists.Right.OverrideLimit.Hint", withModule: ModuleIds.Sales)
        .Right(PricelistRights.Bins, "pricelists.Right.Bins", RightLevel.Staff, withModule: ModuleIds.Stock, includes: [PricelistRights.Read])
        .Right(PricelistRights.Export, "pricelists.Right.Export", RightLevel.Manager, includes: [PricelistRights.Read])
        .Feature(ListsFeature)
        .Feature(CreditFeature)
        .Feature<StockIsOn>(BinsFeature)
        .Menu(
            new MenuEntry("pricelists.Menu.Lists", Pages, ListIcon, PricelistRights.Read, Order: 44),
            new MenuEntry("pricelists.Menu.Credit", CreditPage, CreditIcon, PricelistRights.Credit, Order: 46),
            new MenuEntry("pricelists.Menu.Bins", BinsPage, BinIcon, PricelistRights.Read, Order: 48) { Feature = BinsFeature })
        .Create("pricelists.New.List", Pages + "/Edit", ListIcon, PricelistRights.Write, order: 80)
        .Setting(new SettingDefinition(LimitModeKey, "pricelists.Setting.LimitMode", SettingType.Select)
        {
            Default = CreditLimitModes.Warn,
            HintKey = "pricelists.Setting.LimitMode.Hint",
            Options =
            [
                new SettingOption(CreditLimitModes.Warn, "pricelists.Setting.LimitMode.Warn"),
                new SettingOption(CreditLimitModes.Block, "pricelists.Setting.LimitMode.Block"),
                new SettingOption(CreditLimitModes.Off, "pricelists.Setting.LimitMode.Off"),
            ],
        })
        .Setting(new SettingDefinition(DefaultLimitKey, "pricelists.Setting.DefaultLimit", SettingType.Number)
        {
            Min = 0, Max = CreditService.MaxLimit, HintKey = "pricelists.Setting.DefaultLimit.Hint",
        })
        .Event<PriceListChangedEvent>(PricelistEvents.ListChanged, 1, "pricelists.Event.ListChanged", PricelistRights.Read)
        .Event<CreditChangedEvent>(PricelistEvents.CreditChanged, 1, "pricelists.Event.CreditChanged", PricelistRights.Credit)
        .Event<CreditExceededEvent>(PricelistEvents.CreditExceeded, 1, "pricelists.Event.CreditExceeded", PricelistRights.Credit)
        .On<GoneHandler>(ContactDeleted)
        .On<GoneHandler>(ItemDeleted)
        .PriceSource<PricelistPriceSource>()
        .DocumentValidator<CreditValidator>()
        .DocumentIssueStep<CreditIssueStep>()
        .RecordType(PricelistNames.ListRecord, "pricelists.Record.List", ListIcon, Pages + "/Details?id={id}", PricelistRights.Read)
        .RecordSource<PriceListSource>()
        .RecordType(PricelistNames.BinRecord, "pricelists.Record.Bin", BinIcon, BinsPage + "/Edit?id={id}", PricelistRights.Bins)
        .RecordTabs<ContactPricesTab>()
        .RecordTabs<ContactCreditTab>()
        .RecordTabs<ItemListsTab>()
        .RecordTabs<ItemBinsTab>()
        .Tile<OverLimitTile>()
        .ImportTarget<PriceListLineImport>()
        .ExportSource<PriceListLineExport>();

    /// <summary>
    /// Takes along what belongs to contacts and items deleted while the module was off, for nobody told it (K-07 delivers no event later). It works as the system of the
    /// company, because whoever switches modules need not read contacts and items.
    /// </summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<GoneRecords>().SweepAsync(ct);
        }
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new PricelistsScope(sp));
        services.AddScoped(sp => new CreditExposure(sp.GetRequiredService<PricelistsScope>()));
        services.AddScoped(sp => new CreditCheck(sp.GetRequiredService<PricelistsScope>(), sp.GetRequiredService<CreditExposure>()));
        services.AddScoped(sp => new PriceListService(sp.GetRequiredService<PricelistsScope>()));
        services.AddScoped(sp => new PriceQuoteService(sp.GetRequiredService<PricelistsScope>(), sp.GetRequiredService<IKernelSettings>()));
        services.AddScoped(sp => new CreditService(sp.GetRequiredService<PricelistsScope>(), sp.GetRequiredService<CreditExposure>()));
        services.AddScoped(sp => new BinService(sp.GetRequiredService<PricelistsScope>()));
        services.AddScoped<GoneRecords>();

        // who may not read them is not offered the lists
        services.AddSingleton(new ListSource(PriceLists.Id, Pages, (sp, _) => Offered(sp, PricelistRights.Read, PriceLists.Spec.Describe)));
        services.AddSingleton(new ListSource(PriceListLines.Id, Pages + "/Details", (sp, _) => Offered(sp, PricelistRights.Read, PriceListLines.Definition)));
        services.AddSingleton(new ListSource(CreditList.Id, CreditPage, (sp, _) => Offered(sp, PricelistRights.Credit, CreditList.Spec.Describe)));
        services.AddSingleton(new ListSource(BinList.Id, BinsPage, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(PricelistRights.Read) ? await sp.GetRequiredService<BinService>().ListDefinitionAsync(ct) : null));
        services.AddChangeRecords<PriceListChanges>();
        services.AddChangeRecords<CreditChanges>();
        services.AddChangeRecords<BinChanges>();
        services.AddDemoData<PricelistsDemo>();
    }

    private static Task<ListDefinitionDto?> Offered(IServiceProvider services, string right, Func<string, ListDefinitionDto> describe) =>
        Task.FromResult(services.GetRequiredService<IBizHost>().Actor is var actor && actor.Has(right) ? describe(actor.Language) : null);
}
