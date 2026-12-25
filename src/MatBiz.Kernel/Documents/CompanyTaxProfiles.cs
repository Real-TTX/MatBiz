using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// <see cref="ITaxProfiles"/>: the profile of the company's country (<see cref="TaxProfiles.Find"/>, <c>DE</c> when MatBiz has none for the country)
/// with the data of the <see cref="ITaxProfileSource"/>s of the modules that are on, once per scope.
/// </summary>
internal sealed class CompanyTaxProfiles(IBizHost host, ICompanyReader companies, IModules modules, IServiceProvider services) : ITaxProfiles
{
    private (long Company, TaxProfile Profile, bool UsesOss, CompanyDto Data)? _cached;

    public async Task<TaxProfile> ForCompanyAsync(CancellationToken ct = default) => (await LoadAsync(ct)).Profile;

    public async Task<PriceRates> PriceRatesAsync(DateOnly day, CancellationToken ct = default)
    {
        var (_, profile, _, company) = await LoadAsync(ct);
        return new PriceRates(profile, company.SmallBusiness, day);
    }

    public async Task<TaxSituation> SituationAsync(TaxDirection direction, DocumentPartyDto? partner, SupplyKind supply = SupplyKind.Goods, CancellationToken ct = default)
    {
        var (_, profile, usesOss, company) = await LoadAsync(ct);
        var country = string.IsNullOrWhiteSpace(partner?.Country) ? profile.Country : partner.Country.Trim().ToUpperInvariant();

        // a company in a country MatBiz has no profile for works with the German one (X-04): a partner in its own country, or with a VAT ID of
        // it, is domestic all the same, not an export or a supply into another member state (the document says the country has no rules yet)
        var own = EuCountries.Normalize(company.Country);
        if (TaxProfiles.Find(own) is null && (EuCountries.Normalize(country) == own || VatId.Country(partner?.VatId) == own))
        {
            country = profile.Country;
        }

        return new TaxSituation(
            direction,
            company.SmallBusiness,
            company.VatId,
            usesOss,
            country,
            partner?.IsBusiness ?? false,
            partner?.VatId,
            supply);
    }

    private async Task<(long Company, TaxProfile Profile, bool UsesOss, CompanyDto Data)> LoadAsync(CancellationToken ct)
    {
        var companyId = host.Actor.CompanyId ?? throw new Contracts.BizException("no_company", "kernel.Error.NoCompany");
        if (_cached is { } cached && cached.Company == companyId)
        {
            return cached;
        }

        var company = await companies.CurrentAsync(ct);
        var profile = TaxProfiles.Find(company.Country) ?? TaxProfiles.Germany;
        var usesOss = false;
        foreach (var source in RecordParts.Of<TaxProfileSourceDefinition>(modules, companyId, d => d.ModuleId))
        {
            var data = await RecordParts.Make<ITaxProfileSource>(services, source.Implementation).DataAsync(profile, ct);
            profile = profile.WithOwn(data.Rates, data.Cases, data.Notes);
            usesOss = data.UsesOss ?? usesOss;
        }

        _cached = (companyId, profile, usesOss, company);
        return _cached.Value;
    }
}
