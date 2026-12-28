using System.Data.Common;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Stock;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Pricelists.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Pricelists.Business;

/// <summary>
/// What the services of the module share in one call: the actor, the module's database, the documents of the core and the readers of the other modules, each taken
/// when first needed.
/// </summary>
internal sealed class PricelistsScope(IServiceProvider services)
{
    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public BizActor Actor => Host.Actor;

    public PricelistsDbContext Db => field ??= services.GetRequiredService<PricelistsDbContext>();

    public IDocuments Documents => field ??= services.GetRequiredService<IDocuments>();

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<PricelistsModule>>();

    public ILookups Lookups => field ??= services.GetRequiredService<ILookups>();

    public ITaxProfiles Taxes => field ??= services.GetRequiredService<ITaxProfiles>();

    // which reader answers depends on the company that acts: asked anew each time
    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IStockReader Stock => services.GetRequiredService<IStockReader>();

    public IReceivablesReader Receivables => services.GetRequiredService<IReceivablesReader>();

    public IInvoiceReader Invoices => services.GetRequiredService<IInvoiceReader>();

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Demands rights and a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public void Demand(params string[] rights)
    {
        foreach (var right in rights)
        {
            Actor.Demand(right);
        }

        _ = Company;
    }

    /// <summary>Whether <paramref name="module"/> is on in the actor's company.</summary>
    public bool IsOn(string module) => services.GetRequiredService<IModules>().IsOn(module, Company);

    /// <summary>MatBiz itself in the actor's company for as long as the result lives: a limit counts every order, whatever the one who acts may read.</summary>
    public IDisposable AsSystem() => Host.RunAs(BizActor.System(Company));

    /// <summary>The database of the module in the transaction of the document core.</summary>
    public Task<PricelistsDbContext> JoinAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct) =>
        services.JoinAsync<PricelistsDbContext>(connection, transaction, ct);

    public Task<CompanyDto> CompanyAsync(CancellationToken ct) => services.GetRequiredService<ICompanyReader>().CurrentAsync(ct);

    /// <summary>The credit limit of the settings, for a customer without one of its own; null for none.</summary>
    public decimal? DefaultLimit => Settings.GetDecimal(PricelistsModule.DefaultLimitKey, -1m) is var limit and >= 0m ? limit : null;

    /// <summary>The currency of the company.</summary>
    public async Task<string> CurrencyAsync(CancellationToken ct) => (await CompanyAsync(ct)).Currency;

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    /// <summary>The price group of a contact as a document sees it: its price group, else its group; null without one.</summary>
    public async Task<string?> PriceGroupAsync(Guid contact, CancellationToken ct) =>
        await Contacts.SnapshotAsync(contact, null, ct) is { PriceGroup: { Length: > 0 } group } ? group : (await Contacts.FindAsync(contact, ct))?.Group;
}

/// <summary>The feature of the bins: there are only bins where there are locations.</summary>
internal sealed class StockIsOn(IModules modules) : IFeatureCondition
{
    public Task<bool> IsAvailableAsync(long companyId, CancellationToken ct) => Task.FromResult(modules.IsOn(ModuleIds.Stock, companyId));
}

/// <summary>The errors of the module: a code, a text of the catalogue and the field of the input it belongs to.</summary>
internal static class PricelistError
{
    public static BizException Of(string code, string key, string? field, params object[] args) => new(code, key, args) { Field = field };

    /// <summary>The trimmed text, null for an empty one, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is null || clean.Length <= max ? clean : throw Of("too_long", "pricelists.Error.TooLong", field, max);
    }

    /// <summary>The trimmed text, refused when it is empty.</summary>
    public static string Need(string? text, int max, string field, string key) => Clean(text, max, field) ?? throw Of("required", key, field);

    public static BizException ListNotFound() => new("not_found", "pricelists.Error.ListNotFound");

    public static BizException LineNotFound() => new("not_found", "pricelists.Error.LineNotFound");

    public static BizException AssignmentNotFound() => new("not_found", "pricelists.Error.AssignmentNotFound");

    public static BizException ContactNotFound() => new("not_found", "pricelists.Error.ContactNotFound");

    public static BizException ItemNotFound() => new("not_found", "pricelists.Error.ItemNotFound");

    public static BizException BinNotFound() => new("not_found", "pricelists.Error.BinNotFound");
}
