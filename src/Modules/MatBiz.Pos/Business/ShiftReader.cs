using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Home;
using MatBiz.Pos.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Pos.Business;

/// <summary>
/// The closed shifts for the bookkeeping (<see cref="IShiftReader"/>): what the closing wrote down, never worked out again. Of a shift that went on over the end of a month the receipts, which nobody
/// can change, say what belongs to which month.
/// </summary>
internal sealed class ShiftReader(PosScope scope) : IShiftReader
{
    private IQueryable<Shift> Closed => scope.Db.Shift.AsNoTracking().Where(s => s.State == TillShiftState.Closed && s.ClosingData != null);

    public bool Available => true;

    public async Task<IReadOnlyList<PosClosedShiftDto>> ClosedAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default)
    {
        scope.Demand();
        return await ReadAsync(
            Closed.Where(s => (s.ClosedDate >= fromUtc && s.ClosedDate < beforeUtc) || scope.Db.Sale.Any(x => x.ShiftId == s.Id && x.FinishedDate >= fromUtc && x.FinishedDate < beforeUtc)), ct);
    }

    public async Task<PosClosedShiftDto?> FindClosedAsync(Guid id, CancellationToken ct = default)
    {
        scope.Demand();
        return (await ReadAsync(Closed.Where(s => s.AppId == id), ct)).FirstOrDefault();
    }

    public Task<bool> OpenSoldAsync(DateTime fromUtc, DateTime beforeUtc, CancellationToken ct = default)
    {
        scope.Demand();
        return scope.Db.Sale.AnyAsync(s => s.Shift.State == TillShiftState.Open && !s.IsTraining && s.FinishedDate >= fromUtc && s.FinishedDate < beforeUtc, ct);
    }

    private async Task<IReadOnlyList<PosClosedShiftDto>> ReadAsync(IQueryable<Shift> shifts, CancellationToken ct)
    {
        var rows = await shifts.OrderBy(s => s.ClosedDate).ThenBy(s => s.Id).Select(s => new { s.Id, s.OpenedDate, Closed = s.ClosedDate!.Value, Data = s.ClosingData! }).ToListAsync(ct);
        if (rows.Count == 0)
        {
            return [];
        }

        var zone = (await scope.CompanyAsync(ct)).TimeZone;
        DateOnly Day(DateTime utc) => DateOnly.FromDateTime(HomeClock.Local(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)), zone));

        // opened and closed in the same month, it sold nothing in another one
        var longer = rows.Where(r => Month(Day(r.OpenedDate)) != Month(Day(r.Closed))).Select(r => r.Id).ToList();
        var sales = longer.Count == 0 ? Enumerable.Empty<Sale>().ToLookup(s => s.ShiftId)
            : (await scope.Db.Sale.AsNoTracking().Include(s => s.Payments).Where(s => longer.Contains(s.ShiftId)).OrderBy(s => s.Id).ToListAsync(ct)).ToLookup(s => s.ShiftId);
        return
        [
            .. rows.Select(r =>
            {
                var months = sales[r.Id].GroupBy(s => Month(Day(s.FinishedDate))).OrderBy(g => g.Key).ToList();
                return new PosClosedShiftDto(
                    PosScope.Read<PosShiftReportDto>(r.Data),
                    months.TrueForAll(m => m.Key == Month(Day(r.Closed))) ? []
                        : [.. months.Select(m => new PosShiftMonthDto(m.Max(s => Day(s.FinishedDate)), m.Sum(s => s.Total), m.Sum(s => s.Rounding), ShiftService.PaymentsOf(m, scope.Actor.Language), ShiftService.TaxesOf(m)))]);
            }),
        ];

        static (int Year, int Month) Month(DateOnly day) => (day.Year, day.Month);
    }
}
