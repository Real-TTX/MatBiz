using System.Collections.Concurrent;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Support;

/// <summary>
/// The test door, only in this project: stands in front of the host's <see cref="IBizHost"/> and, for a request that carries
/// <see cref="Header"/> with a value <see cref="BizFactory.ClientAs"/> handed out, answers with that client's actor. An actor of
/// <see cref="IBizHost.RunAs"/> still wins, everything else goes to the host. An actor made without a company (<see cref="TestActors.Member"/>)
/// gets the company the host resolved for the request, as a signed-in person will with K-03. The product has no such door
/// (<c>DoorTests.The_product_has_no_test_door</c>).
/// </summary>
internal sealed class TestBizHost(IBizHost inner, IHttpContextAccessor accessor, ActorScope scope, ConcurrentDictionary<string, BizActor> actors) : IBizHost, ICompanyResolvingHost
{
    /// <summary>The header with the random value of a client of <see cref="BizFactory.ClientAs"/>.</summary>
    public const string Header = "X-MatBiz-Test-Actor";

    public BizActor Actor
    {
        get
        {
            if (scope.Current is null
                && accessor.HttpContext is { } http
                && http.Request.Headers[Header].ToString() is { Length: > 0 } token
                && actors.TryGetValue(token, out var actor))
            {
                // an actor without a company works in the one the host resolved for the request (K-02: the cookie, the memberships)
                return actor with { CorrelationId = http.TraceIdentifier, CompanyId = actor.CompanyId ?? inner.Actor.CompanyId };
            }

            return inner.Actor;
        }
    }

    public TimeProvider Clock => inner.Clock;

    public string ConnectionString => inner.ConnectionString;

    public string DataDirectory => inner.DataDirectory;

    public string BasePath => inner.BasePath;

    public string Layout => inner.Layout;

    public IDisposable RunAs(BizActor actor) => inner.RunAs(actor);

    /// <summary>The host resolves the company of the request for the actor of the door, as it will for a signed-in person.</summary>
    public Task ResolveCompanyAsync(CancellationToken ct) => inner switch
    {
        StandaloneBizHost standalone => standalone.ResolveCompanyForAsync(Actor, ct),
        ICompanyResolvingHost resolving => resolving.ResolveCompanyAsync(ct),
        _ => Task.CompletedTask,
    };

    /// <summary>Puts the door in front of the last <see cref="IBizHost"/> the host registered, whatever way it registered it.</summary>
    public static void Install(IServiceCollection services, ConcurrentDictionary<string, BizActor> actors)
    {
        var original = services.LastOrDefault(d => d.ServiceType == typeof(IBizHost))
            ?? throw new InvalidOperationException("The host registered no IBizHost.");
        services.Remove(original);
        services.Add(new ServiceDescriptor(
            typeof(IBizHost),
            sp => new TestBizHost(Create(original, sp), sp.GetRequiredService<IHttpContextAccessor>(), sp.GetRequiredService<ActorScope>(), actors),
            original.Lifetime));
    }

    private static IBizHost Create(ServiceDescriptor original, IServiceProvider sp) => (IBizHost)(
        original.ImplementationInstance
        ?? original.ImplementationFactory?.Invoke(sp)
        ?? ActivatorUtilities.CreateInstance(sp, original.ImplementationType
            ?? throw new InvalidOperationException("The IBizHost of the host cannot be built.")));
}

/// <summary>What a service sees of the one who acts, as the probe <see cref="ActorProbe.Path"/> answers it.</summary>
public sealed record ActorSeen(long? PersonId, string DisplayName, long? CompanyId, string[] Rights, bool IsAdmin, string Channel);

/// <summary>
/// A test service that reads the actor through <see cref="IBizHost"/> like every service of a module, and the endpoint
/// <see cref="Path"/> that answers it for a request (test project only).
/// </summary>
public sealed class ActorProbe(IBizHost host)
{
    /// <summary>The probe's address in the app of a <see cref="BizFactory"/>.</summary>
    public const string Path = "/__test/actor";

    /// <summary>What the service sees.</summary>
    public ActorSeen See()
    {
        var actor = host.Actor;
        return new ActorSeen(actor.PersonId, actor.DisplayName, actor.CompanyId, [.. actor.Rights.Order(StringComparer.Ordinal)], actor.IsAdmin, actor.Channel.ToString());
    }

    /// <summary>Maps <see cref="Path"/> in front of the app's own pipeline.</summary>
    internal sealed class Endpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, inner) =>
            {
                if (context.Request.Path == Path)
                {
                    // in front of the app's pipeline: the session of the cookie (K-03) and the company of the request as the app would find them
                    var signedIn = await context.AuthenticateAsync();
                    if (signedIn.Succeeded)
                    {
                        context.User = signedIn.Principal;
                    }

                    if (context.RequestServices.GetRequiredService<IBizHost>() is ICompanyResolvingHost resolving)
                    {
                        await resolving.ResolveCompanyAsync(context.RequestAborted);
                    }

                    var probe = ActivatorUtilities.CreateInstance<ActorProbe>(context.RequestServices);
                    await context.Response.WriteAsJsonAsync(probe.See());
                    return;
                }

                await inner(context);
            });
            next(app);
        };
    }
}
