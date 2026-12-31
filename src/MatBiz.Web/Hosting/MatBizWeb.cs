using System.Text.Json.Serialization;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Api;
using MatBiz.Web.Texts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;

namespace MatBiz.Web.Hosting;

/// <summary>
/// What a host does to carry MatBiz.Web: register its services next to its own <c>IBizHost</c> (<see cref="AddMatBizWeb"/>), put the lock
/// of the modules into its pipeline after the sign-in (<see cref="UseModuleGuard"/>) and map its endpoints (<see cref="MapMatBizWeb"/>). The
/// pages come with the assembly (Razor class library); the host maps its Razor Pages. Which modules there are and which are on is the
/// kernel's register (<c>IModules</c>, K-05).
/// </summary>
public static class MatBizWeb
{
    /// <summary>The group of the client API (K-16, <see cref="ClientApi"/>).</summary>
    public const string ApiGroup = "/api/apps/v1";

    /// <summary>The services of the web layer: texts, the tags of the modules' pages and the APIs of the modules. The host registers its <c>IBizHost</c> (scoped) itself.</summary>
    public static IServiceCollection AddMatBizWeb(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        TextCatalog.AddSource(typeof(MatBizWeb).Assembly);

        // the texts of the module tax stand beside the names of its cases and rates, which the rules of the domain print (S-01)
        TextCatalog.AddSource(typeof(Domain.Tax.TaxTexts).Assembly);
        services.TryAddSingleton(new RightGuardOptions());

        // K-18: how "Heute" draws its charts: with mat-chart, unless the configuration Home:MatChart says false
        services.TryAddSingleton(sp => new Pages.Shared.Home.HomeViewOptions
        {
            MatChart = !bool.TryParse(sp.GetService<Microsoft.Extensions.Configuration.IConfiguration>()?["Home:MatChart"], out var chart) || chart,
        });
        services.AddSingleton<IStringLocalizerFactory, CatalogLocalizerFactory>();
        services.AddSingleton(typeof(IStringLocalizer<>), typeof(CatalogLocalizer<>));

        // every page of an area belongs to its module; PostConfigure: AddRazorPages (called by the host after this) sets a new convention
        // collection in its own setup
        services.PostConfigure<RazorPagesOptions>(o => o.Conventions.Add(new ModulePageConvention()));

        // a form with the character NUL answers 400 (the query: UseNulGuard)
        services.Configure<MvcOptions>(o => o.Filters.Add(new NulFormFilter()));

        foreach (var type in typeof(MatBizWeb).Assembly.GetTypes()
                     .Where(t => typeof(IModuleApi).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IModuleApi), type));
        }

        // K-16: the client API: its limits, enums as text (as MatBizJson reads them) and its OpenAPI document (/openapi/v1.json)
        services.TryAddSingleton(new ClientApiLimits());
        services.AddRateLimiter(ClientApi.AddRateLimits);
        services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.AddOpenApi(ClientApiDocument.Name, ClientApiDocument.Configure);

        // B-02: the sample company of an industry needs the services of every module; only with --demo
        services.TryAddScoped<Pages.Shared.TillPractice>();
        services.AddDemoData<Demo.DienstleistungDemo>();
        services.AddDemoData<Demo.HandwerkDemo>();
        services.AddDemoData<Demo.ProduktionDemo>();
        services.AddDemoData<Demo.GastronomieDemo>();
        services.AddDemoData<Demo.GrosshandelDemo>();

        return services;
    }

    /// <summary>A query with the character NUL answers 400 (<see cref="NulGuard"/>): in front of everything that reads it, after the language of the request.</summary>
    public static IApplicationBuilder UseNulGuard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<NulGuard>();
    }

    /// <summary>The lock of the modules (<see cref="ModuleGuard"/>): after the routing and the sign-in, before the endpoints.</summary>
    public static IApplicationBuilder UseModuleGuard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<ModuleGuard>();
    }

    /// <summary>
    /// The terms of the company's industry over the texts of the request (K-06, <see cref="IEditionTerms"/>): after the company of the request
    /// is resolved, before the pages and the API.
    /// </summary>
    public static IApplicationBuilder UseEditionTerms(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Use(async (context, next) =>
        {
            var terms = context.RequestServices.GetRequiredService<IEditionTerms>();
            await terms.PrepareAsync(context.RequestAborted);
            using (terms.Use())
            {
                await next(context);
            }
        });
    }

    /// <summary>The check of rights (<see cref="RightGuard"/>, K-04): after the lock of the modules, before the endpoints.</summary>
    public static IApplicationBuilder UseRightGuard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<RightGuard>();
    }

    /// <summary>
    /// The client API in <see cref="ApiGroup"/> (<see cref="ClientApi"/>, K-16): <paramref name="open"/> maps what needs no key (the host's sign-in of
    /// devices), <paramref name="guard"/> is the host's check of the key in front of the kernel's and the modules' APIs.
    /// </summary>
    public static RouteGroupBuilder MapMatBizWeb(this IEndpointRouteBuilder routes, Func<RouteGroupBuilder, RouteGroupBuilder> guard, Action<RouteGroupBuilder>? open = null)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(guard);
        var api = routes.ClientGroup();
        open?.Invoke(api);
        return api.MapClientApi(guard);
    }
}
