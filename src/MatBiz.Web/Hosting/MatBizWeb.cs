using MatBiz.Kernel.Texts;
using MatBiz.Sample;
using MatBiz.Web.Api.Sample;
using MatBiz.Web.Texts;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace MatBiz.Web.Hosting;

/// <summary>
/// What a host does to carry MatBiz.Web: register its services next to its own <c>IBizHost</c> (<see cref="AddMatBizWeb"/>) and map its
/// endpoints (<see cref="MapMatBizWeb"/>). The pages come with the assembly (Razor class library); the host maps its Razor Pages.
/// </summary>
public static class MatBizWeb
{
    /// <summary>The configuration key that turns the sample module on (until K-05 switches modules).</summary>
    public const string SampleSwitch = "Modules:Sample";

    /// <summary>The services of the web layer and of the modules that are on. The host registers its <c>IBizHost</c> (scoped) itself.</summary>
    public static IServiceCollection AddMatBizWeb(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        TextCatalog.AddSource(typeof(MatBizWeb).Assembly);
        services.AddSingleton<IStringLocalizerFactory, CatalogLocalizerFactory>();
        services.AddSingleton(typeof(IStringLocalizer<>), typeof(CatalogLocalizer<>));

        var modules = new WebModules(Sample: configuration.GetValue<bool>(SampleSwitch));
        services.AddSingleton(modules);
        if (modules.Sample)
        {
            services.AddSampleModule();
        }
        else
        {
            // a module that is off has no pages: its area answers 404
            // PostConfigure: AddRazorPages (called by the host after this) sets a new convention collection in its own setup
            services.PostConfigure<RazorPagesOptions>(o => o.Conventions.Add(new HiddenArea("sample")));
        }

        return services;
    }

    /// <summary>The endpoints of the modules that are on.</summary>
    public static IEndpointRouteBuilder MapMatBizWeb(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        var modules = routes.ServiceProvider.GetRequiredService<WebModules>();
        if (modules.Sample)
        {
            routes.MapSampleApi();
        }

        return routes;
    }
}

/// <summary>Takes every page of an area off the routes: the pages of a module that is off answer 404.</summary>
/// <param name="area">The area (the id of the module).</param>
internal sealed class HiddenArea(string area) : IPageRouteModelConvention
{
    public void Apply(PageRouteModel model)
    {
        if (string.Equals(model.AreaName, area, StringComparison.OrdinalIgnoreCase))
        {
            model.Selectors.Clear();
        }
    }
}

/// <summary>Which modules are on (until K-05 brings the module register).</summary>
/// <param name="Sample">The sample module.</param>
public sealed record WebModules(bool Sample);
