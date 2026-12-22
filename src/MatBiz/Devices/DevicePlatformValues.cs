using MatBiz.Host.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Devices;

/// <summary>The devices for the platform (C-01): the tile <c>devices</c> (connected programs of every person).</summary>
internal sealed class DevicePlatformValues(HostDbContext db) : IPlatformStateSource
{
    public string Module => string.Empty;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default) =>
    [
        new("devices", "platform.Value.Devices", PlatformValueKinds.Number, "smartphone", (long)await db.Device.AsNoTracking().CountAsync(ct)),
    ];
}

/// <summary>The step of the clean-up for the codes of the device sign-in (C-01): every code that expired.</summary>
internal sealed class DeviceCodeMaintenance(HostDbContext db, IBizHost host) : IMaintenanceStep
{
    public string Kind => "deviceCodes";

    public string TextKey => "platform.Maintenance.DeviceCodes";

    public Task<int> RunAsync(CancellationToken ct = default)
    {
        var now = host.Clock.GetUtcNow().UtcDateTime;
        return db.DeviceCode.Where(d => d.ExpiresAt < now).ExecuteDeleteAsync(ct);
    }
}
