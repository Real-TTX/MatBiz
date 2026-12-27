using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Site.Business;
using MatBiz.Site.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Site;

/// <summary>
/// The extension "Aufma\u00df und Baustellen" (id <c>site</c>, E-07): construction sites with their orders, sheets of measurements written on site, and the progress and final invoices made
/// of what was measured.
/// </summary>
public sealed class SiteModule : BizModule
{
    /// <summary>Reading sites and measurements (every default role); no price and no invoice is among it.</summary>
    public const string Read = "site.read";

    /// <summary>Making and changing sites, their orders and their state; it brings <see cref="Read"/> along.</summary>
    public const string Write = "site.write";

    /// <summary>Writing and finishing sheets, and states in percent; it brings <see cref="Read"/> along.</summary>
    public const string Measure = "site.measure";

    /// <summary>Making invoices of sites (with <see cref="ReadOrders"/>, <see cref="ReadInvoices"/> and <see cref="WriteInvoices"/>); it brings <see cref="Read"/> along.</summary>
    public const string Bill = "site.bill";

    /// <summary>The right of the module sales to read orders: whoever lacks it sees no price.</summary>
    public const string ReadOrders = "sales.orders.read";

    /// <summary>The right of the module invoicing to read invoices: whoever lacks it hears of none.</summary>
    public const string ReadInvoices = "invoicing.read";

    /// <summary>The right of the module invoicing to write invoices.</summary>
    public const string WriteInvoices = "invoicing.write";

    /// <summary>The feature of sites and measurements (a feature is never the bare id of its module).</summary>
    public const string SitesFeature = "site.sites";

    /// <summary>The feature of progress and final invoices.</summary>
    public const string BillingFeature = "site.billing";

    /// <summary>The number range of sites.</summary>
    public const string SiteRange = "site.site";

    /// <summary>What a customer keeps back of a new site, in percent.</summary>
    public const string RetentionKey = "site.retentionPercent";

    /// <summary>What an invoice goes by unless somebody says it.</summary>
    public const string BasisKey = "site.defaultBasis";

    /// <summary>Whether invoices for private customers say how much of them is labour.</summary>
    public const string LabourNoteKey = "site.labourNote";

    /// <summary>The key of the tab "Baustellen" at a contact.</summary>
    public const string ContactTab = "site.contactSites";

    /// <summary>The icon of the module and of a site.</summary>
    public const string SiteIcon = "ruler";

    /// <summary>The icon of a sheet of measurements.</summary>
    public const string SheetIcon = "floor-plan";

    /// <summary>The list of sites.</summary>
    public const string SitePages = "/site";

    /// <summary>The list of sheets.</summary>
    public const string SheetPages = "/site/Measurements";

    /// <summary>The page of the tab "Baustellen" at a contact (<c>?id=</c>).</summary>
    public const string ContactPage = "/site/Contact";

    public override string Id => ModuleIds.Site;

    public override string Icon => SiteIcon;

    public override ModuleTier Tier => ModuleTier.Extension;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 620;

    public override IReadOnlyList<string> Requires => [ModuleIds.Contacts, ModuleIds.Sales, ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Items, ModuleIds.Projects];

