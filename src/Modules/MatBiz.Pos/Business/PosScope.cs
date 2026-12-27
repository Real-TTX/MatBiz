using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Pos.Business;

/// <summary>
/// What the services of the module share in one call: the database, who acts, the company, the settings. The contracts of other modules are asked for when they are needed: which
/// one answers depends on the company that acts.
/// </summary>
internal sealed class PosScope(IServiceProvider services, PosDbContext db, IBizHost host, ICompanyClock clock, IModuleSettings<PosModule> settings)
{
    /// <summary>The right of the module contacts to read their names.</summary>
    public const string ReadContacts = "contacts.read";

    /// <summary>More money than any till holds.</summary>
    public const decimal MostMoney = 99_999_999.99m;

    public IServiceProvider Services => services;

    public PosDbContext Db => db;

    public IBizHost Host => host;

    public BizActor Actor => host.Actor;

    public DateTime Now => host.Clock.GetUtcNow().UtcDateTime;

    public IModuleSettings<PosModule> Settings => settings;

    public T Service<T>()
        where T : notnull => services.GetRequiredService<T>();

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

    /// <summary>
    /// Acts as the same person who may also read receipts, until the result is disposed: whoever sells makes a receipt, and the core of the documents works none out, issues or prints none
    /// for somebody who may not read its type. Only around calls the till has allowed itself; what others sold stays behind <see cref="PosRights.Read"/>.
    /// </summary>
    public IDisposable? WithReceipts() => Actor.Has(PosRights.Read) ? null : host.RunAs(Actor with { Rights = new HashSet<string>(Actor.Rights, StringComparer.Ordinal) { PosRights.Read } });

    /// <summary>Whether the one who acts belongs to a company and has <paramref name="right"/>.</summary>
    public bool May(string right) => Actor.CompanyId is not null && Actor.Has(right);

    public Task<DateOnly> TodayAsync(CancellationToken ct) => clock.TodayAsync(ct);

    public Task<CompanyDto> CompanyAsync(CancellationToken ct) => Service<ICompanyReader>().CurrentAsync(ct);

    /// <summary>The names of the locations; empty while the stock is off.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> LocationsAsync(CancellationToken ct)
    {
        var stock = Service<IStockReader>();
        return stock.Available ? (await stock.LocationsAsync(ct)).ToDictionary(l => l.Id, l => l.Name) : new Dictionary<Guid, string>();
    }

    /// <summary>The items of <paramref name="ids"/> that are still there.</summary>
    public async Task<IReadOnlyDictionary<Guid, ItemRef>> ItemsAsync(IEnumerable<Guid> ids, CancellationToken ct) =>
        (await Service<IItemReader>().FindManyAsync([.. ids.Distinct()], ct)).ToDictionary(i => i.AppId);

    /// <summary>The names of people by their id.</summary>
    public async Task<IReadOnlyDictionary<long, string>> PeopleAsync(IEnumerable<long?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<long>().Distinct().ToList();
        return wanted.Count == 0 ? new Dictionary<long, string>() : (await Service<Contracts.People.IPeopleReader>().FindAsync(wanted, ct)).ToDictionary(p => p.PersonId, p => p.Name);
    }

    /// <summary>An amount as the language of <paramref name="language"/> writes it.</summary>
    public static string Money(decimal amount, string currency, string language) => HomeClock.Money(amount, currency, HomeClock.CultureOf(language));

    /// <summary>A text trimmed; null when empty.</summary>
    /// <exception cref="BizException"><c>too_long</c> at <paramref name="field"/>.</exception>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is not null && clean.Length > max ? throw At("too_long", "pos.Error.TooLong", field, max) : clean;
    }

    /// <summary>An amount of money that is not negative, in cents.</summary>
    /// <exception cref="BizException"><c>invalid_amount</c> at <paramref name="field"/>.</exception>
    public static decimal Cash(decimal amount, string field, bool zero = true) =>
        amount < 0m || (!zero && amount == 0m) || amount > MostMoney || decimal.Round(amount, 2) != amount ? throw At("invalid_amount", "pos.Error.Amount", field) : amount;

    public static BizException At(string code, string textKey, string? field, params object[] args) => new(code, textKey, args) { Field = field };

    public static BizException Error(string code, string textKey, params object[] args) => new(code, textKey, args);

    /// <summary>The index a save ran into; null when it was something else.</summary>
    public static string? Taken(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } unique ? unique.ConstraintName ?? string.Empty : null;

    public static T Read<T>(string json)
        where T : class => JsonSerializer.Deserialize<T>(json, BizJson.Options)!;

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, BizJson.Options);
}

/// <summary>Texts that stand on receipts and in reports.</summary>
internal static class PosText
{
    /// <summary>The name of a way to pay.</summary>
    public static string Tender(TenderKind kind, string language) => Text.In(language, "pos.Tender." + kind);
}
