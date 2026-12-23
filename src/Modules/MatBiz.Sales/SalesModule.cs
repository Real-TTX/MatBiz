using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Sales.Business;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sales;

/// <summary>
/// Quotes and orders (id <c>sales</c>, V-06): two document types of the document core, their rules, what follows from their transitions and the
/// one way from a quote to an order. The module keeps no table of its own; whoever wants to read its documents asks <c>IDocuments</c> with
/// <see cref="SalesDocuments.Quote"/> or <see cref="SalesDocuments.Order"/>.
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
    internal const string QuoteIcon = "file-text";

    /// <summary>The icon of an order.</summary>
    internal const string OrderIcon = "clipboard";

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
        .Menu(
            new MenuEntry("sales.Menu.Quotes", QuotePages, QuoteIcon, QuotesRead, Order: 12),
            new MenuEntry("sales.Menu.Orders", OrderPages, OrderIcon, OrdersRead, Order: 14))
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
        .Event<SalesDocumentEvent>(SalesEvents.QuoteSent, 1, "sales.Event.QuoteSent")
        .Event<SalesDocumentEvent>(SalesEvents.QuoteAccepted, 1, "sales.Event.QuoteAccepted")
        .Event<SalesDocumentEvent>(SalesEvents.QuoteRejected, 1, "sales.Event.QuoteRejected")
        .Event<SalesDocumentEvent>(SalesEvents.OrderConfirmed, 1, "sales.Event.OrderConfirmed")
        .Event<SalesDocumentEvent>(SalesEvents.OrderCompleted, 1, "sales.Event.OrderCompleted")
        .Event<SalesDocumentEvent>(SalesEvents.OrderCancelled, 1, "sales.Event.OrderCancelled")
        .DocumentType<SalesHandler>(Quote)
        .DocumentType<SalesHandler>(SalesOrder)
        .DocumentValidator<SalesValidator>()
        .RecordType(SalesDocuments.Quote, "sales.Record.Quote", QuoteIcon, QuotePages + "/Details?id={id}", QuotesRead)
        .RecordSource<QuoteSource>()
        .RecordType(SalesDocuments.Order, "sales.Record.Order", OrderIcon, OrderPages + "/Details?id={id}", OrdersRead)
        .RecordSource<OrderSource>()
        .RecordTabs<ContactSalesTab>()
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
            new(OrderStates.Completed, DocumentPhase.Issued, "sales.State.Completed", DocumentTone.Success),
            new(OrderStates.Cancelled, DocumentPhase.Cancelled, "sales.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(OrderActions.Confirm, OrderStates.Open, OrderStates.Confirmed, DocumentEffect.Issue, LabelKey: "sales.Action.Confirm"),
            new(OrderActions.Complete, OrderStates.Confirmed, OrderStates.Completed, LabelKey: "sales.Action.Complete"),
            new(OrderActions.Cancel, OrderStates.Open, OrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "sales.Action.Cancel"),
            new(OrderActions.Cancel, OrderStates.Confirmed, OrderStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "sales.Action.Cancel"),
        ],
        CancelledState = OrderStates.Cancelled,
        Predecessors = [SalesDocuments.Quote],
        Fields = [new DocumentFieldDefinition(SalesDocuments.DeliveryDate, DocumentFieldType.Date, false, "sales.Field.DeliveryDate")],
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.CustomerNumber, PrintFacts.FieldPrefix + SalesDocuments.DeliveryDate, PrintFacts.Reference],
        HasSupplyDate = false,
        HasValidUntil = false,
        HasDueDate = false,
        RecordType = SalesDocuments.Order,
        ReadPermission = OrdersRead,
        WritePermission = OrdersWrite,
        IssuePermission = OrdersIssue,
        DeletePermission = OrdersWrite,
        PagePath = OrderPages,
    };

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddDocumentList(SalesDocuments.Quote, QuotePages);
        services.AddDocumentList(SalesDocuments.Order, OrderPages);
        services.AddScoped(sp => new SalesDefaults(sp.GetRequiredService<IModuleSettings<SalesModule>>()));
        services.AddScoped(sp => new SalesService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IDocuments>()));
        services.AddScoped(sp => new OpenQuotesTile(sp.GetRequiredService<SalesService>()));
        services.AddTodoSource<SalesTodoSource>();
        services.AddMenuBadge<QuotesBadge>();
        services.AddMenuBadge<OrdersBadge>();
        services.AddAttachmentAccess<QuoteAttachments>();
        services.AddAttachmentAccess<OrderAttachments>();
        services.AddDemoData<SalesDemo>();
    }

    private const string QuotePages = "/sales/Quotes";

    private const string OrderPages = "/sales/Orders";

    private const string CustomerRole = "customer";

    private const int TextLength = 2000;
}
