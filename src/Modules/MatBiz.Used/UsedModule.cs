using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Used;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using MatBiz.Used.Business;
using MatBiz.Used.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Used;

/// <summary>
/// Used goods (id <c>used</c>, E-01): items with a condition that may be single pieces, purchase vouchers, and sales under the margin scheme (§ 25a UStG) with the margin
/// of every piece. Other modules read it through <see cref="IUsedItemReader"/> and <see cref="IMarginReader"/>.
/// </summary>
public sealed class UsedModule : BizModule
{
    /// <summary>What the seller declares on a new voucher.</summary>
    public const string VoucherTextKey = "used.voucherText";

    /// <summary>Whether an item under the margin scheme needs a voucher before its invoice is issued.</summary>
    public const string RequireVoucherKey = "used.requireVoucher";

    /// <summary>What clients ask for: the pieces and their vouchers.</summary>
    public const string ItemsFeature = "used.items";

    /// <summary>What clients ask for: the margins.</summary>
    public const string MarginsFeature = "used.margins";

    /// <summary>The icon of the module and of a piece.</summary>
    public const string PieceIcon = "restore";

    /// <summary>The icon of a voucher.</summary>
    public const string VoucherIcon = "archive";

    /// <summary>The icon of the margins.</summary>
    public const string MarginIcon = "calculator";

    /// <summary>The list of the pieces.</summary>
    public const string Pages = "/used";

    /// <summary>The tab at an item (<c>?id=</c>).</summary>
    public const string ItemPage = Pages + "/Item";

    /// <summary>The form of a piece (<c>?id=</c> the item).</summary>
    public const string ItemEditPage = Pages + "/ItemEdit";

    /// <summary>The list of the vouchers (its editor <c>…/Edit</c>, its view <c>…/Details</c>).</summary>
    public const string VoucherPages = Pages + "/Vouchers";

    /// <summary>The margins of a period.</summary>
    public const string MarginPage = UsedNames.MarginPage;

    /// <summary>The purchase price of a sale without a margin (<c>?id=</c>).</summary>
    public const string GapPage = Pages + "/Gap";

    private const int TextLength = 1000;

    public override string Id => ModuleIds.Used;

    public override string Icon => PieceIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Goods;

    public override int Order => 38;

    public override IReadOnlyList<string> Requires => [ModuleIds.Items, ModuleIds.Invoicing];

    /// <summary>Quotes and orders come from sales, cash discounts from payments; the channels read the pieces.</summary>
    public override IReadOnlyList<string> Uses => [ModuleIds.Sales, ModuleIds.Payments, ModuleIds.Channels];

    public override void Describe(ModuleBuilder module) => module
        .Database<UsedDbContext>()
        .Provides<IUsedItemReader, UsedItemReader>()
        .Provides<IMarginReader, MarginReader>()
        .Right(UsedRights.Read, "used.Right.Read", RightLevel.Viewer)
        .Right(UsedRights.Write, "used.Right.Write", RightLevel.Staff)
        .Right(UsedRights.Margin, "used.Right.Margin", RightLevel.Manager)
        .Right(UsedRights.Voucher, "used.Right.Voucher", RightLevel.Manager, "used.Right.Voucher.Hint")
        .Feature(ItemsFeature)
        .Feature(MarginsFeature)
        .Menu(
            new MenuEntry("used.Menu.Items", Pages, PieceIcon, UsedRights.Read, Order: 50),
            new MenuEntry("used.Menu.Vouchers", VoucherPages, VoucherIcon, UsedRights.Margin, Order: 52),
            new MenuEntry("used.Menu.Margins", MarginPage, MarginIcon, UsedRights.Margin, Order: 54))
        .Create("used.New.Voucher", VoucherPages + "/Edit", VoucherIcon, UsedRights.Voucher, order: 70)
        .Setting(new SettingDefinition(RequireVoucherKey, "used.Setting.RequireVoucher", SettingType.Bool) { Default = "true", HintKey = "used.Setting.RequireVoucher.Hint" })
        .Setting(new SettingDefinition(VoucherTextKey, "used.Setting.VoucherText", SettingType.Textarea) { Max = TextLength, HintKey = "used.Setting.VoucherText.Hint" })
        .Lookup(
            UsedNames.ConditionLookup,
            "used.Lookup.Condition",
            new LookupSeed("neu", "used.Condition.New"),
            new LookupSeed("vorfuehr", "used.Condition.Demo"),
            new LookupSeed("b-ware", "used.Condition.BStock"),
            new LookupSeed("gebraucht", "used.Condition.Used"),
            new LookupSeed("defekt", "used.Condition.Defective"))
        .Event<UsedVoucherEvent>(UsedEvents.VoucherIssued, 1, "used.Event.VoucherIssued", UsedRights.Margin)
        .Event<UsedItemSoldEvent>(UsedEvents.ItemSold, 1, "used.Event.ItemSold", UsedScope.ReadInvoices)
        .On<MarginHandler>(InvoicingEvents.InvoiceIssued)
        .On<MarginHandler>(InvoicingEvents.CreditNoteIssued)
        .On<MarginHandler>(PaymentsEvents.PaymentRecorded)
        .On<MarginHandler>(PaymentsEvents.PaymentReversed)
        .On<MarginHandler>(UsedEvents.VoucherIssued)
        .DocumentType<VoucherHandler>(Voucher)
        .DocumentValidator<UsedDocumentValidator>()
        .DocumentIssueStep<UsedIssueStep>()
        .LineTaxCaseSource<MarginCaseSource>()
        .LineExtension<UsedLineExtension>()
        .PrintCustomizer<VoucherPaper>()
        .RecordType(UsedNames.ItemRecord, "used.Record.Item", PieceIcon, ItemPage + "?id={id}", UsedRights.Read)
        .RecordSource<UsedItemSource>()
        .RecordType(UsedDocuments.Voucher, "used.Record.Voucher", VoucherIcon, VoucherPages + "/Details?id={id}", UsedRights.Margin)
        .RecordSource<VoucherSource>()
        .RecordTabs<UsedItemTab>()
        .RecordActions<NewVoucherAction>()
        .ImportTarget<UsedItemImport>()
        .ExportSource<UsedItemExport>()
        .ExportSource<MarginExport>();

