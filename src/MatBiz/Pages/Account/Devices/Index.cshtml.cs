using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account.Devices;

/// <summary>
/// "Verbundene Geräte" (<c>/Account/Devices</c>, K-16): the devices that signed in to the client API for the person's own account, with the
/// program, the device, when it was connected and last used; "Trennen" (after a question) ends its key at once.
/// </summary>
internal sealed class IndexModel(IDevices devices) : AccountPageModel
{
    public IReadOnlyList<DeviceDto> Devices { get; private set; } = [];

    public async Task OnGetAsync() => Devices = await devices.ListMineAsync(Ct);

    public async Task<IActionResult> OnPostDisconnectAsync(Guid id)
    {
        if (await devices.RevokeAsync(id, Ct) is { } device)
        {
            Flash(Text.T("host.Devices.Disconnected", device.DeviceName));
        }

        return LocalRedirect("/Account/Devices");
    }

    /// <summary>The name of a program for people.</summary>
    public static string ClientName(string client) => client switch
    {
        DeviceClients.Desktop => Text.T("host.Devices.Client.Desktop"),
        DeviceClients.Ios => Text.T("host.Devices.Client.Ios"),
        _ => client,
    };

    /// <summary>The program and the system it runs on: "MatBiz für iPhone und iPad · iOS".</summary>
    public static string ProgramName(string client, string platform) =>
        PlatformName(platform) is { Length: > 0 } system ? ClientName(client) + " \u00b7 " + system : ClientName(client);

    /// <summary>The name of a system as its maker writes it; a system nobody knows stays as the device named it.</summary>
    private static string PlatformName(string platform) => platform.Trim().ToLowerInvariant() switch
    {
        "windows" => "Windows",
        "macos" => "macOS",
        "ios" => "iOS",
        "android" => "Android",
        _ => platform.Trim(),
    };
}
