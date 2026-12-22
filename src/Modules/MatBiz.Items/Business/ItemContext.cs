using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Modules;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Items.Data;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Items.Business;

/// <summary>
/// What the services of the module share in one call: the actor, the module's database and the kernel's services, each taken when first
/// needed, and the rules every service asks (the company, the purchase prices, the units, the tax profile of the company's country).
/// </summary>
internal sealed class ItemContext(IServiceProvider services)
{
    private IReadOnlyList<LookupValueDto>? _units;
    private TaxProfile? _profile;
    private bool _profileRead;

    public IBizHost Host { get; } = services.GetRequiredService<IBizHost>();

    public ItemsDbContext Db => field ??= services.GetRequiredService<ItemsDbContext>();

    public ISettingValues Settings => field ??= services.GetRequiredService<IModuleSettings<ItemsModule>>();

    public INumbers Numbers => field ??= services.GetRequiredService<INumbers>();

    public ILookups Lookups => field ??= services.GetRequiredService<ILookups>();

    public ICustomFields CustomFields => field ??= services.GetRequiredService<ICustomFields>();

    public IFiles Files => field ??= services.GetRequiredService<IFiles>();

    public IModules Modules => field ??= services.GetRequiredService<IModules>();

    public BizActor Actor => Host.Actor;

    /// <summary>The day of the company's clock (Europe/Berlin unless the actor says otherwise).</summary>
    public DateOnly Today
    {
        get
        {
            var now = Host.Clock.GetUtcNow();
            return DateOnly.FromDateTime(TimeZoneInfo.TryFindSystemTimeZoneById(Actor.TimeZone, out var zone) ? TimeZoneInfo.ConvertTime(now, zone).DateTime : now.UtcDateTime);
        }
    }

    /// <summary>The actor's company.</summary>
    /// <exception cref="BizException"><c>no_company</c>.</exception>
    public long Company => Actor.CompanyId ?? throw new BizException("no_company", "kernel.Error.NoCompany");

    /// <summary>Whether the company keeps purchase prices (<see cref="ItemsModule.UsePurchasePrices"/>).</summary>
    public bool UsesPurchasePrices => Settings.Get(ItemsModule.UsePurchasePrices) != "false";

    /// <summary>Whether the actor sees and changes purchase prices: the company keeps them and the actor has the right.</summary>
    public bool SeesPurchasePrices => UsesPurchasePrices && Actor.Has(ItemsModule.PurchasePrices);

    /// <summary>Whether price groups exist: the module contacts (which owns <c>contacts.group</c>) is on.</summary>
    public bool HasPriceGroups => Actor.CompanyId is { } company && Modules.IsOn(ModuleIds.Contacts, company);

    /// <summary>The price mode of a new item (<see cref="ItemsModule.PriceModeSetting"/>).</summary>
    public PriceMode DefaultPriceMode => Enum.TryParse<PriceMode>(Settings.Get(ItemsModule.PriceModeSetting), out var mode) ? mode : PriceMode.Net;

    /// <summary>The rate class of a new item (<see cref="ItemsModule.DefaultRateClass"/>).</summary>
    public string DefaultRateClass => Settings.Get(ItemsModule.DefaultRateClass) is { Length: > 0 } rate ? rate : TaxRateClasses.Standard;

    /// <summary>Demands a right of the module.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public void Demand(string right) => Actor.Demand(right);

    /// <summary>Every unit of the company, inactive ones too (their labels are still shown).</summary>
    public async Task<IReadOnlyList<LookupValueDto>> UnitsAsync(CancellationToken ct) =>
        _units ??= await Lookups.ValuesAsync(ItemsModule.UnitList, includeInactive: true, ct);

    /// <summary>The label of a unit; the key itself when the list does not know it.</summary>
    public async Task<string> UnitLabelAsync(string key, CancellationToken ct) =>
        (await UnitsAsync(ct)).FirstOrDefault(u => u.Key == key)?.Label ?? key;

    /// <summary>The labels of every unit by key.</summary>
    public async Task<IReadOnlyDictionary<string, string>> UnitLabelsAsync(CancellationToken ct) =>
        (await UnitsAsync(ct)).ToDictionary(u => u.Key, u => u.Label, StringComparer.Ordinal);

    /// <summary>The tax profile of the company's country; null when MatBiz has none for it.</summary>
    public async Task<TaxProfile?> ProfileAsync(CancellationToken ct)
    {
        if (!_profileRead)
        {
            var company = await services.GetRequiredService<ICompanyReader>().CurrentAsync(ct);
            _profile = TaxProfiles.Find(company.Country);
            _profileRead = true;
        }

        return _profile;
    }

    /// <summary>The percent of every rate class on <paramref name="day"/> in the company's country (none without a profile).</summary>
    public async Task<IReadOnlyDictionary<string, decimal>> RatesAsync(DateOnly day, CancellationToken ct)
    {
        var profile = await ProfileAsync(ct);
        var rates = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var rate in profile?.Rates.Where(r => r.Country == profile.Country && r.Applies(day)) ?? [])
        {
            rates[rate.RateClass] = rate.Percent;
        }

        return rates;
    }

    /// <summary>The rate classes an item may carry: those of the company's profile (Germany's without one).</summary>
    public async Task<IReadOnlyList<string>> RateClassesAsync(CancellationToken ct)
    {
        var profile = await ProfileAsync(ct) ?? TaxProfiles.Germany;
        return [.. profile.Rates.Select(r => r.RateClass).Distinct(StringComparer.Ordinal)];
    }
}
