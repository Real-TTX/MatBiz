using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Transfer;
using MatBiz.Purchasing.Business;
using MatBiz.Purchasing.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Purchasing;

/// <summary>
/// Purchasing (id <c>purchasing</c>, W-03): what items cost at the suppliers, purchase orders and goods receipts as documents of the core, and a
/// proposal of what to order. Other modules read it through <see cref="IPurchaseReader"/>; the stock hears of goods through
/// <see cref="PurchasingEvents.GoodsReceived"/>.
/// </summary>
public sealed class PurchasingModule : BizModule
{
    /// <summary>Reading orders and conditions with their prices (every default role).</summary>
    public const string Read = PurchasingRights.Read;

    /// <summary>Writing, placing and cancelling orders, also from the proposal.</summary>
    public const string Write = "purchasing.write";

    /// <summary>Booking and taking back goods receipts; whoever has only this sees no price.</summary>
    public const string Receive = PurchasingRights.Receive;

    /// <summary>Deleting drafts of orders.</summary>
    public const string Delete = "purchasing.delete";

    /// <summary>Exporting orders and conditions as CSV.</summary>
    public const string Export = "purchasing.export";

    /// <summary>Changing conditions and what is known of a supplier.</summary>
    public const string Conditions = "purchasing.conditions";

    /// <summary>Where suppliers send the goods: the proposal of a new order.</summary>
    public const string DeliveryAddressKey = "purchasing.deliveryAddress";

    /// <summary>Whether a goods receipt may have more than is open on the order.</summary>
    public const string AllowOverDelivery = "purchasing.allowOverDelivery";

    /// <summary>What clients ask for: orders, goods receipts, conditions and the proposal.</summary>
    public const string OrdersFeature = "purchasing.orders";

    /// <summary>A condition in the change log.</summary>
    public const string ConditionType = "purchasing.condition";

    /// <summary>What is known of a supplier, in the change log.</summary>
    public const string SupplierType = "purchasing.supplier";

    /// <summary>The kind of record of the module items: conditions are part of its history.</summary>
    public const string ItemType = "items.item";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";

    /// <summary>The event of the module items for an item that is gone.</summary>
    public const string ItemDeletedEvent = "items.item.deleted";

    /// <summary>The event of the module contacts for a contact that is gone.</summary>
    public const string ContactDeletedEvent = "contacts.contact.deleted";

    /// <summary>The icon of purchasing and of an order.</summary>
    public const string OrderIcon = "store";

    public override string Id => ModuleIds.Purchasing;

    public override string Icon => OrderIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 35;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts, ModuleIds.Items];

    /// <summary>The proposal and the location of a goods receipt come from the stock.</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Stock];

    public override void Describe(ModuleBuilder module) => module
        .Database<PurchasingDbContext>()
        .Provides<IPurchaseReader, PurchaseReader>()
        .Right(Read, "purchasing.Right.Read", RightLevel.Viewer)
        .Right(Write, "purchasing.Right.Write", RightLevel.Staff)
        .Right(Receive, "purchasing.Right.Receive", RightLevel.Staff)
        .Right(Delete, "purchasing.Right.Delete", RightLevel.Staff)
        .Right(Export, "purchasing.Right.Export", RightLevel.Staff)
        .Right(Conditions, "purchasing.Right.Conditions", RightLevel.Manager)
        .Feature(OrdersFeature)
        .Event<ConditionChangedEvent>(PurchasingEvents.ConditionChanged, 1, "purchasing.Event.ConditionChanged", Read)
        .On<GoneHandler>(ItemDeletedEvent)
        .On<GoneHandler>(ContactDeletedEvent)
        .RecordTabs<ItemSourcesTab>()
        .RecordTabs<SupplierTab>()
        .ExportSource<ConditionExport>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new PurchasingContext(sp));
        services.AddScoped(sp => new ConditionService(sp.GetRequiredService<PurchasingContext>()));
        services.AddScoped(sp => new PurchaseReader(sp.GetRequiredService<PurchasingContext>(), sp.GetRequiredService<ConditionService>()));
        services.AddScoped(sp => new GoneHandler(sp.GetRequiredService<ConditionService>()));
        services.AddList(ConditionList.Id, "/purchasing/Conditions", (sp, ct) => sp.GetRequiredService<ConditionService>().ListDefinitionAsync(ct));
        services.AddChangeRecords<ConditionChangeRecords>();
        services.AddChangeRecords<SupplierChangeRecords>();
    }
}
