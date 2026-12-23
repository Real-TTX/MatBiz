using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Texts;

namespace MatBiz.Host.Devices;

/// <summary>How a device is called on the pages: its program and its system, in the language of the reader.</summary>
internal static class DeviceNames
{
    /// <summary>The name of a program for people; a program nobody knows stays as it named itself.</summary>
    public static string Client(string client) => client switch
    {
        DeviceClients.Desktop => Text.T("host.Devices.Client.Desktop"),
        DeviceClients.Ios => Text.T("host.Devices.Client.Ios"),
        _ => client,
    };

    /// <summary>The program and the system it runs on: "MatBiz für iPhone und iPad · iOS".</summary>
    public static string Program(string client, string platform) =>
        System(platform) is { Length: > 0 } system ? Client(client) + " \u00b7 " + system : Client(client);

    /// <summary>The program in one word before the name of the device: "MatBiz · ANNA-PC" (C-10).</summary>
    public static string Device(string client, string deviceName) =>
        (client is DeviceClients.Desktop or DeviceClients.Ios ? "MatBiz" : client) + " \u00b7 " + deviceName;

    /// <summary>The name of a system as its maker writes it; a system nobody knows stays as the device named it.</summary>
    public static string System(string platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return platform.Trim().ToLowerInvariant() switch
        {
            "windows" => "Windows",
            "macos" => "macOS",
            "ios" => "iOS",
            "android" => "Android",
            _ => platform.Trim(),
        };
    }

    /// <summary>The icon of a system (C-10).</summary>
    public static string Icon(string platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        return platform.Trim().ToLowerInvariant() is "ios" or "android" ? "smartphone" : "monitor";
    }
}
