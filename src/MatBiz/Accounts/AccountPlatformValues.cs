using MatBiz.Host.Data;
using MatBiz.Kernel.Platform;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Host.Accounts;

/// <summary>The accounts for the platform (C-01): the tile <c>activeUsers</c> (accounts that may sign in).</summary>
internal sealed class AccountPlatformValues(HostDbContext db) : IPlatformStateSource
{
    public string Module => string.Empty;

    public async Task<IReadOnlyList<PlatformValue>> ReadAsync(CancellationToken ct = default) =>
    [
        new("activeUsers", "platform.Value.ActiveUsers", PlatformValueKinds.Number, "users", (long)await db.Account.AsNoTracking().CountAsync(a => a.IsActive, ct)),
    ];
}

/// <summary>The step of the clean-up for the sessions (C-01): those that expired or ended long ago (<see cref="SignInService.CleanUpAsync"/>).</summary>
internal sealed class SessionMaintenance(SignInService sessions) : IMaintenanceStep
{
    public string Kind => "sessions";

    public string TextKey => "platform.Maintenance.Sessions";

    public Task<int> RunAsync(CancellationToken ct = default) => sessions.CleanUpAsync(ct);
}
