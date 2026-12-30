using MatBiz.Contracts.Pos;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IShiftReader"/> while the module <c>pos</c> is off in the company (or not installed): no till was closed.</summary>
public sealed class NullShiftReader : IShiftReader
{
    public bool Available => false;

    public Task<IReadOnlyList<PosClosedShiftDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PosClosedShiftDto>>([]);

    public Task<PosClosedShiftDto?> FindClosedAsync(Guid id, CancellationToken ct = default) => Task.FromResult<PosClosedShiftDto?>(null);

    public Task<bool> OpenSoldAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default) => Task.FromResult(false);
}
