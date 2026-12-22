using MatBiz.Host.Accounts.Web;
using MatBiz.Host.Devices.Web;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using MatBiz.Web.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MatBiz.Host.Devices;

/// <summary>Registering the devices of the standalone MatBiz (K-16).</summary>
internal static class DeviceServices
{
    /// <summary>The scheme that picks the cookie (pages) or the key (client API) for a request.</summary>
    public const string SelectScheme = "matbiz.select";

    /// <summary>
    /// <see cref="IDevices"/>, the cache, the device of the request, the scheme <see cref="DeviceTokenHandler.SchemeName"/> and the default
    /// scheme that sends every call of the client API to it (so the cookie never counts there) and everything else to the session cookie; a
    /// device reads the API in the language of its account.
    /// </summary>
    public static IServiceCollection AddMatBizDevices(this IServiceCollection services)
    {
        services.TryAddSingleton<DeviceCache>();
        services.AddDatabaseCache<DeviceCache>();
        services.TryAddScoped<RequestDevice>();
        services.TryAddScoped<DeviceService>();
        services.TryAddScoped<IDevices>(sp => sp.GetRequiredService<DeviceService>());

        // C-01: the devices as a tile of the platform, the expired codes in its clean-up
        services.AddPlatformStateSource<DevicePlatformValues>();
        services.AddMaintenanceStep<DeviceCodeMaintenance>();

        services.AddAuthentication(SelectScheme)
            .AddScheme<AuthenticationSchemeOptions, DeviceTokenHandler>(DeviceTokenHandler.SchemeName, null)
            .AddPolicyScheme(SelectScheme, null, o => o.ForwardDefaultSelector = http =>
                ClientApi.IsClientApi(http) ? DeviceTokenHandler.SchemeName : SessionCookie.Scheme);

        services.PostConfigure<RequestLocalizationOptions>(o => o.RequestCultureProviders.Insert(0, new DeviceCultureProvider()));
        return services;
    }
}
