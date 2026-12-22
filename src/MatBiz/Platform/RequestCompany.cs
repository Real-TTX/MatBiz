using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Host.Platform;

/// <summary>The company of the current request, as <see cref="RequestCompanyMiddleware"/> resolved it (scoped); <see cref="StandaloneBizHost"/> puts it into the actor.</summary>
public sealed class RequestCompany
{
    /// <summary>The key of the company; null when the request works in none.</summary>
    public long? CompanyId { get; set; }
}

/// <summary>
/// Asks <see cref="CompanyResolver"/> once per request which company it works in (K-02): the wish is the cookie
/// <see cref="CompanyResolver.CookieName"/>, checked anew every time. Nobody (no person, no administrator) gets no company and costs no
/// database query.
/// </summary>
public sealed class RequestCompanyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, IBizHost host, RequestCompany company)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(company);
        var actor = host.Actor;
        if (actor.CompanyId is null && (actor.PersonId is not null || actor.IsAdmin))
        {
            Guid? wanted = Guid.TryParse(http.Request.Cookies[CompanyResolver.CookieName], out var id) ? id : null;
            var resolver = http.RequestServices.GetRequiredService<CompanyResolver>();
            company.CompanyId = (await resolver.ResolveAsync(actor.PersonId, actor.IsAdmin, wanted, http.RequestAborted))?.Id;
        }

        await next(http);
    }
}
