using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Invoicing.Business;
using MatBiz.Invoicing.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Invoicing;

/// <summary>
/// Invoices and credit notes (id <c>invoicing</c>, V-09): two document types of the document core, their rules, what is open of an invoice and what
/// follows from their transitions. The invoice from an order, its parts, the credit notes and the cancellation are the core's
/// (<c>IDocuments</c>); other modules read what was issued through <see cref="IInvoiceReader"/>.
/// </summary>
public sealed class InvoicingModule : BizModule
{
    /// <summary>Reading invoices and credit notes (every default role).</summary>
    public const string Read = "invoicing.read";

    /// <summary>Writing and deleting drafts.</summary>
    public const string Write = "invoicing.write";

    /// <summary>Issuing, cancelling and crediting.</summary>
    public const string Issue = "invoicing.issue";

    /// <summary>The list as a CSV file.</summary>
    public const string Export = "invoicing.export";

    /// <summary>Whether new invoices are net or gross.</summary>
    public const string PriceModeKey = "invoicing.priceMode";

    /// <summary>The text before the lines of a new invoice.</summary>
    public const string Introduction = "invoicing.introduction";

    /// <summary>The text after the lines of a new invoice.</summary>
    public const string Terms = "invoicing.terms";

    /// <summary>The icon of an invoice.</summary>
    public const string InvoiceIcon = "currency";

    /// <summary>The icon of a credit note.</summary>
    public const string CreditNoteIcon = "undo";

    /// <summary>The page of the list (its editor <c>…/Edit</c>, its view <c>…/Details</c>).</summary>
    public const string InvoicePages = "/invoicing/Invoices";

    /// <summary>The pages of a credit note; the list is the one of the invoices.</summary>
    public const string CreditNotePages = "/invoicing/CreditNotes";

    /// <summary>The list of what is open, the oldest first.</summary>
    public const string OpenList = InvoicePages + "?status=" + InvoiceList.Open + "&sort=" + DocumentSorts.Due + "&dir=asc";

    public override string Id => ModuleIds.Invoicing;

