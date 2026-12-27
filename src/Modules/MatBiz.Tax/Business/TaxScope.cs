using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Tax.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>What the services of the module share in one call: who acts, the company with its tax profile, today, the settings and the words for things.</summary>
internal sealed class TaxScope(IServiceProvider services, TaxDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<TaxModule> settings)
{
    private (long Company, CompanyDto Dto)? _company;
    private HashSet<string>? _readable;

    public TaxDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public IServiceProvider Services => services;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    public IDocuments Documents => services.GetRequiredService<IDocuments>();

    /// <summary>How long the periods of the company's return are.</summary>
    public TaxPeriodKind PeriodKind => Enum.TryParse<TaxPeriodKind>(settings.Get(TaxModule.VatPeriod), out var kind) ? kind : TaxPeriodKind.Month;

    /// <summary>Whether the company has a month more to hand in its return.</summary>
    public bool Extension => settings.GetBool(TaxModule.VatExtension);

    /// <summary>The day of the month the return is due.</summary>
    public int DueDay => Math.Clamp(settings.GetInt(TaxModule.VatDueDay, 10), 1, 31);

    /// <summary>Whether the company takes part in the one-stop shop.</summary>
    public bool OssEnabled => settings.GetBool(TaxModule.OssEnabled);

    /// <summary>The net distance sales of a year from which on the goods are taxed where they go.</summary>
    public decimal OssThreshold => settings.GetDecimal(TaxModule.OssThreshold, 10_000m);

    /// <summary>How many days after its end a month waits for its closing before it is a thing to do; 0 for never.</summary>
    public int LockAfterDays => Math.Clamp(settings.GetInt(TaxModule.LockRemindDays, 40), 0, 365);

    /// <summary>How many years papers of a rule are kept: what the company set, else the law as MatBiz knows it.</summary>
    public int RetentionYears(RetentionRule rule) => Math.Clamp(
        settings.GetInt(rule.Key switch { "books" => TaxModule.RetentionBooks, "letters" => TaxModule.RetentionLetters, _ => TaxModule.RetentionVouchers }, rule.Years), 1, 100);

    /// <summary>
    /// Acts as MatBiz itself in the company, in the language and time of the one who asked: for what is there whoever may see it. The caller checked its right before.
    /// </summary>
    public IDisposable AsMatBiz(string? language = null) => host.RunAs(BizActor.System(RequireCompany()) with { Language = language ?? Actor.Language, TimeZone = Actor.TimeZone });

    /// <summary>The value the company chose itself for a setting; null while it has none.</summary>
    public string? OwnSetting(string key) => settings.GetOwn(key);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public Task<TaxProfile> ProfileAsync(CancellationToken ct) => services.GetRequiredService<ITaxProfiles>().ForCompanyAsync(ct);

    public async Task<CompanyDto> CompanyAsync(CancellationToken ct)
    {
        var id = RequireCompany();
        if (_company is not { } known || known.Company != id)
        {
            _company = known = (id, await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct));
        }

        return known.Dto;
    }

    /// <summary>The currency the tax office counts in: of the country when MatBiz knows it, else the one of the company.</summary>
    public async Task<string> CurrencyAsync(CancellationToken ct) => (await CompanyAsync(ct)) is var company && TaxProfiles.Find(company.Country) is { } known ? known.Currency : company.Currency;

    /// <summary>The form of the company's country for <paramref name="year"/>; null when MatBiz has none.</summary>
    public async Task<VatReturnForm?> FormAsync(int year, CancellationToken ct) => VatReturnForm.Find((await CompanyAsync(ct)).Country, year);

    public long RequireCompany() => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Stops a call without a company or without <paramref name="right"/>.</summary>
    public void Demand(string right)
    {
        RequireCompany();
        Actor.Demand(right);
    }

    public static BizException NotFound() => new("not_found", "tax.Error.NotFound");

    /// <summary>A text of the module in the language of the reader.</summary>
    public string T(string key, params object[] args) => Text.In(Language, key, args);

    /// <summary>The name of a tax case in the country of <paramref name="profile"/>.</summary>
    public string CaseName(TaxProfile profile, string caseKey) => TaxTexts.Get(profile.CaseNameKey(caseKey), Language);

    /// <summary>The name of a country in the language of the reader.</summary>
    public string CountryName(string country) => country.Length == 0 ? T("tax.Oss.NoCountry") : TextCatalog.Find("places.Country." + country, Language) ?? country;

    /// <summary>An amount as people read it.</summary>
    public string Money(decimal amount, string currency) => HomeClock.Money(amount, currency, HomeClock.CultureOf(Language));

    /// <summary>The name of a period: "November 2026", "4. Quartal 2026".</summary>
    public string PeriodName(TaxPeriod period) => PeriodName(period, Language);

    /// <summary>The same in a language of one's own.</summary>
    public static string PeriodName(TaxPeriod period, string language) => period.Kind == TaxPeriodKind.Month
        ? period.First.ToString("MMMM yyyy", HomeClock.CultureOf(language))
        : Text.In(language, "tax.Period.Quarter", period.Number.ToString(CultureInfo.InvariantCulture), period.Year.ToString(CultureInfo.InvariantCulture));

    /// <summary>The page of a document; null for somebody who may not read documents of its type, and while its module is off.</summary>
    public async Task<string?> HrefAsync(string? type, Guid id, CancellationToken ct) =>
        await ReadsAsync(type, ct) ? services.GetRequiredService<IRecordLinks>().HrefOf(new RecordRef(type!, id)) : null;

    /// <summary>
    /// Whether the one who acts learns number and partner of a document of <paramref name="type"/>: who may read documents of it, and who makes the returns (the check names them too). The figures are for
    /// everybody with <see cref="TaxModule.Read"/>.
    /// </summary>
    public async Task<bool> NamesAsync(string? type, CancellationToken ct) => Actor.Has(TaxModule.Returns) || await ReadsAsync(type, ct);

    /// <summary>Whether the one who acts may read documents of <paramref name="type"/>; false while its module is off.</summary>
    public async Task<bool> ReadsAsync(string? type, CancellationToken ct)
    {
        _readable ??= [.. (await Documents.TypesAsync(ct)).Select(t => t.Id)];
        return type is not null && _readable.Contains(type);
    }
}
