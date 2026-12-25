using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Todos;
using MatBiz.Tax.Business;
using MatBiz.Tax.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax;

/// <summary>
/// Taxes (id <c>tax</c>, S-01): the rates and tax cases of the company, the VAT return with the documents behind every figure, the recapitulative statement, the one-stop shop, the limits of the
/// small business and the export for DATEV (S-02). It reads the documents of the other modules through their contracts and changes none of them.
/// </summary>
public sealed class TaxModule : BizModule
{
    /// <summary>Seeing the tax: returns, statements, rates and cases.</summary>
    public const string Read = "tax.read";

    /// <summary>Checking and finalizing a return, noting that it was handed in.</summary>
    public const string Returns = "tax.returns";

    /// <summary>Changing rates, cases and the accounts for DATEV.</summary>
    public const string Manage = "tax.manage";

    /// <summary>Taking figures away as a file.</summary>
    public const string Export = "tax.export";

    /// <summary>How long a period of the return is (<see cref="TaxPeriodKind"/>).</summary>
    public const string VatPeriod = "tax.vat.period";

    /// <summary>Whether the company has a month more to hand it in.</summary>
    public const string VatExtension = "tax.vat.extension";

    /// <summary>The day of the month it is due.</summary>
    public const string VatDueDay = "tax.vat.dueDay";

    /// <summary>Whether the company takes part in the one-stop shop.</summary>
    public const string OssEnabled = "tax.oss.enabled";

    /// <summary>The net distance sales of a year up to which the tax stays at home.</summary>
    public const string OssThreshold = "tax.oss.threshold";

    /// <summary>The icon of the module.</summary>
    public const string TaxIcon = "percent";

    /// <summary>The page of the return.</summary>
    public const string Pages = "/tax";

    public override string Id => ModuleIds.Tax;

    public override string Icon => TaxIcon;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Finance;

    public override int Order => 80;

    public override IReadOnlyList<string> Requires => [ModuleIds.Invoicing];

    public override IReadOnlyList<string> Uses => [ModuleIds.Purchasing, ModuleIds.Payments, ModuleIds.Used];

    public override void Describe(ModuleBuilder module) => module
        .Database<TaxDbContext>()
        .Right(Read, "tax.Right.Read", RightLevel.Viewer)
        .Right(Returns, "tax.Right.Returns", RightLevel.Manager)
        .Right(Manage, "tax.Right.Manage", RightLevel.Manager)
        .Right(Export, "tax.Right.Export", RightLevel.Staff)
        .Menu(new MenuEntry("tax.Module.Name", Pages, TaxIcon, Read, Order: 80))
        .Setting(new SettingDefinition(VatPeriod, "tax.Setting.Period", SettingType.Select)
        {
            Default = nameof(TaxPeriodKind.Month),
            Options = [new SettingOption(nameof(TaxPeriodKind.Month), "tax.Setting.Period.Month"), new SettingOption(nameof(TaxPeriodKind.Quarter), "tax.Setting.Period.Quarter")],
        })
        .Setting(new SettingDefinition(VatExtension, "tax.Setting.Extension", SettingType.Bool) { Default = "false", HintKey = "tax.Setting.Extension.Hint" })
        .Setting(new SettingDefinition(VatDueDay, "tax.Setting.DueDay", SettingType.Number) { Default = "10", Min = 1, Max = 31 })
        .Setting(new SettingDefinition(OssEnabled, "tax.Setting.Oss", SettingType.Bool) { Default = "false", HintKey = "tax.Setting.Oss.Hint" })
        .Setting(new SettingDefinition(OssThreshold, "tax.Setting.OssThreshold", SettingType.Number) { Default = "10000", Min = 0, Max = 1_000_000, HintKey = "tax.Setting.OssThreshold.Hint" })
        .Event<TaxReturnEvent>(TaxEvents.ReturnFinalized, 1, "tax.Event.ReturnFinalized", Read)
        .Event<DatevExportedEvent>(TaxEvents.DatevExported, 1, "tax.Event.DatevExported", Export)
        .Provides<IDatevAccounts, DatevAccounts>()
        .TaxProfileSource<CompanyTaxProfileSource>()
        .DocumentValidator<SmallBusinessValidator>();

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new TaxScope(
            sp, sp.GetRequiredService<TaxDbContext>(), sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<ICompanyClock>(), sp.GetRequiredService<IModuleSettings<TaxModule>>()));
        services.AddScoped(sp => new TaxReader(sp.GetRequiredService<TaxScope>()));
        services.AddScoped(sp => new DueReturns(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<TaxReader>()));
        services.AddScoped(sp => new VatReturnService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<TaxReader>(), sp.GetRequiredService<DueReturns>()));
        services.AddScoped(sp => new TaxReportService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<TaxReader>()));
        services.AddScoped(sp => new TaxSettingsService(sp.GetRequiredService<TaxScope>()));
        services.AddScoped(sp => new DatevSettingsService(sp.GetRequiredService<TaxScope>()));
        services.AddScoped(sp => new DatevExportService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<DatevSettingsService>()));
        services.AddEditionStep<TaxEditionStep>();
        services.AddTodoSource<ReturnTodoSource>();
        services.AddTodoSource<SmallBusinessTodoSource>();
        services.AddDemoData<TaxDemo>();
        services.AddDemoData<DatevDemo>();
    }
}
