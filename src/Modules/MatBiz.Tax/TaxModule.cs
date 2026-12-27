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
/// small business, the export for DATEV (S-02), and what the tax office wants to see kept (S-03): closed months, the procedure documentation, the export for an auditor. It reads the documents of the other modules through their contracts and changes none of them.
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

    /// <summary>Closing months for good (S-03).</summary>
    public const string Lock = "tax.lock";

    /// <summary>Auditing: the check of numbers and hashes, the procedure documentation, the export for an auditor with everything of the company in it.</summary>
    public const string Audit = "tax.audit";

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

    /// <summary>After how many days a month that is over is to be closed.</summary>
    public const string LockRemindDays = "tax.lock.remindAfterDays";

    /// <summary>How many years vouchers are kept.</summary>
    public const string RetentionVouchers = "tax.retention.documentYears";

    /// <summary>How many years books are kept.</summary>
    public const string RetentionBooks = "tax.retention.bookYears";

    /// <summary>How many years letters of trade are kept.</summary>
    public const string RetentionLetters = "tax.retention.letterYears";

    /// <summary>The icon of the module.</summary>
    public const string TaxIcon = "percent";

    /// <summary>The page of the return.</summary>
    public const string Pages = "/tax";

    /// <summary>The page of the closed months.</summary>
    public const string LocksPage = Pages + "/Locks";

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
        .Right(Lock, "tax.Right.Lock", RightLevel.Manager, "tax.Right.Lock.Hint")
        .Right(Audit, "tax.Right.Audit", RightLevel.Manager, "tax.Right.Audit.Hint")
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
        .Setting(new SettingDefinition(LockRemindDays, "tax.Setting.LockRemind", SettingType.Number) { Default = "40", Min = 0, Max = 365, HintKey = "tax.Setting.LockRemind.Hint" })
        .Setting(new SettingDefinition(RetentionVouchers, "tax.Setting.RetentionVouchers", SettingType.Number) { Default = "8", Min = 1, Max = 100, HintKey = "tax.Setting.Retention.Hint" })
        .Setting(new SettingDefinition(RetentionBooks, "tax.Setting.RetentionBooks", SettingType.Number) { Default = "10", Min = 1, Max = 100, HintKey = "tax.Setting.Retention.Hint" })
        .Setting(new SettingDefinition(RetentionLetters, "tax.Setting.RetentionLetters", SettingType.Number) { Default = "6", Min = 1, Max = 100, HintKey = "tax.Setting.Retention.Hint" })
        .Event<TaxReturnEvent>(TaxEvents.ReturnFinalized, 1, "tax.Event.ReturnFinalized", Read)
        .Event<DatevExportedEvent>(TaxEvents.DatevExported, 1, "tax.Event.DatevExported", Export)
        .Event<PeriodLockedEvent>(TaxEvents.PeriodLocked, 1, "tax.Event.PeriodLocked", Read)
        .Provides<IDatevAccounts, DatevAccounts>()
        .Provides<IPeriodLocks, PeriodLocks>()
        .Provides<IRetention, Retention>()
        .Job<AuditExportJob>(AuditExportJob.Every)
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
        services.AddScoped(sp => new IntegrityService(sp.GetRequiredService<TaxScope>()));
        services.AddScoped(sp => new PeriodLockService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<IntegrityService>()));
        services.AddScoped(sp => new RetentionService(sp.GetRequiredService<TaxScope>()));
        services.AddScoped(sp => new ProcedureService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<RetentionService>()));
        services.AddScoped(sp => new AuditExportService(sp.GetRequiredService<TaxScope>(), sp.GetRequiredService<AuditExportSignal>()));
        services.AddSingleton<AuditExportSignal>();
        services.AddScoped<AuditExportWriter>();
        services.AddScoped<AuditExportRunner>();
        services.AddHostedService<AuditExportWorker>();
        services.AddTodoSource<PeriodLockTodoSource>();
        services.AddEditionStep<TaxEditionStep>();
        services.AddTodoSource<ReturnTodoSource>();
        services.AddTodoSource<SmallBusinessTodoSource>();
        services.AddDemoData<TaxDemo>();
        services.AddDemoData<DatevDemo>();
    }
}
