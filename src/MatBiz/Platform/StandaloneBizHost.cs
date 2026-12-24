using System.Globalization;
using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Devices;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Api;
using Microsoft.AspNetCore.Localization;

namespace MatBiz.Host.Platform;

/// <summary>
/// The standalone MatBiz as MatBiz's host (<see cref="IBizHost"/>): the only class besides the cookie's events that knows the request. The actor of
/// a request with a valid session (K-03, <see cref="SessionCookie"/>) is its person: name, administrator, language, time zone, the channel
/// <see cref="BizChannel.Browser"/>, the company the host resolved for the request (<see cref="ResolveCompanyAsync"/>, the cookie
/// <c>matbiz.company</c>) and the rights of <see cref="IRightsResolver"/> there. Without a session it is <see cref="BizActor.Nobody"/> in the
/// language of the request; an actor of <see cref="RunAs"/> wins.
/// </summary>
public sealed class StandaloneBizHost(IHttpContextAccessor accessor, ActorScope scope, HostSettings settings, TimeProvider clock, RequestCompany company, RequestDevice device) : IBizHost, ICompanyResolvingHost
{
    public BizActor Actor
    {
        get
        {
            if (scope.Current is { } actor)
            {
                return actor;
            }

            var http = accessor.HttpContext;
            if (http is not null && ClientApi.IsClientApi(http))
            {
                return ClientActor(http);
            }

            if (SessionCookie.Current(http) is { } session)
            {
                return new BizActor(
                    session.PersonId,
                    session.Name,
                    company.CompanyId,
                    company.Rights,
                    session.IsAdmin,
                    session.Language,
                    session.TimeZone,
                    BizChannel.Browser,
                    http!.TraceIdentifier);
            }

            var culture = http?.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture ?? CultureInfo.CurrentUICulture;
            return BizActor.Nobody with
            {
                Language = BizLanguages.Normalize(culture.Name),
                CorrelationId = http?.TraceIdentifier ?? string.Empty,
                CompanyId = company.CompanyId,
            };
        }
    }

    // K-16: in the client API only the key counts, never the cookie: a device is its person (channel Device), a key of another program its company
    private BizActor ClientActor(HttpContext http)
    {
        if (device.Device is { } d)
        {
            return new BizActor(d.PersonId, d.Name, company.CompanyId, company.Rights, d.IsAdmin, d.Language, d.TimeZone, BizChannel.Device, http.TraceIdentifier);
        }

        var language = BizLanguages.Normalize((http.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture ?? CultureInfo.CurrentUICulture).Name);
        if (device.Key is { } key)
        {
            return key.ToActor(language, http.TraceIdentifier);
        }

        return BizActor.Nobody with { Language = language, CorrelationId = http.TraceIdentifier };
    }

    public TimeProvider Clock => clock;

    public string ConnectionString => settings.Database.ConnectionString();

    public string DataDirectory => settings.DataDirectory;

    public string BasePath => "/";

    public string Layout => "_Layout";

    public IDisposable RunAs(BizActor actor) => scope.Push(actor);

    public Task ResolveCompanyAsync(CancellationToken ct) => ResolveCompanyForAsync(Actor, ct);

    /// <summary>
    /// Resolves the company of the request for <paramref name="actor"/> (the person of the request) and keeps it for <see cref="Actor"/>: the
    /// wish of the cookie <see cref="CompanyResolver.CookieName"/> when the person may work there, else the last one used, else the only one;
    /// then the person's rights there. An actor with a company keeps it; nobody (no person, no administrator) gets none and costs no query.
    /// </summary>
    public async Task ResolveCompanyForAsync(BizActor actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (accessor.HttpContext is not { } http)
        {
            return;
        }

        // K-16: the client API names its company in a header, never in the cookie; a company the key may not work in is refused (403)
        var api = ClientApi.IsClientApi(http);
        var header = api ? http.Request.Headers[Contracts.Client.ApiHeaders.Company].ToString() : string.Empty;
        Guid? asked = Guid.TryParse(header, out var named) ? named : null;
        if (actor.CompanyId is not null || (actor.PersonId is null && !actor.IsAdmin))
        {
            if (header.Length > 0 && actor.CompanyId is { } fixedCompany)
            {
                // a key of another program belongs to one company: another one named is refused
                var found = asked is null ? null : await http.RequestServices.GetRequiredService<CompanyResolver>().ResolveAsync(null, isAdmin: true, asked, ct);
                device.CompanyRefused = found?.AppId != asked || found?.Id != fixedCompany;
            }

            return;
        }

        // from the request's services: the resolver needs the kernel's database, which needs this host
        var resolver = http.RequestServices.GetRequiredService<CompanyResolver>();
        Guid? wanted = api ? asked : Guid.TryParse(http.Request.Cookies[CompanyResolver.CookieName], out var id) ? id : null;
        var resolved = await resolver.ResolveAsync(actor.PersonId, actor.IsAdmin, wanted, ct);
        if (api && header.Length > 0 && (asked is null || resolved?.AppId != asked))
        {
            device.CompanyRefused = true;
            resolved = null;
        }

        company.CompanyId = resolved?.Id;
        company.AppId = resolved?.AppId;
        if (actor.PersonId is { } personId)
        {
            company.Rights = await http.RequestServices.GetRequiredService<IRightsResolver>().ResolveAsync(personId, company.CompanyId, actor.IsAdmin, ct);
        }
    }
}
