using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Devices;
using MatBiz.Contracts.Lists;
using MatBiz.Host.Devices;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Texts;
using MatUi.Razor;

namespace MatBiz.Host.Connections.Cards;

/// <summary>
/// The card "Geräte" (C-10): how many clients are signed in, the three used last with their person and "Trennen". It has nothing to check: a device asks
/// MatBiz, never the other way round, and when it did so last stands on its row.
/// </summary>
internal sealed class DevicesCard(IDevices devices, IAccounts accounts) : IConnectionCard
{
    /// <summary>The id of the connection.</summary>
    public const string ConnectionId = "devices";

    /// <summary>The page with every device.</summary>
    public const string ListHref = "/Settings/Connections/Devices";

    public string Id => ConnectionId;

    public int Order => 60;

    public async Task<ConnectionCardDto> DescribeAsync(CancellationToken ct = default)
    {
        var recent = await devices.ListAsync(new ListRequest { PageSize = ConnectionCardDto.MaxRows }, ct);
        var people = (await accounts.FindAsync([.. recent.Items.Select(d => d.PersonId)], ct)).ToDictionary(p => p.Id, p => p.Email);
        return new ConnectionCardDto(
            ConnectionId,
            "connections.Devices.Title",
            "connections.Devices.Text",
            "monitor",
            recent.Total > 0 ? ConnectionState.Connected : ConnectionState.NotConnected,
            recent.Total > 0 ? Text.T("connections.Devices.Count", recent.Total) : Text.T("connections.State.NotConnected"),
            ListHref,
            "connections.Devices.All")
        {
            Size = ConnectionCardSize.Wide,
            Rows = [.. recent.Items.Select(d => Row(d, people.GetValueOrDefault(d.PersonId)))],
            Hint = Text.T("connections.Devices.New"),
        };
    }

    private static ConnectionRowDto Row(DeviceDto device, string? email)
    {
        var used = device.LastUsedAt is { } at ? Text.T("connections.Devices.Used", UiDates.Short(at.UtcDateTime)) : Text.T("connections.Devices.NeverUsed");
        var system = DeviceNames.System(device.Platform);
        return new ConnectionRowDto(DeviceNames.Icon(device.Platform), DeviceNames.Device(device.Client, device.DeviceName), system.Length == 0 ? used : system + " \u00b7 " + used)
        {
            Person = email ?? device.PersonName,
            Action = new ConnectionRowActionDto(
                Text.T("connections.Disconnect"),
                $"{ListHref}?handler=Disconnect&id={device.Id}&card=true",
                Text.T("host.Devices.DisconnectConfirm", device.DeviceName),
                Text.T("host.Devices.DisconnectNamed", device.DeviceName)),
        };
    }
}
