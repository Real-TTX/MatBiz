using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Settings;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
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

    /// <summary>The text above the lines of a new order.</summary>
    public const string OrderIntro = "purchasing.orderIntro";

    /// <summary>The text below the lines of a new order.</summary>
    public const string OrderClosing = "purchasing.orderClosing";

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
    public const string OrderIcon = "export";

    /// <summary>The icon of a goods receipt.</summary>
    public const string ReceiptIcon = "download";

    /// <summary>The page of whoever books goods in (<c>?id=</c> an order).</summary>
    public const string ReceivePage = "/purchasing/Receive";

    private const string OrderPages = "/purchasing";

    private const string ReceiptPages = "/purchasing/Receipts";

    private const string SupplierRole = "supplier";

    private const int TextLength = 4000;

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
        .Menu(
            new MenuEntry("purchasing.Menu.Orders", OrderPages, OrderIcon, Read, Order: 40),
            new MenuEntry("purchasing.Menu.Receive", ReceivePage, ReceiptIcon, Receive, Order: 42))
        .Create("purchasing.New.Order", OrderPages + "/Edit", OrderIcon, Write, order: 60)
        .Setting(new SettingDefinition(DeliveryAddressKey, "purchasing.Setting.DeliveryAddress", SettingType.Textarea) { Max = 300, HintKey = "purchasing.Setting.DeliveryAddress.Hint" })
        .Setting(new SettingDefinition(AllowOverDelivery, "purchasing.Setting.AllowOverDelivery", SettingType.Bool) { Default = "false" })
        .Setting(new SettingDefinition(OrderIntro, "purchasing.Setting.OrderIntro", SettingType.Textarea) { Max = TextLength, Group = "purchasing.Setting.Group.Texts" })
        .Setting(new SettingDefinition(OrderClosing, "purchasing.Setting.OrderClosing", SettingType.Textarea) { Max = TextLength, Group = "purchasing.Setting.Group.Texts" })
        .Event<PurchaseOrderEvent>(PurchasingEvents.OrderPlaced, 1, "purchasing.Event.OrderPlaced", Read)
        .Event<PurchaseOrderEvent>(PurchasingEvents.OrderCancelled, 1, "purchasing.Event.OrderCancelled", Read)
        .Event<GoodsReceivedEvent>(PurchasingEvents.GoodsReceived, 1, "purchasing.Event.GoodsReceived", Read)
        .Event<GoodsReversedEvent>(PurchasingEvents.GoodsReversed, 1, "purchasing.Event.GoodsReversed", Receive)
        .Event<ConditionChangedEvent>(PurchasingEvents.ConditionChanged, 1, "purchasing.Event.ConditionChanged", Read)
        .DocumentType<PurchasingHandler>(PurchaseOrder)
        .DocumentType<PurchasingHandler>(GoodsReceipt)
        .DocumentMailTemplate(PurchasingDocuments.Order, "purchasing.Mail.Order")
        .DocumentValidator<PurchasingValidator>()
        .PriceSource<ConditionPrices>()
        .PrintCustomizer<OrderPaper>()
        .PrintCustomizer<ReceiptPaper>()
        .RecordType(PurchasingDocuments.Order, "purchasing.Record.Order", OrderIcon, OrderPages + "/Details?id={id}", Read, decideRight: Receive)
        .RecordSource<PurchaseOrderSource>()
        .RecordType(PurchasingDocuments.Receipt, "purchasing.Record.Receipt", ReceiptIcon, ReceiptPages + "/Details?id={id}", Receive)
        .RecordSource<ReceiptSource>()
        .On<GoneHandler>(ItemDeletedEvent)
        .On<GoneHandler>(ContactDeletedEvent)
        .RecordTabs<ItemSourcesTab>()
        .RecordTabs<SupplierTab>()
        .RecordTabs<OrderReceiptsTab>()
        .ExportSource<ConditionExport>()
        .ExportSource<PurchaseOrderExport>();

    /// <summary>
    /// The document type of an order: numbered and fixed when it is placed. Its goods receipts move it on; cancelling one of which something came closes
    /// the rest.
    /// </summary>
    public static DocumentTypeDefinition PurchaseOrder { get; } = new()
    {
        Id = PurchasingDocuments.Order,
        ApiSegment = "orders",
        NameKey = "purchasing.Order",
        TitleKey = "purchasing.Order",
        ContactRole = SupplierRole,
        NumberRange = PurchasingDocuments.Order,
        DefaultPattern = "B-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        Direction = TaxDirection.Input,
        States =
        [
            new(PurchaseOrderStates.Draft, DocumentPhase.Draft, "purchasing.State.Draft"),
            new(PurchaseOrderStates.Ordered, DocumentPhase.Issued, "purchasing.State.Ordered", DocumentTone.Info),
            new(PurchaseOrderStates.PartiallyReceived, DocumentPhase.Issued, "purchasing.State.PartiallyReceived", DocumentTone.Warning),
            new(PurchaseOrderStates.Received, DocumentPhase.Issued, "purchasing.State.Received", DocumentTone.Success),
            new(PurchaseOrderStates.Cancelled, DocumentPhase.Cancelled, "purchasing.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(PurchaseOrderActions.Place, PurchaseOrderStates.Draft, PurchaseOrderStates.Ordered, DocumentEffect.Issue, LabelKey: "purchasing.Action.Place"),
            new(PurchaseOrderActions.Cancel, PurchaseOrderStates.Ordered, PurchaseOrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "purchasing.Action.Cancel"),
            new(PurchaseOrderActions.Cancel, PurchaseOrderStates.PartiallyReceived, PurchaseOrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "purchasing.Action.CancelRest"),
        ],
        CancelledState = PurchaseOrderStates.Cancelled,
        Fields =
        [
            new DocumentFieldDefinition(PurchasingDocuments.ExpectedDate, DocumentFieldType.Date, false, "purchasing.Field.ExpectedDate", OnlyThisDocument: true),
            new DocumentFieldDefinition(PurchasingDocuments.SupplierReference, DocumentFieldType.Text, false, "purchasing.Field.SupplierReference", OnlyThisDocument: true),
            new DocumentFieldDefinition(PurchasingDocuments.CustomerAccount, DocumentFieldType.Text, false, "purchasing.Field.CustomerAccount"),
            new DocumentFieldDefinition(PurchasingDocuments.DeliveryAddress, DocumentFieldType.Text, false, "purchasing.Field.DeliveryAddress"),
        ],
        LineFields = [new DocumentFieldDefinition(PurchasingDocuments.SupplierSku, DocumentFieldType.Text, false, "purchasing.Column.SupplierSku")],
        Facts =
        [
            PrintFacts.Number, PrintFacts.Date, PrintFacts.FieldPrefix + PurchasingDocuments.CustomerAccount, PrintFacts.FieldPrefix + PurchasingDocuments.ExpectedDate,
            PrintFacts.FieldPrefix + PurchasingDocuments.SupplierReference, PrintFacts.Reference,
        ],
        HasSupplyDate = false,
        HasValidUntil = false,
        HasDueDate = false,
        MailTemplate = PurchasingDocuments.Order,
        RecordType = PurchasingDocuments.Order,
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Write,
        DeletePermission = Delete,
        PagePath = OrderPages,
    };

    /// <summary>
    /// The document type of a goods receipt: made from one order, numbered when it is booked, without prices for everybody. The day the goods came is the
    /// date of supply of the core.
    /// </summary>
    public static DocumentTypeDefinition GoodsReceipt { get; } = new()
    {
        Id = PurchasingDocuments.Receipt,
        ApiSegment = "receipts",
        NameKey = "purchasing.Receipt",
        TitleKey = "purchasing.Receipt",
        ContactRole = SupplierRole,
        NumberRange = PurchasingDocuments.Receipt,
        DefaultPattern = "WE-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        Direction = TaxDirection.Input,
        ShowPrices = false,
        MovesGoods = true,
        OnlyFromSource = true,
        AllowOverSetting = AllowOverDelivery,
        States =
        [
            new(ReceiptStates.Draft, DocumentPhase.Draft, "purchasing.State.Draft"),
            new(ReceiptStates.Booked, DocumentPhase.Issued, "purchasing.State.Booked", DocumentTone.Success),
            new(ReceiptStates.Reversed, DocumentPhase.Cancelled, "purchasing.State.Reversed", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(ReceiptActions.Book, ReceiptStates.Draft, ReceiptStates.Booked, DocumentEffect.Issue, LabelKey: "purchasing.Action.Book"),
            new(ReceiptActions.Reverse, ReceiptStates.Booked, ReceiptStates.Reversed, DocumentEffect.Cancel, RequiresReason: true, Permission: Receive, LabelKey: "purchasing.Action.Reverse"),
        ],
        CancelledState = ReceiptStates.Reversed,
        Predecessors = [PurchasingDocuments.Order],
        Fields =
        [
            new DocumentFieldDefinition(PurchasingDocuments.DeliveryNote, DocumentFieldType.Text, false, "purchasing.Field.DeliveryNote"),
            new DocumentFieldDefinition(PurchasingDocuments.Location, DocumentFieldType.Text, false, "purchasing.Field.Location"),
        ],
        Facts = [PrintFacts.Number, PrintFacts.SupplyDate, PrintFacts.Source, PrintFacts.FieldPrefix + PurchasingDocuments.DeliveryNote],
        SupplyDateAtIssue = true,
        HasValidUntil = false,
        HasDueDate = false,
        RecordType = PurchasingDocuments.Receipt,
        ReadPermission = Receive,
        WritePermission = Receive,
        IssuePermission = Receive,
        DeletePermission = Receive,
        PagePath = ReceiptPages,
    };

    /// <summary>The text key of a state of an order or a goods receipt.</summary>
    internal static string StateKey(string state) =>
        PurchaseOrder.States.Concat(GoodsReceipt.States).FirstOrDefault(s => s.Key == state)?.LabelKey ?? "purchasing.State.Draft";

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new PurchasingContext(sp));
        services.AddScoped(sp => new ConditionService(sp.GetRequiredService<PurchasingContext>()));
        services.AddScoped(sp => new PurchaseReader(sp.GetRequiredService<PurchasingContext>(), sp.GetRequiredService<ConditionService>()));
        services.AddScoped(sp => new GoneHandler(sp.GetRequiredService<ConditionService>()));
        services.AddScoped(sp => new ReceiptService(sp.GetRequiredService<PurchasingContext>()));
        services.AddDemoData<PurchasingDemo>();
        services.AddScoped(sp => new ReorderService(sp.GetRequiredService<PurchasingContext>(), sp.GetRequiredService<ConditionService>(), sp.GetRequiredService<PurchaseReader>()));
        services.AddScoped(sp => new PurchasingDefaults(sp.GetRequiredService<IModuleSettings<PurchasingModule>>()));
        services.AddDocumentList(PurchasingDocuments.Order, OrderPages);
        services.AddDocumentList(PurchasingDocuments.Receipt, ReceiptPages);
        services.AddTodoSource<ExpectedTodoSource>();
        services.AddMenuBadge<ExpectedBadge>();
        services.AddAttachmentAccess<PurchaseOrderAttachments>();
        services.AddAttachmentAccess<ReceiptAttachments>();
        services.AddList(ConditionList.Id, "/purchasing/Conditions", (sp, ct) => sp.GetRequiredService<ConditionService>().ListDefinitionAsync(ct));
        services.AddChangeRecords<ConditionChangeRecords>();
        services.AddChangeRecords<SupplierChangeRecords>();
    }
}
