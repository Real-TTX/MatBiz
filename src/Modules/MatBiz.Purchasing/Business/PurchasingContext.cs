using System.Data.Common;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Reading;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Purchasing.Data;
using MatBiz.Purchasing.Models;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// What the services of the module share in one call: the actor, the module's database, the documents of the core and the readers of the other modules,
/// each taken when first needed.
/// </summary>
internal sealed class PurchasingContext(IServiceProvider services)
{
    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public PurchasingDbContext Db => field ??= services.GetRequiredService<PurchasingDbContext>();

    public IDocuments Documents => field ??= services.GetRequiredService<IDocuments>();

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<PurchasingModule>>();

    public IDocumentEditor Editor => field ??= services.GetRequiredService<IDocumentEditor>();

    public PurchasingDefaults Defaults => field ??= services.GetRequiredService<PurchasingDefaults>();

    public ITaxProfiles Taxes => field ??= services.GetRequiredService<ITaxProfiles>();

    /// <summary>The contacts, asked anew each time like the two below: the kernel answers with the module's or the empty reader.</summary>
    public IContactReader Contacts => services.GetRequiredService<IContactReader>();

    public IItemReader Items => services.GetRequiredService<IItemReader>();

    public IStockReader Stock => services.GetRequiredService<IStockReader>();

    public BizActor Actor => Host.Actor;

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Demands a right of the module and a company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public void Demand(string right)
    {
        Actor.Demand(right);
        _ = Company;
    }

    /// <summary>
    /// The person who acts, able to read orders for as long as the result lives: whoever only books goods in works on an order whose prices nobody
    /// shows him. What is read inside must leave without a price.
    /// </summary>
    public IDisposable ReadOrders() =>
        Host.RunAs(Actor with { Rights = new HashSet<string>(Actor.Rights, StringComparer.Ordinal) { PurchasingRights.Read, PurchasingRights.Receive } });

    public IFiles Files => field ??= services.GetRequiredService<IFiles>();

    public ILookups Lookups => field ??= services.GetRequiredService<ILookups>();

    public IPeriodLocks Periods => services.GetRequiredService<IPeriodLocks>();

    public IInvoiceFileReader Reader => field ??= services.GetRequiredService<IInvoiceFileReader>();

    /// <summary>What is known of the file a draft is being made of, while it is made: the handler of the document stores it with the draft (W-04).</summary>
    public InvoiceImport? Importing { get; set; }

    /// <summary>The database of the module in the transaction of the document core.</summary>
    public Task<PurchasingDbContext> JoinAsync(DbConnection connection, DbTransaction transaction, CancellationToken ct) =>
        services.JoinAsync<PurchasingDbContext>(connection, transaction, ct);

    private (long Company, IReadOnlyDictionary<string, string> Labels)? _categories;

    /// <summary>The names of the cost categories by their keys (writes nothing, so a handler may ask).</summary>
    public async Task<IReadOnlyDictionary<string, string>> CostCategoriesAsync(CancellationToken ct)
    {
        if (_categories is not { } known || known.Company != Company)
        {
            known = (Company, await Lookups.LabelsAsync(SupplierInvoiceTypes.CostCategories, ct));
            _categories = known;
        }

        return known.Labels;
    }

    /// <summary>The company of the actor.</summary>
    public Task<CompanyDto> CompanyAsync(CancellationToken ct) => services.GetRequiredService<ICompanyReader>().CurrentAsync(ct);

    /// <summary>
    /// The person who acts with the rights of the module <paramref name="rights"/> for as long as the result lives: what the module reads or moves itself
    /// after it checked the right of the call.
    /// </summary>
    public IDisposable With(params string[] rights) =>
        Host.RunAs(Actor with { Rights = new HashSet<string>(Actor.Rights.Concat(rights), StringComparer.Ordinal) });

    /// <summary>Today in the company.</summary>
    public Task<DateOnly> TodayAsync(CancellationToken ct) => services.GetRequiredService<ICompanyClock>().TodayAsync(ct);

    /// <summary>The currency of the company.</summary>
    public async Task<string> CurrencyAsync(CancellationToken ct) => (await CompanyAsync(ct)).Currency;
}

/// <summary>The errors of the module: a code, a text of the catalogue and the field of the input it belongs to.</summary>
internal static class PurchasingError
{
    public static BizException Of(string code, string key, string? field, params object[] args) => new(code, key, args) { Field = field };

    /// <summary>The trimmed text, null for an empty one, refused when it is longer than <paramref name="max"/>.</summary>
    public static string? Clean(string? text, int max, string field)
    {
        var clean = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return clean is null || clean.Length <= max ? clean : throw Of("too_long", "purchasing.Error.TooLong", field, max);
    }
}
