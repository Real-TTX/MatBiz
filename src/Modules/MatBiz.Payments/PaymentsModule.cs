using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using MatBiz.Payments.Business;
using MatBiz.Payments.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Payments;

/// <summary>
/// Payments and dunning (id <c>payments</c>, V-10): the open items of the invoices, what is paid, given back, offset and written off, and the letters to those who
/// do not pay. It learns of invoices through the events of the module invoicing and <see cref="IInvoiceReader"/>, and the invoice hears of its payments through
/// <see cref="PaymentsEvents.ItemChanged"/>; other modules read through <see cref="IReceivablesReader"/> and book through <see cref="IPaymentBooking"/>.
/// </summary>
public sealed class PaymentsModule : BizModule
{
    /// <summary>Reading open items, payments and letters (every default role); the items and their amounts need the right to read invoices too.</summary>
    public const string Read = "payments.read";

    /// <summary>Recording, allocating, offsetting, refunding and taking back.</summary>
    public const string Record = "payments.record";

    /// <summary>Running the dunning and sending its letters.</summary>
    public const string Dunning = "payments.dunning";

    /// <summary>Dunning levels and blocks, writing off.</summary>
    public const string Manage = "payments.manage";

    /// <summary>The interest a year in percent.</summary>
    public const string InterestKey = "payments.dunning.interestPercent";

    /// <summary>What is open below this is not dunned.</summary>
    public const string MinimumKey = "payments.dunning.minimumOpen";

    /// <summary>The days added to the period of a cash discount.</summary>
    public const string GraceDaysKey = "payments.discount.graceDays";

    /// <summary>The number range of the dunning letters.</summary>
    public const string NoticeRange = "payments.dunning";

    /// <summary>The icon of the module and of a payment.</summary>
    public const string PaymentIcon = "dollar";

    /// <summary>The icon of dunning and its letters.</summary>
    public const string NoticeIcon = "mail";

    /// <summary>The page of the open items.</summary>
    public const string OpenItemPages = "/payments/OpenItems";

    /// <summary>The page of the payments (its pages <c>…/New</c>, <c>…/Details</c> …).</summary>
    public const string PaymentPages = "/payments/Payments";

    /// <summary>The page of the dunning run.</summary>
    public const string DunningPages = "/payments/Dunning";

    /// <summary>The page of the letters.</summary>
    public const string NoticePages = DunningPages + "/Notices";

    /// <summary>The page of the levels.</summary>
    public const string LevelPages = DunningPages + "/Levels";

    /// <summary>The page of an item, by its document (<c>?id=</c>).</summary>
    public const string DocumentPage = "/payments/Document";

    /// <summary>The page of what a contact owes (<c>?id=</c>).</summary>
    public const string ContactPage = "/payments/Contact";

    public override string Id => ModuleIds.Payments;

    public override string Icon => PaymentIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 10;