    public override string Icon => InvoiceIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 30;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts];

    public override IReadOnlyList<string> Uses => [ModuleIds.Items, ModuleIds.Sales, ModuleIds.Payments];

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "invoicing.Right.Read", RightLevel.Viewer)
        .Right(Write, "invoicing.Right.Write", RightLevel.Staff)
        .Right(Issue, "invoicing.Right.Issue", RightLevel.Staff)
        .Right(Export, "invoicing.Right.Export", RightLevel.Staff)
        .Menu(new MenuEntry("invoicing.Menu.Invoices", InvoicePages, InvoiceIcon, Read, Order: 16))
        .Create("invoicing.New.Invoice", InvoicePages + "/Edit", InvoiceIcon, Write, order: 40)
        .Setting(new SettingDefinition(PriceModeKey, "invoicing.Setting.PriceMode", SettingType.Select)
        {
            Default = nameof(PriceMode.Net),
            Options = [new SettingOption(nameof(PriceMode.Net), "invoicing.Setting.PriceMode.Net"), new SettingOption(nameof(PriceMode.Gross), "invoicing.Setting.PriceMode.Gross")],
        })
        .Setting(new SettingDefinition(Introduction, "invoicing.Setting.Introduction", SettingType.Textarea) { Max = TextLength, Group = "invoicing.Setting.Group.Texts" })
        .Setting(new SettingDefinition(Terms, "invoicing.Setting.Terms", SettingType.Textarea) { Max = TextLength, Group = "invoicing.Setting.Group.Texts" })
        .Event<InvoiceEvent>(InvoicingEvents.InvoiceIssued, 1, "invoicing.Event.InvoiceIssued")
        .Event<InvoiceEvent>(InvoicingEvents.InvoiceCancelled, 1, "invoicing.Event.InvoiceCancelled")
        .Event<InvoiceEvent>(InvoicingEvents.InvoicePaid, 1, "invoicing.Event.InvoicePaid")
        .Event<InvoiceEvent>(InvoicingEvents.CreditNoteIssued, 1, "invoicing.Event.CreditNoteIssued")
        .On<BalanceHandler>(PaymentsEvents.ItemChanged)
        .Database<InvoicingDbContext>()
        .Provides<IInvoiceReader, InvoiceReader>()
        .Provides<IInvoiceDefaults, InvoicingDefaults>()
        .DocumentType<InvoicingHandler>(Invoice)
        .DocumentType<InvoicingHandler>(CreditNote)
        .DocumentMailTemplate(InvoicingDocuments.Invoice, "invoicing.Mail.Invoice")
        .DocumentMailTemplate(InvoicingDocuments.CreditNote, "invoicing.Mail.CreditNote")
        .DocumentValidator<InvoicingValidator>()
        .RecordType(InvoicingDocuments.Invoice, "invoicing.Record.Invoice", InvoiceIcon, InvoicePages + "/Details?id={id}", Read)
        .RecordSource<InvoiceSource>()
        .RecordType(InvoicingDocuments.CreditNote, "invoicing.Record.CreditNote", CreditNoteIcon, CreditNotePages + "/Details?id={id}", Read)
        .RecordSource<CreditNoteSource>()
        .RecordTabs<ContactInvoicesTab>()
        .RecordActions<DeliveryInvoiceAction>()
        .ExportSource<InvoiceExport>()
        .Tile<OpenInvoicesTile>();

    /// <summary>
    /// The document type of an invoice: numbered at the issue, made from orders, from delivery notes (W-02) or on its own. What is paid moves it between issued, partially paid and
    /// paid, never a person; a cancellation takes back everything not credited yet.
    /// </summary>
    public static DocumentTypeDefinition Invoice { get; } = new()
    {
        Id = InvoicingDocuments.Invoice,
        ApiSegment = "invoices",
        NameKey = "invoicing.Invoice",
        TitleKey = "invoicing.Invoice",
        ContactRole = "customer",
        NumberRange = InvoicingDocuments.Invoice,
        DefaultPattern = "RE-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        States =
        [
            new(InvoiceStates.Draft, DocumentPhase.Draft, "invoicing.State.Draft"),
            new(InvoiceStates.Issued, DocumentPhase.Issued, "invoicing.State.Issued", DocumentTone.Info),
            new(InvoiceStates.PartiallyPaid, DocumentPhase.Issued, "invoicing.State.PartiallyPaid", DocumentTone.Warning),
            new(InvoiceStates.Paid, DocumentPhase.Issued, "invoicing.State.Paid", DocumentTone.Success),
            new(InvoiceStates.Cancelled, DocumentPhase.Cancelled, "invoicing.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new(InvoiceActions.Issue, InvoiceStates.Draft, InvoiceStates.Issued, DocumentEffect.Issue, LabelKey: "invoicing.Action.Issue"),
            Cancel(InvoiceStates.Issued),
            Cancel(InvoiceStates.PartiallyPaid),
            Cancel(InvoiceStates.Paid),
        ],
        CancelledState = InvoiceStates.Cancelled,
        Predecessors = [SalesDocuments.Order, SalesDocuments.Delivery],
        CounterTypeId = InvoicingDocuments.CreditNote,
        // with the due date come the terms of payment below the sums and the Swiss payment part
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.SupplyDate, PrintFacts.DueDate, PrintFacts.CustomerNumber, PrintFacts.Source, PrintFacts.Reference, PrintFacts.BuyerReference],
        SupportsEInvoice = true,
        EInvoiceByContact = true,
        SupplyDateAtIssue = true,
        HasValidUntil = false,
        MailTemplate = InvoicingDocuments.Invoice,
        RecordType = InvoicingDocuments.Invoice,
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Write,
        PagePath = InvoicePages,
    };

    /// <summary>
    /// The document type of a credit note: only ever the counter document of an invoice, final once it is issued. On paper it is a "Stornorechnung" for all of an
    /// invoice and a "Rechnungskorrektur" for a part: in German tax law "Gutschrift" is an invoice the customer writes, so the word stays in the pages.
    /// </summary>
    public static DocumentTypeDefinition CreditNote { get; } = new()
    {
        Id = InvoicingDocuments.CreditNote,
        ApiSegment = "credit-notes",
        NameKey = "invoicing.CreditNote",
        TitleKey = "invoicing.Print.Correction",
        CancellationTitleKey = "invoicing.Print.Cancellation",
        ContactRole = "customer",
        NumberRange = InvoicingDocuments.CreditNote,
        DefaultPattern = "GS-{YYYY}-{NNNN}",
        NumberAt = NumberAt.Issued,
        States =
        [
            new(InvoiceStates.Draft, DocumentPhase.Draft, "invoicing.State.Draft"),
            new(InvoiceStates.Issued, DocumentPhase.Issued, "invoicing.State.Issued", DocumentTone.Info),
            new(InvoiceStates.Cancelled, DocumentPhase.Cancelled, "invoicing.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions = [new(InvoiceActions.Issue, InvoiceStates.Draft, InvoiceStates.Issued, DocumentEffect.Issue, LabelKey: "invoicing.Action.IssueCredit")],
        CancelledState = InvoiceStates.Cancelled,
        Facts = [PrintFacts.Number, PrintFacts.Date, PrintFacts.CounterOf, PrintFacts.SupplyDate, PrintFacts.CustomerNumber, PrintFacts.BuyerReference],
        SupportsEInvoice = true,
        SupplyDateAtIssue = true,
        HasValidUntil = false,
        HasDueDate = false,
        MailTemplate = InvoicingDocuments.CreditNote,
        RecordType = InvoicingDocuments.CreditNote,
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Write,
        PagePath = CreditNotePages,
    };

    /// <summary>The key of the name of a state of either type.</summary>
    internal static string StateKey(string state) => "invoicing.State." + char.ToUpperInvariant(state[0]) + state[1..];

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new InvoiceService(sp, sp.GetRequiredService<InvoicingDbContext>()));
        services.AddScoped(sp => new DeliveryInvoicing(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IDocuments>()));
        services.AddScoped(sp => new InvoicingDefaults(sp.GetRequiredService<IModuleSettings<InvoicingModule>>()));

        // one list for both types; who may not read invoices is not offered it
        services.AddSingleton(new ListSource(InvoiceList.Id, InvoicePages, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? sp.GetRequiredService<InvoiceService>().ListDefinition() : null)));
        services.AddTodoSource<OverdueTodoSource>();
        services.AddMenuBadge<OverdueBadge>();
        services.AddAttachmentAccess<InvoiceAttachments>();
        services.AddAttachmentAccess<CreditNoteAttachments>();
        services.AddDemoData<InvoicingDemo>();
    }

    private static DocumentTransition Cancel(string from) =>
        new(InvoiceActions.Cancel, from, InvoiceStates.Cancelled, DocumentEffect.Counter, RequiresReason: true, LabelKey: "invoicing.Action.Cancel");

    private const int TextLength = 2000;
}
