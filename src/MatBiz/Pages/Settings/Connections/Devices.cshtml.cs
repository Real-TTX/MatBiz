using MatBiz.Contracts.Devices;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Lists;
using MatBiz.Web.Pages.Settings.Connections;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Settings.Connections;

/// <summary>
/// Every device that is signed in (<c>/Settings/Connections/Devices</c>, C-10), the page behind the card "Geraete" of the connections: a list with search,
/// sort and a pager, and "Trennen". For administrators only, the handlers too (<see cref="ConnectionPageModel"/>); one's own devices are under
/// <c>/Account/Devices</c>.
/// </summary>
internal sealed class DevicesModel(IBizHost host, IDevices devices) : ConnectionPageModel(host)
{
    /// <summary>The address of the page.</summary>
    private const string Href = "/Settings/Connections/Devices";

    public PageResult<DeviceDto> Devices { get; private set; } = new([], 0, 0, 1, 1);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public async Task OnGetAsync()
    {
        var definition = devices.ListDefinition();
        var request = ListRequests.Read(Request, definition);
        Devices = await devices.ListAsync(request, Ct);
        Toolbar = ListViews.Toolbar(definition, request, Devices, Href);
        Pager = ListViews.Pager(Toolbar, Devices);
    }

    /// <summary>"Trennen": the key of the device stops working at once. <paramref name="card"/>: the button of the card, back to the connections.</summary>
    public async Task<IActionResult> OnPostDisconnectAsync(Guid id, bool card)
    {
        if (await devices.RevokeAnyAsync(id, Ct) is { } device)
        {
            Flash(Text.T("host.Devices.Disconnected", device.DeviceName));
        }

        return LocalRedirect(card ? "/Settings/Connections" : Href);
    }
}
