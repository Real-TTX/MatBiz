using MatBiz.Contracts.Client;
using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Api;
using MatPlatform;

namespace MatBiz.Host.Devices.Web;

/// <summary>
/// The sign-in of a device in the client API of the standalone MatBiz (K-16; paths, fields and codes as in MatDo and Matthix.Apps docs/LOGIN.md,
/// step 4): <c>device/start</c> and <c>device/poll</c> need no key (30 a minute per address together), the person allows the code on
/// <c>/Account/Devices/Link</c>; <c>DELETE device</c> signs the device of the key off. How a device signs in is the host's, not MatBiz.Web's.
/// </summary>
internal static class DeviceSignInApi
{
    /// <summary>Maps <c>POST device/start</c>, <c>POST device/poll</c> and <c>DELETE device</c> into <paramref name="api"/>.</summary>
    public static RouteGroupBuilder MapDeviceSignIn(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);

        api.MapPost("/device/start", async (DeviceStartInput input, HttpContext http, IDevices devices) =>
        {
            var url = http.RequestServices.GetService<MatPlatformSettings>()?.AppPublicUrl
                      ?? $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}";
            return TypedResults.Ok(await devices.StartAsync(input.Client, input.DeviceName, input.Platform, url, http.RequestAborted));
        })
            .RequireRateLimiting(ClientApi.SignInPolicy)
            .WithName("device.start")
            .WithTags("kernel")
            .Produces<DeviceStartDto>();

        api.MapPost("/device/poll", async (DevicePollInput input, IDevices devices, CancellationToken ct) =>
        {
            var poll = await devices.PollAsync(input.DeviceCode, ct);
            return poll.State switch
            {
                DevicePollState.Token => Results.Ok(poll.Token),
                DevicePollState.Pending => ApiProblems.Device(ApiCodes.AuthorizationPending, Text.T("api.Device.Pending"), StatusCodes.Status428PreconditionRequired),
                DevicePollState.Denied => ApiProblems.Device(ApiCodes.AccessDenied, Text.T("api.Device.Denied"), StatusCodes.Status400BadRequest),
                _ => ApiProblems.Device(ApiCodes.ExpiredToken, Text.T("api.Device.Expired"), StatusCodes.Status400BadRequest),
            };
        })
            .RequireRateLimiting(ClientApi.SignInPolicy)
            .WithName("device.poll")
            .WithTags("kernel")
            .Produces<DeviceTokenDto>();

        api.MapDelete("/device", async (DeviceService devices, CancellationToken ct) =>
            await devices.DisconnectCurrentAsync(ct)
                ? Results.NoContent()
                : ApiProblems.Result(ApiCodes.Unauthorized, Text.T("api.Error.Unauthorized")))
            .WithName("device.disconnect")
            .WithTags("kernel");

        return api;
    }
}
