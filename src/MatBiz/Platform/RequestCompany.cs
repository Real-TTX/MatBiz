using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Host.Platform;

/// <summary>The company of the current request, as the host resolved it (scoped); <see cref="StandaloneBizHost"/> puts it into the actor.</summary>
public sealed class RequestCompany
{
    /// <summary>The key of the company; null when the request works in none.</summary>
    public long? CompanyId { get; set; }

    /// <summary>The id of that company outside the database; null when the request works in none.</summary>
    public Guid? AppId { get; set; }

    /// <summary>The rights of the person of the request in that company (K-03, <c>IRightsResolver</c>); empty until resolved.</summary>
    public IReadOnlySet<string> Rights { get; set; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>A host that finds the company of a request itself, once per request (<see cref="RequestCompanyMiddleware"/>). A host whose actor is fixed has no need to.</summary>
public interface ICompanyResolvingHost
{
    /// <summary>Asks <see cref="CompanyResolver"/> which company the current request works in and keeps the answer for the actor.</summary>
    Task ResolveCompanyAsync(CancellationToken ct);
}

/// <summary>
/// Lets the host resolve the company of every request once, before the pages and the API (K-02): the wish is the cookie
/// <see cref="CompanyResolver.CookieName"/>, checked anew every time.
/// </summary>
public sealed class RequestCompanyMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, IBizHost host)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (host is ICompanyResolvingHost resolving)
        {
            await resolving.ResolveCompanyAsync(http.RequestAborted);
        }

        await next(http);
    }
}
