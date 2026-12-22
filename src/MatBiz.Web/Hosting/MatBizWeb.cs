using MatBiz.Kernel.Texts;
using MatBiz.Web.Texts;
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
    /// <summary>The group of the client API (K-16 replaces it with its own, with the check of the key).</summary>
    public const string ApiGroup = "/api/apps/v1";

    /// <summary>The services of the web layer: texts, the tags of the modules' pages and the APIs of the modules. The host registers its <c>IBizHost</c> (scoped) itself.</summary>
    public static IServiceCollection AddMatBizWeb(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        TextCatalog.AddSource(typeof(MatBizWeb).Assembly);
        services.TryAddSingleton(new RightGuardOptions());
        services.AddSingleton<IStringLocalizerFactory, CatalogLocalizerFactory>();
        services.AddSingleton(typeof(IStringLocalizer<>), typeof(CatalogLocalizer<>));

        // every page of an area belongs to its module; PostConfigure: AddRazorPages (called by the host after this) sets a new convention
        // collection in its own setup
        services.PostConfigure<RazorPagesOptions>(o => o.Conventions.Add(new ModulePageConvention()));

        foreach (var type in typeof(MatBizWeb).Assembly.GetTypes()
                     .Where(t => typeof(IModuleApi).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false } && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IModuleApi), type));
        }

        return services;
    }

    /// <summary>The lock of the modules (<see cref="ModuleGuard"/>): after the routing and the sign-in, before the endpoints.</summary>
    public static IApplicationBuilder UseModuleGuard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<ModuleGuard>();
    }

    /// <summary>The check of rights (<see cref="RightGuard"/>, K-04): after the lock of the modules, before the endpoints.</summary>
    public static IApplicationBuilder UseRightGuard(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseMiddleware<RightGuard>();
    }

    /// <summary>The APIs of the installed modules in <see cref="ApiGroup"/>.</summary>
    public static IEndpointRouteBuilder MapMatBizWeb(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.MapGroup(ApiGroup).MapModuleApis();
        return routes;
    }
}
