using MatBiz.Accounting.Data;
using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.People;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Accounting.Business;

/// <summary>
/// What the services of the module share in one call: the database, who acts, the company, its books. The contracts of other modules are asked for when they are needed: which one answers depends on the
/// company that acts.
/// </summary>
internal sealed class AccountingScope(IServiceProvider services, AccountingDbContext db, IBizHost host, ICompanyClock clock)
{
    public AccountingDbContext Db => db;

    public IServiceProvider Services => services;

    public BizActor Actor => host.Actor;

    public string Language => host.Actor.Language;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IDatevAccounts Datev => Service<IDatevAccounts>();

    public T Service<T>()
        where T : notnull => services.GetRequiredService<T>();

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public Task<CompanyDto> CompanyAsync(CancellationToken ct) => Service<ICompanyReader>().CurrentAsync(ct);

    public Task<TaxProfile> ProfileAsync(CancellationToken ct) => Service<ITaxProfiles>().ForCompanyAsync(ct);

    /// <summary>A text in the language of the one who acts.</summary>
    public string T(string key, params object[] args) => Text.In(Language, key, args);

    /// <summary>Stops a call without a company or without one of <paramref name="rights"/>.</summary>
    public void Demand(params string[] rights)
    {
        if (Actor.CompanyId is null)
        {
            throw new BizException("no_company", "kernel.Error.NoCompany");
        }

        foreach (var right in rights)
        {
            Actor.Demand(right);
        }
    }

    public bool May(string right) => Actor.CompanyId is not null && Actor.Has(right);

    /// <summary>The books of the company; null while nobody set them up.</summary>
    public Task<Books?> BooksAsync(CancellationToken ct) => db.Books.AsNoTracking().FirstOrDefaultAsync(ct);

    /// <summary>The books of the company.</summary>
    /// <exception cref="BizException"><c>not_set_up</c>.</exception>
    public async Task<Books> RequireBooksAsync(CancellationToken ct) => await BooksAsync(ct) ?? throw new BizException("not_set_up", "accounting.Error.NotSetUp");

    /// <summary>The last day of the months whose books are closed; null for none. Months are closed in their order, so there is one last.</summary>
    public async Task<DateOnly?> ClosedUntilAsync(CancellationToken ct) =>
        await db.Period.AsNoTracking().OrderByDescending(p => p.Year).ThenByDescending(p => p.Month).Select(p => new { p.Year, p.Month }).FirstOrDefaultAsync(ct) is { } last
            ? LastDay(last.Year, last.Month) : null;

    /// <summary>Holds the journal until the transaction ends: entries, closings and what they decide by come one after the other.</summary>
    public Task HoldAsync(CancellationToken ct) => db.LockAllAsync<JournalEntry>(ct);

    /// <summary>What a tax is called: "Umsatzsteuer: Steuerpflichtig, 19 %".</summary>
    public static string TaxLabel(LedgerTax tax, TaxProfile profile, string language) => Text.In(language, "accounting.TaxRole." + tax.Role, CaseLabel(tax.TaxCase, tax.Percent, profile, language));

    /// <summary>What a tax case and rate are called: "Steuerpflichtig, 19 %".</summary>
    public static string CaseLabel(string taxCase, decimal? percent, TaxProfile profile, string language)
    {
        // a case the company no longer has keeps its key: old entries name it
        var name = profile.Case(taxCase) is null ? taxCase : TaxTexts.Get(profile.CaseNameKey(taxCase), language);
        return percent is { } rate && (rate != 0m || profile.Case(taxCase)?.RateRule is not (null or TaxRateRule.None)) ? name + ", " + rate.ToString("0.##", HomeClock.CultureOf(language)) + "\u00a0%" : name;
    }

    /// <summary>The names of people by their id.</summary>
    public async Task<IReadOnlyDictionary<long, string>> PeopleAsync(IEnumerable<long?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<long>().Distinct().ToList();
        return wanted.Count == 0 ? new Dictionary<long, string>() : (await Service<IPeopleReader>().FindAsync(wanted, ct)).ToDictionary(p => p.PersonId, p => p.Name);
    }

    /// <summary>The keys of the payments that name a document: one over several stands at the first of them only.</summary>
    public async Task<IReadOnlyList<string>> PaymentKeysAsync(Guid document, CancellationToken ct) =>
        [.. (await Service<IReceivablesReader>().PaymentsOfAsync([document], ct)).SelectMany(p => new[] { LedgerSources.PaymentKey(p.Id), LedgerSources.WriteOffKey(p.Id), LedgerSources.FeeKey(p.Id) })];

    public static DateOnly LastDay(int year, int month) => new DateOnly(year, month, 1).AddMonths(1).AddDays(-1);

    public static Guid NewId(Guid? chosen) => chosen is { } id && id != Guid.Empty ? id : Guid.CreateVersion7();

    public static BizException NotFound() => new("not_found", "accounting.Error.NotFound");

    /// <summary>A refusal at a field.</summary>
    public static BizException At(string field, string code, string textKey, params object[] args) => new(code, textKey, args) { Field = field };

    /// <summary>An id that belongs to something else already.</summary>
    public static BizException Taken() => new("id_taken", "kernel.Error.IdTaken") { Field = "Id" };

    /// <summary>A text trimmed.</summary>
    /// <exception cref="BizException"><c>required</c>, <c>too_long</c> at <paramref name="field"/>.</exception>
    public static string Require(string? text, int max, string field, string requiredKey)
    {
        var clean = text?.Trim();
        return string.IsNullOrEmpty(clean) ? throw At(field, "required", requiredKey) : clean.Length > max ? throw At(field, "too_long", "accounting.Error.TooLong", max) : clean;
    }

    public static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
