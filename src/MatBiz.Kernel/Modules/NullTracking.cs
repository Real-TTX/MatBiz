using MatBiz.Contracts.Tracking;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="ITrackingReader"/> while the module <c>tracking</c> is off in the company (or not installed): nothing is tracked.</summary>
public sealed class NullTrackingReader : ITrackingReader
{
    public bool Available => false;

    public Task<TrackingMode> ModeAsync(Guid itemId, CancellationToken ct = default) => Task.FromResult(TrackingMode.None);

    public Task<IReadOnlyList<TrackedNumberDto>> NumbersOfLineAsync(Guid documentId, Guid lineId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TrackedNumberDto>>([]);
}
