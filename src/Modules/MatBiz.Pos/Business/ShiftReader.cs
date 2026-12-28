using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>The closed shifts for the bookkeeping (<see cref="IShiftReader"/>): what the closing wrote down, never worked out again.</summary>
internal sealed class ShiftReader(PosScope scope) : IShiftReader
{
    private IQueryable<Shift> Closed => scope.Db.Shift.AsNoTracking().Where(s => s.State == TillShiftState.Closed && s.ClosingData != null);

    public bool Available => true;

    public async Task<IReadOnlyList<PosShiftReportDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default)
    {
        scope.Demand();
        var data = await Closed.Where(s => s.ClosedDate >= fromUtc && s.ClosedDate < beforeUtc).OrderBy(s => s.ClosedDate).ThenBy(s => s.Id).Select(s => s.ClosingData!).ToListAsync(ct);
        return [.. data.Select(PosScope.Read<PosShiftReportDto>)];
    }

    public async Task<PosShiftReportDto?> FindClosedAsync(Guid id, CancellationToken ct = default)
    {
        scope.Demand();
        return await Closed.Where(s => s.AppId == id).Select(s => s.ClosingData).FirstOrDefaultAsync(ct) is { } data ? PosScope.Read<PosShiftReportDto>(data) : null;
    }
}