    /// <summary>The text key of the standard declaration of a seller.</summary>
    internal const string DeclarationText = "used.Paper.Declaration";

    /// <summary>
    /// The document type of a purchase voucher: what was bought, from whom and for how much, without input tax. It is numbered and gives the pieces their price when it is
    /// issued; cancelling takes both back. Anybody can sell a piece, most often a customer: the picker offers every contact.
    /// </summary>
    public static DocumentTypeDefinition Voucher { get; } = new()
    {
        Id = UsedDocuments.Voucher,
        ApiSegment = "vouchers",
        NameKey = "used.Voucher",
        TitleKey = "used.Voucher",
        NumberRange = UsedDocuments.Voucher,
        DefaultPattern = "AK-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        Direction = TaxDirection.Input,
        DefaultTaxCase = TaxCaseKeys.InputNone,
        States =
        [
            new(VoucherStates.Draft, DocumentPhase.Draft, "used.State.Draft"),
            new(VoucherStates.Issued, DocumentPhase.Issued, "used.State.Issued", DocumentTone.Success),
            new(VoucherStates.Cancelled, DocumentPhase.Cancelled, "used.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(VoucherActions.Issue, VoucherStates.Draft, VoucherStates.Issued, DocumentEffect.Issue, LabelKey: "used.Action.Issue"),
            new(VoucherActions.Cancel, VoucherStates.Issued, VoucherStates.Cancelled, DocumentEffect.Cancel, RequiresReason: true, LabelKey: "used.Action.Cancel"),
        ],
        CancelledState = VoucherStates.Cancelled,
        FinalWithPeriod = true,
        Fields =
        [
            new DocumentFieldDefinition(UsedDocuments.SellerIsPrivate, DocumentFieldType.Bool, false, "used.Field.SellerIsPrivate"),
            new DocumentFieldDefinition(UsedDocuments.Declaration, DocumentFieldType.Text, false, "used.Field.Declaration", Multiline: true, TextKey: DeclarationText),
        ],
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.FieldPrefix + UsedDocuments.SellerIsPrivate, PrintFacts.Reference],
        HasSupplyDate = false,
        HasValidUntil = false,
        HasDueDate = false,
        HasPaymentTerm = false,
        RecordType = UsedDocuments.Voucher,
        ReadPermission = UsedRights.Margin,
        AuditPrices = false,
        WritePermission = UsedRights.Voucher,
        IssuePermission = UsedRights.Voucher,
        DeletePermission = UsedRights.Voucher,
        PagePath = VoucherPages,
    };

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new UsedScope(sp));
        services.AddScoped(sp => new MarginBook(sp.GetRequiredService<UsedScope>()));
        services.AddScoped(sp => new UsedItemService(sp.GetRequiredService<UsedScope>(), sp.GetRequiredService<MarginBook>()));
        services.AddScoped(sp => new MarginService(sp.GetRequiredService<UsedScope>(), sp.GetRequiredService<MarginBook>()));
        services.AddScoped<VoucherDefaults>();
        services.AddScoped<VoucherDrafts>();
        services.AddDocumentList(UsedDocuments.Voucher, VoucherPages);

        // who may not read them is not offered the lists
        services.AddSingleton(new ListSource(UsedItemList.Id, Pages, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(UsedRights.Read) ? await sp.GetRequiredService<UsedItemService>().ListDefinitionAsync(ct) : null));
        services.AddSingleton(new ListSource(MarginList.Id, MarginPage, (sp, _) =>
            Task.FromResult(sp.GetRequiredService<IBizHost>().Actor is var actor && actor.Has(UsedRights.Margin) ? MarginList.Definition(actor.Language) : null)));
        services.AddChangeRecords<UsedItemChanges>();
        services.AddAttachmentAccess<VoucherAttachments>();
        services.AddTodoSource<GapTodoSource>();
        services.AddDemoData<UsedDemo>();
    }

    /// <summary>
    /// What was sold, credited and discounted while the module was off, or before it was ever on. A sale under the margin scheme whose purchase price nobody knows is
    /// noted, so that the figures of its period say that something is missing.
    /// </summary>
    public override Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Services.GetRequiredService<MarginBook>().CatchUpAsync(ct);
    }
}
