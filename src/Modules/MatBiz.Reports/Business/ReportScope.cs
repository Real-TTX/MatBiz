using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Reports;
using MatBiz.Domain.Reports;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Reports.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Reports.Business;

/// <summary>What the services of the module share in one call: who acts, which figures they may see, the currency, today and the fiscal year of the company.</summary>
internal sealed class ReportScope(IServiceProvider services, ReportsDbContext db, IBizHost host, IModules modules, IModuleSettings<ReportsModule> settings)
{
    /// <summary>The right of the module contacts to read their names.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>The right of the module items to read the catalogue.</summary>
    public const string ReadItems = "items.read";

    private (long Company, CompanyDto Dto)? _company;

    public ReportsDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    public IServiceProvider Services => services;

    /// <summary>The month the fiscal year starts with.</summary>
    public int FiscalStart => Math.Clamp(settings.GetInt(ReportsModule.FiscalYearStartMonth, 1), 1, 12);

    /// <summary>How many customers and items the best lists have.</summary>
    public int TopCount => Math.Clamp(settings.GetInt(ReportsModule.TopCount, ReportsModule.DefaultTopCount), 1, ReportsModule.MaxTopCount);

    /// <summary>Whether the one who acts may see the names of customers.</summary>
    public bool SeesContacts => Actor.Has(ReadContacts);

    /// <summary>Whether the one who acts may choose an item. The name of one that stands on a document comes with the right to read that document.</summary>
    public bool SeesItems => Actor.Has(ReadItems);

    /// <summary>Stops a call without a company.</summary>
    public long RequireCompany() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Stops a call without a company or without <paramref name="right"/>.</summary>
    public void Demand(string right)
    {
        RequireCompany();
        Actor.Demand(right);
    }

    /// <summary>Whether the module <paramref name="id"/> is on in the company. An administrator has every right, also those of a module that is off.</summary>
    public bool IsOn(string id) => modules.IsOn(id, Actor.CompanyId);

    /// <summary>Whether the one who acts may see <paramref name="measure"/>: its module is on and its module lets them read what it is made of.</summary>
    public bool Sees(Measure measure) => IsOn(measure.ModuleId) && Actor.Has(measure.Right);

    /// <summary>The figures the one who acts may see.</summary>
    public IReadOnlyList<Measure> Measures() => [.. Measure.All.Where(Sees)];

    /// <summary>The kinds of single values the one who acts may see.</summary>
    public IReadOnlyList<FactKind> Kinds() => [.. Measures().Select(m => m.Kind).Distinct()];

    /// <summary>The figure <paramref name="name"/>, for one who may see it.</summary>
    /// <exception cref="BizException"><c>measure_unknown</c>; <c>forbidden</c> when its module is off or the right to read there is missing.</exception>
    public Measure Require(string? name)
    {
        Demand(ReportsModule.Read);
        var measure = Measure.Find(name) ?? throw new BizException("measure_unknown", "reports.Error.MeasureUnknown") { Field = nameof(ViewDefinition.Measure) };
        return Sees(measure) ? measure : throw new BizException(BizActor.ForbiddenCode, "reports.Error.MeasureForbidden") { Field = nameof(ViewDefinition.Measure) };
    }

    /// <summary>The company that acts.</summary>
    public async Task<CompanyDto> CompanyAsync(CancellationToken ct)
    {
        var id = RequireCompany();
        if (_company is { } known && known.Company == id)
        {
            return known.Dto;
        }

        var dto = await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct);
        _company = (id, dto);
        return dto;
    }

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    /// <summary>The days of <paramref name="period"/>.</summary>
    /// <exception cref="BizException"><c>period_invalid</c>: days of one's own without a first or last day, turned around, or out of reach.</exception>
    public DateSpan SpanOf(PeriodInput? period, DateOnly today)
    {
        var input = period ?? new PeriodInput();
        if (input.Kind != PeriodKind.Custom)
        {
            var day = input.Day ?? today;
            return day > PeriodRules.Min.AddYears(2) && day < PeriodRules.Max.AddYears(-2) ? PeriodRules.Of(input.Kind, day, FiscalStart) : throw Invalid();
        }

        return Own(input.From, input.To);

        static BizException Invalid() => new("period_invalid", "reports.Error.Period") { Field = nameof(PeriodInput.From) };
    }

    /// <summary>The days from <paramref name="from"/> to <paramref name="to"/>.</summary>
    /// <exception cref="BizException"><c>period_invalid</c>.</exception>
    public static DateSpan Own(DateOnly? from, DateOnly? to) =>
        from is { } first && to is { } last && first <= last && first > PeriodRules.Min.AddYears(2) && last < PeriodRules.Max.AddYears(-2)
            ? new DateSpan(first, last)
            : throw new BizException("period_invalid", "reports.Error.Period") { Field = nameof(PeriodInput.From) };

    /// <summary>A period as the pages and the API name it.</summary>
    public ReportPeriodDto PeriodOf(DateSpan span, PeriodKind kind, DateOnly today) =>
        new(kind, span.From, span.To, ReportText.Period(span, kind, FiscalStart, Language), PeriodRules.Runs(span, today));
}
