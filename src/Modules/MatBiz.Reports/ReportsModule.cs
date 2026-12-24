using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Transfer;
using MatBiz.Reports.Business;
using MatBiz.Reports.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports;

/// <summary>
/// Reports (id <c>reports</c>, W-05): what was invoiced, ordered and paid, over time, by customer and item, compared with the period before and a year earlier. It keeps the
/// single values of the other modules' documents in a table of its own, filled by their events and read anew through their contracts; nobody books anything here.
/// </summary>
public sealed class ReportsModule : BizModule
{
    /// <summary>Seeing the reports; every figure needs the right to read what it is made of too.</summary>
    public const string Read = "reports.read";

    /// <summary>Exporting views and single values.</summary>
    public const string Export = "reports.export";

    /// <summary>Sharing views, reading everything anew.</summary>
    public const string Manage = "reports.manage";

    /// <summary>The month the fiscal year starts with.</summary>
    public const string FiscalYearStartMonth = "reports.fiscalYearStartMonth";

    /// <summary>How many customers and items the best lists have.</summary>
    public const string TopCount = "reports.topCount";

    /// <summary><see cref="TopCount"/> when nobody chose it.</summary>
    public const int DefaultTopCount = 10;

    /// <summary>The most customers and items of a best list.</summary>
    public const int MaxTopCount = 50;

    /// <summary>The icon of the module.</summary>
    public const string ReportsIcon = "bar-chart";

    /// <summary>The page of the figures.</summary>
    public const string Pages = "/reports";

    /// <summary>The page of the single values.</summary>
    public const string FactPages = Pages + "/Facts";

    /// <summary>The pages of the views (<c>…/Run</c>, <c>…/Edit</c>).</summary>
    public const string ViewPages = Pages + "/Views";

    public override string Id => ModuleIds.Reports;

    public override string Icon => ReportsIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 90;

    public override IReadOnlyList<string> Uses => [ModuleIds.Invoicing, ModuleIds.Sales, ModuleIds.Payments, ModuleIds.Purchasing];

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "reports.Right.Read", RightLevel.Viewer)
        .Right(Export, "reports.Right.Export", RightLevel.Staff)
        .Right(Manage, "reports.Right.Manage", RightLevel.Manager)
        .Menu(new MenuEntry("reports.Module.Name", Pages, ReportsIcon, Read, Order: 90))
        .Setting(new SettingDefinition(FiscalYearStartMonth, "reports.Setting.FiscalYearStart", SettingType.Select)
        {
            Default = "1",
            Options = [.. Enumerable.Range(1, 12).Select(m => new SettingOption(m.ToString(System.Globalization.CultureInfo.InvariantCulture), "reports.Month." + m.ToString(System.Globalization.CultureInfo.InvariantCulture)))],
        })
        .Setting(new SettingDefinition(TopCount, "reports.Setting.TopCount", SettingType.Number) { Default = "10", Min = 1, Max = MaxTopCount })

        // every event that tells of a document one of the sources reads (FactCollector); a new kind of value adds its events here
        .On<FactHandler>(InvoicingEvents.InvoiceIssued)
        .On<FactHandler>(InvoicingEvents.InvoiceCancelled)
        .On<FactHandler>(InvoicingEvents.CreditNoteIssued)
        .On<FactHandler>(SalesEvents.OrderConfirmed)
        .On<FactHandler>(SalesEvents.OrderCancelled)
        .On<FactHandler>(PaymentsEvents.PaymentRecorded)
        .On<FactHandler>(PaymentsEvents.PaymentReversed)
        .On<FactHandler>(PurchasingEvents.InvoiceApproved)
        .On<SourceEnabledHandler>(ModuleEvents.Enabled)
        .Job<ReadJob>(ReadJob.Every)
        .Database<ReportsDbContext>()
        .ExportSource<FactExport>()
        .Tile<RevenueTile>()
        .Tile<RevenueChartTile>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new ReportScope(
            sp, sp.GetRequiredService<ReportsDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<IModules>(), sp.GetRequiredService<IModuleSettings<ReportsModule>>()));
        services.AddScoped(sp => new FactQueries(sp.GetRequiredService<ReportScope>()));
        services.AddScoped(sp => new FactCollector(sp.GetRequiredService<ReportScope>()));
        services.AddScoped(sp => new ReportService(sp.GetRequiredService<ReportScope>(), sp.GetRequiredService<FactQueries>(), sp.GetRequiredService<FactCollector>()));
        services.AddScoped(sp => new ReportViewService(sp.GetRequiredService<ReportScope>(), sp.GetRequiredService<FactQueries>(), sp.GetRequiredService<ReportService>()));

        // who may not see a report is not offered the list
        services.AddSingleton(new ListSource(FactList.Id, FactPages, async (sp, ct) =>
            sp.GetRequiredService<IBizHost>().Actor.Has(Read) ? await sp.GetRequiredService<ReportService>().FactsDefinitionAsync(null, ct) : null));
    }

    /// <summary>
    /// Everything that was issued, ordered and paid before the module was there, or while it was off. It is read to its end, also when the one who switched it on closes the page or a
    /// proxy gives up waiting; when the server stops meanwhile, <see cref="ReadJob"/> goes on after the start. A read from before the module was off may be at work still and past
    /// what happened since: then the job reads once more after it, and nobody waits here.
    /// </summary>
    public override async Task OnEnabledAsync(ModuleEnableContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var collector = context.Services.GetRequiredService<FactCollector>();
        if (await collector.ReadAllAsync(CancellationToken.None) is null)
        {
            await collector.OpenAsync(CancellationToken.None);
        }
    }
}
