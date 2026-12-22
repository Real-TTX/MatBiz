using MatBiz.Contracts.Home;
using MatBiz.Contracts.Shell;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Shell;
using MatBiz.Staff.Data;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Staff.Business;

/// <summary>
/// The tile <c>staff.absent</c> on "Heute" (K-18, port of generation 2's <c>HrTile</c>): how many people are absent today and how many requests wait,
/// with one query. It says only "absent", never why. It does not follow the period of the page: absence is about today.
/// </summary>
internal sealed class StaffTile(StaffDbContext db) : ITile
{
    public string Id => "staff.absent";

    public string? Permission => StaffModule.Read;

    public TileSize Size => TileSize.Small;

    public int Order => 450;

    public async Task<TileDto?> LoadAsync(TileContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var today = context.Today;
        var figures = await db.Absence.OfCurrentEmployees()
            .GroupBy(a => 1)
            .Select(g => new
            {
                Absent = g.Where(a => a.Status == AbsenceStatus.Approved && a.FromDate <= today && a.ToDate >= today).Select(a => a.EmployeeId).Distinct().Count(),
                Open = g.Count(a => a.Status == AbsenceStatus.Requested),
            })
            .FirstOrDefaultAsync(ct);
        var absent = figures?.Absent ?? 0;
        var open = figures?.Open ?? 0;

        // the open requests are the pill, as a whole sentence: the number is said once
        return new TileDto(Id, TileKind.Kpi, context.Text("staff.Tile.Absent"))
        {
            Icon = "calendar",
            Href = "/staff/Absences",
            Kpi = new KpiTile(
                context.Number(absent),
                Note: open == 0 ? context.Text("staff.Tile.Absent.NoRequests") : null,
                Pill: open == 0 ? null : open == 1 ? context.Text("staff.Requests.One") : context.Text("staff.Requests.Many", context.Number(open)),
                PillTone: open == 0 ? TileTone.None : TileTone.Warn)
            {
                RawValue = absent,
            },
        };
    }
}

/// <summary>The count of open requests at "Abwesenheiten", for those who decide them (<see cref="StaffModule.Approve"/>).</summary>
internal sealed class StaffApprovalBadge(IBizHost host, StaffDbContext db) : IMenuBadge
{
    public string Href => "/staff/Absences";

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        if (host.Actor.CompanyId is null || !host.Actor.Has(StaffModule.Approve))
        {
            return null;
        }

        var open = await db.Absence.OfCurrentEmployees().CountAsync(a => a.Status == AbsenceStatus.Requested, ct);
        return open == 0 ? null : MenuBadge.Count(open, MenuBadgeTone.Warn, Words(open));
    }

    private string Words(int open) =>
        open == 1 ? Kernel.Texts.Text.In(host.Actor.Language, "staff.Requests.One") : Kernel.Texts.Text.In(host.Actor.Language, "staff.Requests.Many", open);
}