    public override void Describe(ModuleBuilder module) => module
        .Database<SiteDbContext>()
        .Right(Read, "site.Right.Read", RightLevel.Viewer)
        .Right(Write, "site.Right.Write", RightLevel.Staff, includes: [Read])
        .Right(Measure, "site.Right.Measure", RightLevel.Staff, includes: [Read])
        .Right(Bill, "site.Right.Bill", RightLevel.Manager, "site.Right.Bill.Hint", includes: [Read])
        .Menu(
            new MenuEntry("site.Menu.Sites", SitePages, SiteIcon, Read, Order: 10),
            new MenuEntry("site.Menu.Measurements", SheetPages, SheetIcon, Read, Order: 11))
        .Create("site.New", SitePages + "/Edit", SiteIcon, Write, order: 620)
        .Feature(SitesFeature)
        .Feature(BillingFeature)
        .NumberRange(SiteRange, "site.Range.Site", "BV-{YYYY}-{NNN}")
        .Setting(new SettingDefinition(RetentionKey, "site.Setting.Retention", SettingType.Number) { Default = "0", Min = 0, Max = 99, HintKey = "site.Setting.Retention.Hint" })
        .Setting(new SettingDefinition(BasisKey, "site.Setting.Basis", SettingType.Select)
        {
            Default = nameof(BillingBasis.Measured),
            Options = [new SettingOption(nameof(BillingBasis.Measured), "site.Basis.Measured"), new SettingOption(nameof(BillingBasis.Percent), "site.Basis.Percent")],
        })
        .Setting(new SettingDefinition(LabourNoteKey, "site.Setting.LabourNote", SettingType.Bool) { Default = "true", HintKey = "site.Setting.LabourNote.Hint" })
        .Event<SiteEvent>(SiteEvents.Created, 1, "site.Event.Created")
        .Event<SiteEvent>(SiteEvents.Accepted, 1, "site.Event.Accepted")
        .Event<MeasurementEvent>(SiteEvents.MeasurementFinalized, 1, "site.Event.MeasurementFinalized")
        .Event<SiteInvoiceEvent>(SiteEvents.InvoiceDrafted, 1, "site.Event.InvoiceDrafted", ReadInvoices)
        .On<SiteBillingHandler>(InvoicingEvents.InvoiceIssued)
        .On<SiteBillingHandler>(InvoicingEvents.InvoiceCancelled)
        .On<SiteBillingHandler>(DocumentEvents.Deleted)
        .CustomFields(SiteNames.SiteRecord, "site.Fields.Site")
        .RecordType(SiteNames.SiteRecord, "site.Record.Site", SiteIcon, SitePages + "/Details?id={id}", Read)
        .RecordType(SiteNames.MeasurementRecord, "site.Record.Measurement", SheetIcon, SheetPages + "/Details?id={id}", Read)
        .RecordSource<SiteSource>()
        .RecordSource<MeasurementSource>()
        .RecordTabs<ContactSitesTab>()
        .RecordActions<OrderSiteAction>()
        .RecordActions<InvoiceSiteAction>()
        .LineExtension<LabourLines>()
        .DocumentValidator<SiteInvoiceValidator>()
        .Tile<SitesTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new SiteScope(
            sp, sp.GetRequiredService<SiteDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<SiteModule>>()));
        services.AddScoped(sp => new SiteInvoices(sp.GetRequiredService<SiteScope>()));
        services.AddScoped(sp => new SiteService(sp.GetRequiredService<SiteScope>(), sp.GetRequiredService<SiteInvoices>()));
        services.AddScoped(sp => new MeasurementService(sp.GetRequiredService<SiteScope>()));
        services.AddScoped(sp => new SiteBillingService(sp.GetRequiredService<SiteScope>(), sp.GetRequiredService<SiteInvoices>()));
        services.AddList(SiteList.Id, SitePages, (sp, ct) => sp.GetRequiredService<SiteService>().ListDefinitionAsync(null, ct));
        services.AddList(MeasurementList.Id, SheetPages, (sp, ct) => sp.GetRequiredService<MeasurementService>().ListDefinitionAsync(null, ct));
        services.AddAttachmentAccess<SiteAttachments>();
        services.AddTodoSource<SiteTodoSource>();
        services.AddDemoData<SiteDemo>();
    }

    /// <summary>What happened to the invoices while the module was off is made up for.</summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);

        // whoever switched the module on need not be allowed to read invoices
        using (context.Services.GetRequiredService<IBizHost>().RunAs(BizActor.System(context.CompanyId)))
        {
            await context.Services.GetRequiredService<SiteBillingService>().CatchUpAsync(ct);
        }
    }
}