    public override IReadOnlyList<string> Requires => [ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Contacts];

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "payments.Right.Read", RightLevel.Viewer)
        .Right(Record, "payments.Right.Record", RightLevel.Staff)
        .Right(Dunning, "payments.Right.Dunning", RightLevel.Staff)
        .Right(Manage, "payments.Right.Manage", RightLevel.Manager)
        .Menu(
            new MenuEntry("payments.Menu.OpenItems", OpenItemPages, "list-checks", Read, Order: 10),
            new MenuEntry("payments.Menu.Payments", PaymentPages, PaymentIcon, Read, Order: 20),
            new MenuEntry("payments.Menu.Dunning", DunningPages, NoticeIcon, Dunning, Order: 30))
        .Create("payments.New.Payment", PaymentPages + "/New", PaymentIcon, Record, order: 60)
        .Setting(new SettingDefinition(GraceDaysKey, "payments.Setting.GraceDays", SettingType.Number)
        {
            Default = "0", Min = 0, Max = 30, HintKey = "payments.Setting.GraceDays.Hint", Group = "payments.Setting.Group.Discount",
        })
        .Setting(new SettingDefinition(MinimumKey, "payments.Setting.Minimum", SettingType.Number)
        {
            Default = "0", Min = 0, Max = 100000, HintKey = "payments.Setting.Minimum.Hint", Group = "payments.Setting.Group.Dunning",
        })
        .Setting(new SettingDefinition(InterestKey, "payments.Setting.Interest", SettingType.Number)
        {
            Default = "0", Min = 0, Max = 100, HintKey = "payments.Setting.Interest.Hint", Group = "payments.Setting.Group.Dunning",
        })
        .Lookup(
            PaymentsNames.MethodLookup,
            "payments.Lookup.Method",
            new LookupSeed("transfer", "payments.Method.Transfer"),
            new LookupSeed("cash", "payments.Method.Cash"),
            new LookupSeed("card", "payments.Method.Card"),
            new LookupSeed("direct-debit", "payments.Method.DirectDebit"),
            new LookupSeed("online", "payments.Method.Online"))
        .NumberRange(NoticeRange, "payments.Range.Notice", "MA-{YYYY}-{NNNN}")
        .MailTemplate(DunningDefaults.Templates[0], "payments.Template.1", DunningLetters.Placeholders, "payments.Template.1.Subject", "payments.Template.1.Body")
        .MailTemplate(DunningDefaults.Templates[1], "payments.Template.2", DunningLetters.Placeholders, "payments.Template.2.Subject", "payments.Template.2.Body")
        .MailTemplate(DunningDefaults.Templates[2], "payments.Template.3", DunningLetters.Placeholders, "payments.Template.3.Subject", "payments.Template.3.Body")
        .MailTemplate(DunningDefaults.MixedTemplate, "payments.Template.Mixed", DunningLetters.Placeholders, "payments.Template.Mixed.Subject", "payments.Template.Mixed.Body")
        .Event<ReceivedPaymentDto>(PaymentsEvents.PaymentRecorded, 1, "payments.Event.PaymentRecorded", PaymentScope.ReadInvoices)
        .Event<ReceivedPaymentDto>(PaymentsEvents.PaymentReversed, 1, "payments.Event.PaymentReversed", PaymentScope.ReadInvoices)
        .Event<OpenItemEvent>(PaymentsEvents.ItemChanged, 1, "payments.Event.ItemChanged", PaymentScope.ReadInvoices)
        .Event<DunningEvent>(PaymentsEvents.DunningSent, 1, "payments.Event.DunningSent", PaymentScope.ReadInvoices)
        .On<InvoiceEventHandler>(InvoicingEvents.InvoiceIssued)
        .On<InvoiceEventHandler>(InvoicingEvents.CreditNoteIssued)
        .On<InvoiceEventHandler>(InvoicingEvents.InvoiceCancelled)
        .On<NoticeMailHandler>(MailEvents.Sent)
        .On<NoticeMailHandler>(MailEvents.Failed)
        .Database<PaymentsDbContext>()
        .Provides<IPaymentBooking, PaymentBooking>()
        .Provides<IReceivablesReader, ReceivablesReader>()
        .RecordType(PaymentsNames.PaymentRecord, "payments.Record.Payment", PaymentIcon, PaymentPages + "/Details?id={id}", Read)
        .RecordSource<PaymentSource>()
        .RecordType(PaymentsNames.NoticeRecord, "payments.Record.Notice", NoticeIcon, DunningPages + "/Notice?id={id}", Read)
        .RecordSource<NoticeSource>()
        .RecordActions<InvoicePaymentActions>()
        .RecordActions<CreditNotePaymentActions>()
        .RecordTabs<InvoicePaymentsTab>()
        .RecordTabs<CreditNotePaymentsTab>()
        .RecordTabs<ContactItemsTab>()
        .ExportSource<OpenItemExport>()
        .Tile<OverdueTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new PaymentScope(
            sp, sp.GetRequiredService<PaymentsDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<PaymentsModule>>()));
        services.AddScoped(sp => new ItemLedger(sp.GetRequiredService<PaymentScope>()));
        services.AddScoped(sp => new OpenItemService(sp.GetRequiredService<PaymentScope>(), sp.GetRequiredService<ItemLedger>()));
        services.AddScoped(sp => new PaymentService(sp.GetRequiredService<PaymentScope>(), sp.GetRequiredService<ItemLedger>(), sp.GetRequiredService<ILookups>()));
        services.AddScoped(sp => new DunningLetters(sp.GetRequiredService<PaymentScope>(), sp.GetRequiredService<ItemLedger>(), sp.GetRequiredService<ILogger<DunningLetters>>()));
        services.AddScoped(sp => new DunningService(
            sp.GetRequiredService<PaymentScope>(), sp.GetRequiredService<ItemLedger>(), sp.GetRequiredService<DunningLetters>(), sp.GetRequiredService<ILogger<DunningService>>()));
        services.AddScoped(sp => new NoticeMailHandler(sp.GetRequiredService<DunningLetters>()));
        services.AddNumberUsage<NoticeNumbers>();
        services.AddTodoSource<DunningTodoSource>();
        services.AddScoped(sp => new PaymentBooking(sp.GetRequiredService<PaymentService>(), sp.GetRequiredService<PaymentScope>()));
        services.AddScoped(sp => new ReceivablesReader(sp.GetRequiredService<PaymentScope>(), sp.GetRequiredService<PaymentService>()));
        services.AddScoped(sp => new InvoiceEventHandler(sp.GetRequiredService<ItemLedger>()));

        // who may not read them is not offered the lists
        services.AddSingleton(new ListSource(OpenItemList.Id, OpenItemPages, (sp, _) =>
        {
            var items = sp.GetRequiredService<OpenItemService>();
            return Task.FromResult(items.MayRead ? items.ListDefinition() : null);
        }));
        services.AddSingleton(new ListSource(PaymentList.Id, PaymentPages, (sp, _) => Task.FromResult(
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? sp.GetRequiredService<PaymentService>().ListDefinition() : null)));
        services.AddSingleton(new ListSource(DunningNoticeList.Id, NoticePages, (sp, _) =>
        {
            var dunning = sp.GetRequiredService<DunningService>();
            return Task.FromResult(dunning.MayRead ? dunning.ListDefinition() : null);
        }));
        services.AddDemoData<PaymentsDemo>();
    }

    /// <summary>The levels a company starts with, and everything that was issued, credited or cancelled while the module was off.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await DunningDefaults.EnsureAsync(context.Services.GetRequiredService<PaymentScope>(), ct);
        await context.Services.GetRequiredService<ItemLedger>().CatchUpAsync(ct);
        await context.Services.GetRequiredService<DunningLetters>().CatchUpAsync(ct);
    }
}
