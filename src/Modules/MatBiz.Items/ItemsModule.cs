using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Items.Data;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Items;

/// <summary>
/// Items and services (id <c>items</c>, V-02): goods and services with unit, price (net or gross), further prices by quantity, price group and
/// period, categories, pictures and variants. Other modules read items only through <see cref="IItemReader"/>.
/// </summary>
public sealed class ItemsModule : BizModule
{
    /// <summary>Reading items, categories and prices (every default role).</summary>
    public const string Read = "items.read";

    /// <summary>Creating and changing items and categories.</summary>
    public const string Write = "items.write";

    /// <summary>Deleting items and categories.</summary>
    public const string Delete = "items.delete";

    /// <summary>Exporting the list of items.</summary>
    public const string Export = "items.export";

    /// <summary>Seeing and changing purchase prices and the margin (pages, API, export).</summary>
    public const string PurchasePrices = "items.purchase_prices";

    /// <summary>The kind of record of an item (custom fields, search, history, attachments).</summary>
    public const string ItemType = "items.item";

    /// <summary>The kind of record of a category.</summary>
    public const string CategoryType = "items.category";

    /// <summary>The value list of the units.</summary>
    public const string UnitList = "items.unit";

    /// <summary>The value list of the price groups, owned by the module <c>contacts</c>.</summary>
    public const string PriceGroupList = "contacts.group";

    /// <summary>The number range of goods (<c>A-00142</c>).</summary>
    public const string GoodsRange = "items.goods";

    /// <summary>The number range of services (<c>L-00004</c>).</summary>
    public const string ServiceRange = "items.service";

    /// <summary>The rate class of a new item.</summary>
    public const string DefaultRateClass = "items.defaultRateClass";

    /// <summary>The kind the form of a new item starts with (<see cref="ItemKind"/>, B-02): a company that sells its time chooses the service.</summary>
    public const string DefaultKind = "items.defaultKind";

    /// <summary>Whether the prices of a new item are net or gross.</summary>
    public const string PriceModeSetting = "items.priceMode";

    /// <summary>Whether the company keeps purchase prices and margins at all.</summary>
    public const string UsePurchasePrices = "items.usePurchasePrices";

    /// <summary>The events of an item.</summary>
    public const string CreatedEvent = "items.item.created";

    public const string UpdatedEvent = "items.item.updated";

    public const string DeletedEvent = "items.item.deleted";

    public override string Id => ModuleIds.Items;

    public override string Icon => "tag";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 20;

    /// <summary>The price groups of contacts, when that module is on.</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Contacts];

    public override void Describe(ModuleBuilder module) => module
        .Database<ItemsDbContext>()
        .Provides<IItemReader, ItemReader>()
        .Right(Read, "items.Right.Read", RightLevel.Viewer)
        .Right(Write, "items.Right.Write", RightLevel.Staff)
        .Right(Delete, "items.Right.Delete", RightLevel.Manager)
        .Right(Export, "items.Right.Export", RightLevel.Staff)
        .Right(PurchasePrices, "items.Right.PurchasePrices", RightLevel.Manager, "items.Right.PurchasePrices.Hint")
        .Menu(new MenuEntry("items.Menu.Items", "/items", "tag", Read, Order: 10))
        .Create("items.New", "/items/Edit", "tag", Write, order: 200)
        .Setting(new SettingDefinition(DefaultKind, "items.Setting.DefaultKind", SettingType.Select)
        {
            Default = nameof(ItemKind.Goods),
            Options = [new SettingOption(nameof(ItemKind.Goods), "items.Kind.Goods"), new SettingOption(nameof(ItemKind.Service), "items.Kind.Service")],
        })
        .Setting(new SettingDefinition(DefaultRateClass, "items.Setting.DefaultRateClass", SettingType.Select)
        {
            Default = TaxRateClasses.Standard,
            Options =
            [
                new SettingOption(TaxRateClasses.Standard, "items.RateClass.standard"),
                new SettingOption(TaxRateClasses.Reduced, "items.RateClass.reduced"),
                new SettingOption(TaxRateClasses.RestaurantFood, "items.RateClass.restaurant-food"),
                new SettingOption(TaxRateClasses.Zero, "items.RateClass.zero"),
            ],
            Group = "items.Setting.Group.Prices",
        })
        .Setting(new SettingDefinition(PriceModeSetting, "items.Setting.PriceMode", SettingType.Select)
        {
            Default = nameof(PriceMode.Net),
            Options = [new SettingOption(nameof(PriceMode.Net), "items.PriceMode.Net"), new SettingOption(nameof(PriceMode.Gross), "items.PriceMode.Gross")],
            Group = "items.Setting.Group.Prices",
        })
        .Setting(new SettingDefinition(UsePurchasePrices, "items.Setting.UsePurchasePrices", SettingType.Bool) { Default = "true", Group = "items.Setting.Group.Prices" })
        .NumberRange(GoodsRange, "items.Range.Goods", "A-{NNNNN}")
        .NumberRange(ServiceRange, "items.Range.Service", "L-{NNNNN}")
        .Event<ItemEvent>(CreatedEvent, 1, "items.Event.Created")
        .Event<ItemEvent>(UpdatedEvent, 1, "items.Event.Updated")
        .Event<ItemEvent>(DeletedEvent, 1, "items.Event.Deleted")
        .CustomFields(ItemType, "items.Fields.Item")
        .Lookup(
            UnitList,
            "items.Lookup.Unit",
            new LookupSeed("stueck", "items.Unit.Piece"),
            new LookupSeed("stunde", "items.Unit.Hour"),
            new LookupSeed("tag", "items.Unit.Day"),
            new LookupSeed("kg", "items.Unit.Kg"),
            new LookupSeed("m", "items.Unit.Metre"),
            new LookupSeed("m2", "items.Unit.SquareMetre"),
            new LookupSeed("liter", "items.Unit.Litre"),
            new LookupSeed("paket", "items.Unit.Package"),
            new LookupSeed("rolle", "items.Unit.Roll"),
            new LookupSeed("pauschale", "items.Unit.Flat"))
        .RecordType(ItemType, "items.Record.Item", "tag", "/items/Details?id={id}", Read)
        .RecordSource<ItemSource>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ItemContext(sp));
        services.AddScoped(sp => new ItemService(sp.GetRequiredService<ItemContext>()));
        services.AddScoped(sp => new CategoryService(sp.GetRequiredService<ItemContext>()));
        services.AddScoped(sp => new ItemPriceService(sp.GetRequiredService<ItemContext>()));
        services.AddScoped(sp => new ItemImageService(sp.GetRequiredService<ItemContext>()));
        services.AddScoped(sp => new VariantService(sp.GetRequiredService<ItemContext>(), sp.GetRequiredService<ItemService>()));
        services.AddScoped(sp => new ItemReader(sp.GetRequiredService<ItemContext>()));
        services.AddScoped(sp => new ItemSource(sp.GetRequiredService<ItemContext>()));
        services.AddList(ItemService.ListId, "/items", (sp, ct) => sp.GetRequiredService<ItemService>().ListDefinitionAsync(ct));
        services.AddChangeRecords<ItemChangeRecords>();
        services.AddAttachmentAccess<ItemAttachments>();
        services.AddNumberUsage<GoodsNumbers>();
        services.AddNumberUsage<ServiceNumbers>();
        services.AddDemoData<ItemsDemo>();
    }
}
