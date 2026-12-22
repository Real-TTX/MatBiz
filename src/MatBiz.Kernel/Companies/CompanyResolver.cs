using MatBiz.Contracts.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Companies;

/// <summary>
/// Which company a call works in (K-02). The host asks once per request and fills <c>BizActor.CompanyId</c> with the answer; the wish comes
/// from the browser's cookie <see cref="CookieName"/> (only the company's id, checked anew on every request) and later from a device's header
/// (K-16). It never trusts the wish: an inactive company or one the person is no member of is not chosen.
/// </summary>
public sealed class CompanyResolver
{
    /// <summary>The cookie that holds the id of the company the browser wants to work in.</summary>
    public const string CookieName = "matbiz.company";

    private readonly KernelDbContext _db;

    internal CompanyResolver(KernelDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// The company of a request: <paramref name="wantedAppId"/> when the person may work there (a member, or an administrator) and it is
    /// active; else the one the person used last; else the only one it is a member of (an administrator too, who may enter every other one);
    /// else the only one it may work in; else none.
    /// </summary>
    /// <param name="personId">The person; null for nobody (then only an administrator without a person, the system, gets a company).</param>
    /// <param name="isAdmin">An administrator of the installation: works in every company without a membership.</param>
    /// <param name="wantedAppId">The company asked for (cookie, header); null for none.</param>
    /// <param name="ct">The cancellation.</param>
    public async Task<ResolvedCompany?> ResolveAsync(long? personId, bool isAdmin, Guid? wantedAppId, CancellationToken ct = default)
    {
        if (personId is null && !isAdmin)
        {
            return null;
        }

        var active = _db.Set<Company>().AsNoTracking().Where(c => c.IsActive);
        var members = _db.Set<CompanyMember>().AsNoTracking().Where(m => m.PersonId == personId);
        var allowed = isAdmin ? active : active.Where(c => members.Any(m => m.CompanyId == c.Id));

        if (wantedAppId is { } wanted
            && await allowed.Where(c => c.AppId == wanted).Select(c => new ResolvedCompany(c.Id, c.AppId)).FirstOrDefaultAsync(ct) is { } asked)
        {
            return asked;
        }

        if (personId is not null)
        {
            var last = await members
                .Where(m => m.LastUsedDate != null)
                .Join(active, m => m.CompanyId, c => c.Id, (m, c) => new { c.Id, c.AppId, m.LastUsedDate })
                .OrderByDescending(x => x.LastUsedDate)
                .Select(x => new ResolvedCompany(x.Id, x.AppId))
                .FirstOrDefaultAsync(ct);
            if (last is not null)
            {
                return last;
            }
        }

        if (isAdmin && personId is not null)
        {
            // an administrator who belongs to one company works there, not nowhere, when the installation has others (X-04: demo companies)
            var own = await active.Where(c => members.Any(m => m.CompanyId == c.Id)).OrderBy(c => c.Id).Take(2)
                .Select(c => new ResolvedCompany(c.Id, c.AppId)).ToListAsync(ct);
            if (own.Count == 1)
            {
                return own[0];
            }
        }

        var two = await allowed.OrderBy(c => c.Id).Take(2).Select(c => new ResolvedCompany(c.Id, c.AppId)).ToListAsync(ct);
        return two.Count == 1 ? two[0] : null;
    }
}

/// <summary>The read contract of the company's master data (<see cref="ICompanyReader"/>): always the actor's company, through <see cref="CompanyService"/>.</summary>
internal sealed class CompanyReader(CompanyService companies) : ICompanyReader
{
    public Task<CompanyDto> CurrentAsync(CancellationToken ct = default) => companies.CurrentAsync(ct);

    public Task<CompanyLogoDto?> LogoAsync(CancellationToken ct = default) => companies.LogoAsync(ct);
}

/// <summary>Registering the companies (called by <c>AddMatBizKernel</c>).</summary>
internal static class CompanyServices
{
    public static void AddCompanies(IServiceCollection services)
    {
        services.AddScoped(sp => new CompanyService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetServices<ICompanySetupStep>()));
        services.AddScoped(sp => new CompanyMemberService(
            sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>(), sp.GetServices<ICompanyMemberStep>()));
        services.AddScoped(sp => new CompanyResolver(sp.GetRequiredService<KernelDbContext>()));
        services.AddScoped<ICompanyReader>(sp => new CompanyReader(sp.GetRequiredService<CompanyService>()));
        services.AddScoped<ICompanyClock>(sp => new CompanyClock(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<KernelDbContext>()));
        services.AddDemoData<CompanyDemo>();
        services.AddDemoData<CountryCompaniesDemo>();
    }
}
