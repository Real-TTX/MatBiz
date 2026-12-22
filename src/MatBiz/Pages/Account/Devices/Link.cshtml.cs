using MatBiz.Contracts.Devices;
using MatBiz.Kernel.Devices;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Host.Pages.Account.Devices;

/// <summary>
/// The page of the sign-in of a device (the <c>verificationUrl</c> of <c>device/start</c>, K-16): behind the sign-in (which comes back here with the
/// code), it shows the program, the device and the code the device shows; the person allows or denies the device for its own account – any
/// person, not only administrators. Without a valid code it asks for one (case and dash do not matter).
/// </summary>
internal sealed class LinkModel(IDevices devices, IBizHost host) : AccountPageModel
{
    [BindProperty(SupportsGet = true)]
    public string Code { get; set; } = string.Empty;

    public DeviceRequestDto? Device { get; private set; }

    /// <summary>The person the device will work for.</summary>
    public string AccountName => host.Actor.DisplayName;

    public async Task OnGetAsync()
    {
        Device = await devices.FindAsync(Code, Ct);
        if (Device is null && !string.IsNullOrWhiteSpace(Code))
        {
            AddError(nameof(Code), Text.T("host.Devices.Link.Unknown"));
        }
    }

    public Task<IActionResult> OnPostAllowAsync() => DecideAsync(true);

    public Task<IActionResult> OnPostDenyAsync() => DecideAsync(false);

    private async Task<IActionResult> DecideAsync(bool allow)
    {
        var request = await devices.DecideAsync(Code, allow, Ct);
        if (request is null)
        {
            AddError(nameof(Code), Text.T("host.Devices.Link.Unknown"));
            return Page();
        }

        Flash(Text.T(allow ? "host.Devices.Link.Allowed" : "host.Devices.Link.Denied", request.DeviceName));
        return LocalRedirect("/Account/Devices");
    }
}
