using MatBiz.Contracts.Records;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Staff.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Staff.Business;

/// <summary>
/// The source of the kind <c>staff.employee</c> (K-13): the search and reference fields find employees by name and personnel number, only with
/// <see cref="StaffModule.Read"/>.
/// </summary>
internal sealed class EmployeeSource(IBizHost host, StaffDbContext db) : IRecordSource
{
    public string RecordType => StaffModule.EmployeeType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        if (!host.Actor.Has(StaffModule.Read) || host.Actor.CompanyId is null)
        {
            return null;
        }

        var row = await db.Employee.AsNoTracking().Where(e => e.AppId == id)
            .Select(e => new { e.AppId, e.FirstName, e.LastName, e.PersonnelNumber, e.Position }).FirstOrDefaultAsync(ct);
        return row is null ? null : Summary(row.AppId, row.FirstName, row.LastName, row.PersonnelNumber, row.Position);
    }

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!host.Actor.Has(StaffModule.Read) || host.Actor.CompanyId is null || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var pattern = SqlLike.Contains(text.Trim());
        var rows = await db.Employee.AsNoTracking()
            .Where(e => EF.Functions.ILike(e.FirstName, pattern, SqlLike.Escape) || EF.Functions.ILike(e.LastName, pattern, SqlLike.Escape)
                        || EF.Functions.ILike(e.PersonnelNumber, pattern, SqlLike.Escape))
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ThenBy(e => e.Id)
            .Take(max)
            .Select(e => new { e.AppId, e.FirstName, e.LastName, e.PersonnelNumber, e.Position })
            .ToListAsync(ct);
        return [.. rows.Select(r => Summary(r.AppId, r.FirstName, r.LastName, r.PersonnelNumber, r.Position))];
    }

    private static RecordSummaryDto Summary(Guid id, string first, string last, string number, string? position) =>
        new(new RecordRef(StaffModule.EmployeeType, id), $"{first} {last}".Trim(), string.IsNullOrEmpty(position) ? number : number + " \u00b7 " + position, "user");
}

/// <summary>
/// The source of the kind <c>staff.absence</c> (K-13): a link to an absence (a notification, a task) finds it for whoever may see it; the search
/// never lists absences.
/// </summary>
internal sealed class AbsenceSource(IBizHost host, AbsenceService absences) : IRecordSource
{
    public string RecordType => StaffModule.AbsenceType;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var absence = await absences.GetAsync(id, ct);
            var culture = Kernel.Home.HomeClock.CultureOf(host.Actor.Language);
            return absence is null
                ? null
                : new RecordSummaryDto(
                    new RecordRef(StaffModule.AbsenceType, id),
                    absence.EmployeeName,
                    absence.FromDate.ToString("d", culture) + " \u2013 " + absence.ToDate.ToString("d", culture),
                    "calendar");
        }
        catch (Contracts.BizException)
        {
            return null;
        }
    }

    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecordSummaryDto>>([]);
}
