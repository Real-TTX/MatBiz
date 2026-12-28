using MatBiz.Contracts.Pos;

namespace MatBiz.Kernel.Modules;

/// <summary>The empty <see cref="IShiftReader"/> while the module <c>pos</c> is off in the company (or not installed): no till was closed.</summary>
public sealed class NullShiftReader : IShiftReader
{
    public bool Available => false;

    public Task<IReadOnlyList<PosShiftReportDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<PosShiftReportDto>>([]);

    public Task<PosShiftReportDto?> FindClosedAsync(Guid id, CancellationToken ct = default) => Task.FromResult<PosShiftReportDto?>(null);
}
