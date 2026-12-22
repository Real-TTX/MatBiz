using MatBiz.Kernel.Hosting;

namespace MatBiz.Kernel.Platform;

/// <summary>One kind of old rows a clean-up removes (sessions, device codes, keys of repeated calls), registered with <see cref="PlatformServices.AddMaintenanceStep{T}"/>.</summary>
public interface IMaintenanceStep
{
    /// <summary>The kind of rows: camelCase (<c>sessions</c>).</summary>
    string Kind { get; }

    /// <summary>The text key of the kind for the message (<c>{0} sessions</c>).</summary>
    string TextKey { get; }

    /// <summary>Removes what is old enough; returns how many rows went.</summary>
    Task<int> RunAsync(CancellationToken ct = default);
}

/// <summary>The clean-up of the installation (the action <c>runMaintenance</c> of the platform, C-01): every <see cref="IMaintenanceStep"/>, as the system.</summary>
public interface IMaintenance
{
    /// <summary>Runs every step; returns how many rows went, by kind, in the order of the steps.</summary>
    Task<IReadOnlyList<MaintenanceResult>> RunAsync(CancellationToken ct = default);
}

/// <summary>What one step of the clean-up removed.</summary>
/// <param name="Kind">The kind of rows.</param>
/// <param name="TextKey">The text key of the kind.</param>
/// <param name="Removed">How many rows went.</param>
public sealed record MaintenanceResult(string Kind, string TextKey, int Removed);

/// <summary><see cref="IMaintenance"/> over the registered steps; only for an administrator (the system is one).</summary>
internal sealed class Maintenance(IBizHost host, IEnumerable<IMaintenanceStep> steps) : IMaintenance
{
    public async Task<IReadOnlyList<MaintenanceResult>> RunAsync(CancellationToken ct = default)
    {
        if (!host.Actor.IsAdmin)
        {
            throw new Contracts.BizException(BizActor.ForbiddenCode, "kernel.Error.Forbidden");
        }

        var results = new List<MaintenanceResult>();
        foreach (var step in steps)
        {
            results.Add(new MaintenanceResult(step.Kind, step.TextKey, await step.RunAsync(ct)));
        }

        return results;
    }
}

/// <summary>The step of the clean-up for the keys of repeated calls of the client API (K-16): those older than a day.</summary>
internal sealed class IdempotencyMaintenance(Client.IdempotencyStore store) : IMaintenanceStep
{
    public string Kind => "idempotencyKeys";

    public string TextKey => "platform.Maintenance.IdempotencyKeys";

    public Task<int> RunAsync(CancellationToken ct = default) => store.PurgeAsync(ct);
}
