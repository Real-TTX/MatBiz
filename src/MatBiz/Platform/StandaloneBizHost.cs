using System.Globalization;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Localization;

namespace MatBiz.Host.Platform;

/// <summary>
/// The standalone MatBiz as MatBiz's host (<see cref="IBizHost"/>): the only class that knows the request. Until K-03 brings accounts the
/// actor of a request is always <see cref="BizActor.Nobody"/> in the language of the request, in the company <see cref="RequestCompanyMiddleware"/>
/// resolved for it (none for nobody); an actor of <see cref="RunAs"/> wins.
/// </summary>
public sealed class StandaloneBizHost(IHttpContextAccessor accessor, ActorScope scope, HostSettings settings, TimeProvider clock, RequestCompany company) : IBizHost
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
            var culture = http?.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture ?? CultureInfo.CurrentUICulture;
            return BizActor.Nobody with
            {
                Language = BizLanguages.Normalize(culture.Name),
                CorrelationId = http?.TraceIdentifier ?? string.Empty,
                CompanyId = company.CompanyId,
            };
        }
    }

    public TimeProvider Clock => clock;

    public string ConnectionString => settings.Database.ConnectionString();

    public string DataDirectory => settings.DataDirectory;

    public string BasePath => "/";

    public string Layout => "_Layout";

    public IDisposable RunAs(BizActor actor) => scope.Push(actor);
}
