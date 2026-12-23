using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Sales.Business;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sales;

/// <summary>
/// Quotes and orders (id <c>sales</c>, V-06) and delivery notes (W-02): three document types of the document core, their rules, what follows from their
/// transitions, the one way from a quote to an order and the one from an order to its deliveries. The module keeps no table of its own; whoever wants to
/// read its documents asks <c>IDocuments</c> with <see cref="SalesDocuments.Quote"/>, <see cref="SalesDocuments.Order"/> or <see cref="SalesDocuments.Delivery"/>.
/// </summary>
public sealed class SalesModule : BizModule
{
    /// <summary>Reading quotes (every default role).</summary>
    public const string QuotesRead = "sales.quotes.read";

    /// <summary>Writing quotes, taking down the customer's answer, deleting drafts.</summary>
    public const string QuotesWrite = "sales.quotes.write";

    /// <summary>Sending quotes: the step that fixes them.</summary>
    public const string QuotesIssue = "sales.quotes.issue";

    /// <summary>Reading orders (every default role).</summary>
    public const string OrdersRead = "sales.orders.read";

    /// <summary>Writing, completing and cancelling orders, deleting drafts.</summary>
    public const string OrdersWrite = "sales.orders.write";

    /// <summary>Confirming orders: the step that fixes them.</summary>
    public const string OrdersIssue = "sales.orders.issue";

    /// <summary>Reading delivery notes (every default role); it shows no price.</summary>
    public const string DeliveriesRead = "sales.deliveries.read";

    /// <summary>Writing delivery notes from orders and deleting drafts.</summary>
    public const string DeliveriesWrite = "sales.deliveries.write";

    /// <summary>Issuing and cancelling delivery notes: the steps the stock follows.</summary>
    public const string DeliveriesIssue = "sales.deliveries.issue";

    /// <summary>Whether a delivery note may have more than is open on the order.</summary>
    public const string DeliveryAllowOver = "sales.delivery.allowOver";

    /// <summary>Whether the paper of a delivery note shows prices, to whoever may read orders.</summary>
    public const string DeliveryShowPrices = "sales.delivery.showPrices";

    /// <summary>When a delivery note takes its number (<see cref="NumberAt"/>).</summary>
    public const string DeliveryNumberAt = "sales.delivery.numberAt";

    /// <summary>How many days a new quote holds.</summary>
    public const string QuoteValidDays = "sales.quoteValidDays";

    /// <summary>Whether new quotes and orders are net or gross.</summary>
    public const string PriceModeKey = "sales.priceMode";

    /// <summary>The text before the lines of a new quote.</summary>
    public const string QuoteIntro = "sales.quoteIntro";

    /// <summary>The text after the lines of a new quote.</summary>
    public const string QuoteClosing = "sales.quoteClosing";

    /// <summary>The text before the lines of a new order.</summary>
    public const string OrderIntro = "sales.orderIntro";

    /// <summary>The text after the lines of a new order.</summary>
    public const string OrderClosing = "sales.orderClosing";

    /// <summary>The days a new quote holds when nobody set others.</summary>
    public const int DefaultValidDays = 30;

    /// <summary>The icon of a quote.</summary>
    public const string QuoteIcon = "file-text";

    /// <summary>The icon of an order.</summary>
    public const string OrderIcon = "clipboard";

    /// <summary>The icon of a delivery note.</summary>
    public const string DeliveryIcon = "route";

    public override string Id => ModuleIds.Sales;

    public override string Icon => OrderIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 20;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts, ModuleIds.Items];

    public override void Describe(ModuleBuilder module) => module
        .Right(QuotesRead, "sales.Right.QuotesRead", RightLevel.Viewer)
        .Right(QuotesWrite, "sales.Right.QuotesWrite", RightLevel.Staff)
        .Right(QuotesIssue, "sales.Right.QuotesIssue", RightLevel.Staff)
        .Right(OrdersRead, "sales.Right.OrdersRead", RightLevel.Viewer)
        .Right(OrdersWrite, "sales.Right.OrdersWrite", RightLevel.Staff)
        .Right(OrdersIssue, "sales.Right.OrdersIssue", RightLevel.Staff)
        .Right(DeliveriesRead, "sales.Right.DeliveriesRead", RightLevel.Viewer)
        .Right(DeliveriesWrite, "sales.Right.DeliveriesWrite", RightLevel.Staff)
        .Right(DeliveriesIssue, "sales.Right.DeliveriesIssue", RightLevel.Staff)
        .Menu(
            new MenuEntry("sales.Menu.Quotes", QuotePages, QuoteIcon, QuotesRead, Order: 12),
            new MenuEntry("sales.Menu.Orders", OrderPages, OrderIcon, OrdersRead, Order: 14),
            new MenuEntry("sales.Menu.Deliveries", DeliveryPages, DeliveryIcon, DeliveriesRead, Order: 15))
        .Create("sales.New.Quote", QuotePages + "/Edit", QuoteIcon, QuotesWrite, order: 20)
        .Create("sales.New.Order", OrderPages + "/Edit", OrderIcon, OrdersWrite, order: 30)
        .Setting(new SettingDefinition(QuoteValidDays, "sales.Setting.QuoteValidDays", SettingType.Number)
        {
            Default = "30", Min = 1, Max = 365, HintKey = "sales.Setting.QuoteValidDays.Hint",
        })
        .Setting(new SettingDefinition(PriceModeKey, "sales.Setting.PriceMode", SettingType.Select)
        {
            Default = nameof(PriceMode.Net),
            Options = [new SettingOption(nameof(PriceMode.Net), "sales.Setting.PriceMode.Net"), new SettingOption(nameof(PriceMode.Gross), "sales.Setting.PriceMode.Gross")],
        })
        .Setting(new SettingDefinition(QuoteIntro, "sales.Setting.QuoteIntro", SettingType.Textarea) { Max = TextLength, Group = "sales.Setting.Group.Quote" })
        .Setting(new SettingDefinition(QuoteClosing, "sales.Setting.QuoteClosing", SettingType.Textarea) { Max = TextLength, Group = "sales.Setting.Group.Quote" })
        .Setting(new SettingDefinition(OrderIntro, "sales.Setting.OrderIntro", SettingType.Textarea) { Max = TextLength, Group = "sales.Setting.Group.Order" })
        .Setting(new SettingDefinition(OrderClosing, "sales.Setting.OrderClosing", SettingType.Textarea) { Max = TextLength, Group = "sales.Setting.Group.Order" })
        .Setting(new SettingDefinition(DeliveryNumberAt, "sales.Setting.DeliveryNumberAt", SettingType.Select)
        {
            Default = nameof(NumberAt.Issued),
            Options = [new SettingOption(nameof(NumberAt.Issued), "sales.Setting.DeliveryNumberAt.Issued"), new SettingOption(nameof(NumberAt.Created), "sales.Setting.DeliveryNumberAt.Created")],
            HintKey = "sales.Setting.DeliveryNumberAt.Hint",
            Group = "sales.Setting.Group.Delivery",
        })
        .Setting(new SettingDefinition(DeliveryAllowOver, "sales.Setting.DeliveryAllowOver", SettingType.Bool) { Default = "false", Group = "sales.Setting.Group.Delivery" })
        .Setting(new SettingDefinition(DeliveryShowPrices, "sales.Setting.DeliveryShowPrices", SettingType.Bool)
        {
            Default = "false", HintKey = "sales.Setting.DeliveryShowPrices.Hint", Group = "sales.Setting.Group.Delivery",
        })
        .Event<SalesDocumentEvent>(SalesEvents.QuoteSent, 1, "sales.Event.QuoteSent")
        .Event<SalesDocumentEvent>(SalesEvents.QuoteAccepted, 1, "sales.Event.QuoteAccepted")
        .Event<SalesDocumentEvent>(SalesEvents.QuoteRejected, 1, "sales.Event.QuoteRejected")
        .Event<SalesDocumentEvent>(SalesEvents.OrderConfirmed, 1, "sales.Event.OrderConfirmed")
        .Event<SalesDocumentEvent>(SalesEvents.OrderCompleted, 1, "sales.Event.OrderCompleted")
        .Event<SalesDocumentEvent>(SalesEvents.OrderCancelled, 1, "sales.Event.OrderCancelled")
        .Event<DeliveryIssuedEvent>(SalesEvents.DeliveryIssued, 1, "sales.Event.DeliveryIssued")
        .Event<DeliveryCancelledEvent>(SalesEvents.DeliveryCancelled, 1, "sales.Event.DeliveryCancelled")
        .DocumentType<SalesHandler>(Quote)
        .DocumentType<SalesHandler>(SalesOrder)
        .DocumentType<SalesHandler>(Delivery)
        .DocumentMailTemplate(SalesDocuments.Quote, "sales.Mail.Quote")
        .DocumentMailTemplate(SalesDocuments.Order, "sales.Mail.Order")
        .DocumentMailTemplate(SalesDocuments.Delivery, "sales.Mail.Delivery")
        .DocumentValidator<SalesValidator>()
        .PrintCustomizer<DeliveryPaper>()
        .RecordType(SalesDocuments.Quote, "sales.Record.Quote", QuoteIcon, QuotePages + "/Details?id={id}", QuotesRead)
        .RecordSource<QuoteSource>()
        .RecordType(SalesDocuments.Order, "sales.Record.Order", OrderIcon, OrderPages + "/Details?id={id}", OrdersRead)
        .RecordSource<OrderSource>()
        .RecordType(SalesDocuments.Delivery, "sales.Record.Delivery", DeliveryIcon, DeliveryPages + "/Details?id={id}", DeliveriesRead)
        .RecordSource<DeliverySource>()
        .RecordTabs<ContactSalesTab>()
        .RecordTabs<OrderDeliveriesTab>()
        .Tile<OpenQuotesTile>();

    /// <summary>The document type of a quote: numbered as a draft, fixed when it is sent; the customer's answer is its last state.</summary>
    public static DocumentTypeDefinition Quote { get; } = new()
    {
        Id = SalesDocuments.Quote,
        ApiSegment = "quotes",
        NameKey = "sales.Quote",
        TitleKey = "sales.Quote",
        ContactRole = CustomerRole,
        NumberRange = SalesDocuments.Quote,
        DefaultPattern = "AN-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Created,
        States =
        [
            new(QuoteStates.Draft, DocumentPhase.Draft, "sales.State.Draft"),
            new(QuoteStates.Sent, DocumentPhase.Issued, "sales.State.Sent", DocumentTone.Info),
            new(QuoteStates.Accepted, DocumentPhase.Issued, "sales.State.Accepted", DocumentTone.Success),
            new(QuoteStates.Rejected, DocumentPhase.Issued, "sales.State.Rejected", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(QuoteActions.Send, QuoteStates.Draft, QuoteStates.Sent, DocumentEffect.Issue, LabelKey: "sales.Action.Send"),
            new(QuoteActions.Accept, QuoteStates.Sent, QuoteStates.Accepted, LabelKey: "sales.Action.Accept"),
            new(QuoteActions.Reject, QuoteStates.Sent, QuoteStates.Rejected, LabelKey: "sales.Action.Reject", OffersReason: true),
        ],
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.CustomerNumber, PrintFacts.ValidUntil, PrintFacts.Reference],
        HasSupplyDate = false,
        HasDueDate = false,
        MailTemplate = SalesDocuments.Quote,
        RecordType = SalesDocuments.Quote,
        ReadPermission = QuotesRead,
        WritePermission = QuotesWrite,
        IssuePermission = QuotesIssue,
        DeletePermission = QuotesWrite,
        PagePath = QuotePages,
    };

    /// <summary>The document type of an order: numbered as a draft, fixed when it is confirmed, made from a quote or on its own.</summary>
    public static DocumentTypeDefinition SalesOrder { get; } = new()
    {
        Id = SalesDocuments.Order,
        ApiSegment = "orders",
        NameKey = "sales.Order",
        TitleKey = "sales.Order",
        ContactRole = CustomerRole,
        NumberRange = SalesDocuments.Order,
        DefaultPattern = "AU-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Created,
        States =
        [
            new(OrderStates.Open, DocumentPhase.Draft, "sales.State.Open"),
            new(OrderStates.Confirmed, DocumentPhase.Issued, "sales.State.Confirmed", DocumentTone.Info),
            new(OrderStates.PartlyDelivered, DocumentPhase.Issued, "sales.State.PartlyDelivered", DocumentTone.Warning),
            new(OrderStates.Delivered, DocumentPhase.Issued, "sales.State.Delivered", DocumentTone.Success),
            new(OrderStates.Completed, DocumentPhase.Issued, "sales.State.Completed", DocumentTone.Success),
            new(OrderStates.Cancelled, DocumentPhase.Cancelled, "sales.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(OrderActions.Confirm, OrderStates.Open, OrderStates.Confirmed, DocumentEffect.Issue, LabelKey: "sales.Action.Confirm"),
            new(OrderActions.Complete, OrderStates.Confirmed, OrderStates.Completed, LabelKey: "sales.Action.Complete"),
            new(OrderActions.Complete, OrderStates.PartlyDelivered, OrderStates.Completed, LabelKey: "sales.Action.Complete"),
            new(OrderActions.Complete, OrderStates.Delivered, OrderStates.Completed, LabelKey: "sales.Action.Complete"),
            new(OrderActions.Cancel, OrderStates.Open, OrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "sales.Action.Cancel"),
            new(OrderActions.Cancel, OrderStates.Confirmed, OrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "sales.Action.Cancel"),
        ],
        CancelledState = OrderStates.Cancelled,
        Predecessors = [SalesDocuments.Quote],
        Fields = [new DocumentFieldDefinition(SalesDocuments.DeliveryDate, DocumentFieldType.Date, false, "sales.Field.DeliveryDate", OnlyThisDocument: true)],
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.CustomerNumber, PrintFacts.FieldPrefix + SalesDocuments.DeliveryDate, PrintFacts.Reference],
        HasSupplyDate = false,
        HasValidUntil = false,
        HasDueDate = false,
        MailTemplate = SalesDocuments.Order,
        RecordType = SalesDocuments.Order,
        ReadPermission = OrdersRead,
        WritePermission = OrdersWrite,
        IssuePermission = OrdersIssue,
        DeletePermission = OrdersWrite,
        PagePath = OrderPages,
    };

    /// <summary>
    /// The document type of a delivery note (W-02): made from one order, numbered at the issue without gaps (or as a draft, <see cref="DeliveryNumberAt"/>),
    /// without prices for everybody. Its day of delivery is the date of supply of the core, so the invoice made from it names it.
    /// </summary>
    public static DocumentTypeDefinition Delivery { get; } = new()
    {
        Id = SalesDocuments.Delivery,
        ApiSegment = "deliveries",
        NameKey = "sales.Delivery",
        TitleKey = "sales.Delivery",
        ContactRole = CustomerRole,
        NumberRange = SalesDocuments.Delivery,
        DefaultPattern = "LS-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        NumberAtSetting = DeliveryNumberAt,
        ShowPrices = false,
        PaperPricesSetting = DeliveryShowPrices,
        PaperPricesPermission = OrdersRead,
        MovesGoods = true,
        OnlyFromSource = true,
        AllowOverSetting = DeliveryAllowOver,
        States =
        [
            new(DeliveryStates.Draft, DocumentPhase.Draft, "sales.State.Draft"),
            new(DeliveryStates.Issued, DocumentPhase.Issued, "sales.State.DeliveryIssued", DocumentTone.Success),
            new(DeliveryStates.Cancelled, DocumentPhase.Cancelled, "sales.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(DeliveryActions.Issue, DeliveryStates.Draft, DeliveryStates.Issued, DocumentEffect.Issue, LabelKey: "sales.Action.IssueDelivery"),
            new(DeliveryActions.Cancel, DeliveryStates.Issued, DeliveryStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, Permission: DeliveriesIssue, LabelKey: "sales.Action.CancelDelivery"),
        ],
        CancelledState = DeliveryStates.Cancelled,
        Predecessors = [SalesDocuments.Order],
        Fields =
        [
            new DocumentFieldDefinition(SalesDocuments.ShippingMethod, DocumentFieldType.Text, false, "sales.Field.ShippingMethod"),
            new DocumentFieldDefinition(SalesDocuments.TrackingNumber, DocumentFieldType.Text, false, "sales.Field.TrackingNumber"),
            new DocumentFieldDefinition(SalesDocuments.Packages, DocumentFieldType.Number, false, "sales.Field.Packages"),
            new DocumentFieldDefinition(SalesDocuments.Weight, DocumentFieldType.Number, false, "sales.Field.Weight"),
        ],
        Facts =
        [
            PrintFacts.Number, PrintFacts.Date, PrintFacts.CustomerNumber, PrintFacts.Source, PrintFacts.SupplyDate, PrintFacts.FieldPrefix + SalesDocuments.ShippingMethod,
            PrintFacts.FieldPrefix + SalesDocuments.TrackingNumber, PrintFacts.FieldPrefix + SalesDocuments.Packages, PrintFacts.FieldPrefix + SalesDocuments.Weight, PrintFacts.Reference,
        ],
        SupplyDateAtIssue = true,
        HasValidUntil = false,
        HasDueDate = false,
        MailTemplate = SalesDocuments.Delivery,
        RecordType = SalesDocuments.Delivery,
        ReadPermission = DeliveriesRead,
        WritePermission = DeliveriesWrite,
        IssuePermission = DeliveriesIssue,
        DeletePermission = DeliveriesWrite,
        PagePath = DeliveryPages,
    };

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddDocumentList(SalesDocuments.Quote, QuotePages);
        services.AddDocumentList(SalesDocuments.Order, OrderPages);
        services.AddDocumentList(SalesDocuments.Delivery, DeliveryPages, DeliveryFilters);
        services.AddScoped(sp => new SalesDefaults(sp.GetRequiredService<IModuleSettings<SalesModule>>()));
        services.AddScoped(sp => new SalesService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IDocuments>()));
        services.AddScoped(sp => new DeliveryService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IDocuments>(), sp.GetRequiredService<IDocumentOutput>()));
        services.AddScoped(sp => new OpenQuotesTile(sp.GetRequiredService<SalesService>()));
        services.AddTodoSource<SalesTodoSource>();
        services.AddMenuBadge<QuotesBadge>();
        services.AddMenuBadge<OrdersBadge>();
        services.AddAttachmentAccess<QuoteAttachments>();
        services.AddAttachmentAccess<OrderAttachments>();
        services.AddAttachmentAccess<DeliveryAttachments>();
        services.AddDemoData<SalesDemo>();
    }

    private const string QuotePages = "/sales/Quotes";

    /// <summary>The filter "Nicht berechnet" of the delivery notes: something of them is on no invoice yet. Only for whoever may read invoices.</summary>
    public static IReadOnlyList<FilterDefinitionDto> DeliveryFilters(IReadOnlyList<DocumentTypeDto> types, string language)
    {
        ArgumentNullException.ThrowIfNull(types);
        return types.Any(t => t.Id == InvoicingDocuments.Invoice)
            ? [new(DocumentLists.OpenFilter, Text.In(language, "sales.Deliveries.Filter.Invoice"), [new FilterOptionDto(InvoicingDocuments.Invoice, Text.In(language, "sales.Deliveries.Filter.Invoice.Open"))])]
            : [];
    }

    private const string OrderPages = "/sales/Orders";

    private const string DeliveryPages = "/sales/Deliveries";

    private const string CustomerRole = "customer";

    private const int TextLength = 2000;
}
