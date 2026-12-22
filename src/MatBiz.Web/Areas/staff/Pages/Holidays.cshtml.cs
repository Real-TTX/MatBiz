using MatBiz.Contracts;
using MatBiz.Contracts.Staff;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Staff.Pages;

/// <summary>
/// The holidays of the company (<c>/staff/Holidays?year=</c>): the list of a year; with <see cref="StaffModule.Manage"/> add one, remove one and
/// copy the holidays of the year before into this one. No calculation per state: the company keeps its own.
/// </summary>
[RequireRight(StaffModule.Read)]
public sealed class HolidaysModel(HolidayService holidays, EmployeeService employees, IBizHost host) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    /// <summary>The year shown.</summary>
    public int Shown { get; private set; }

    public IReadOnlyList<HolidayDto> Holidays { get; private set; } = [];

    /// <summary>Whether the one who acts keeps the holidays.</summary>
    public bool CanManage => host.Actor.Has(StaffModule.Manage);

    public async Task OnGetAsync(CancellationToken ct) => await LoadAsync(ct);

    /// <summary>Adds a holiday.</summary>
    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        try
        {
            var saved = await holidays.SaveAsync(new HolidayInput { Date = Date ?? default, Name = Name }, ct);
            Flash(Text.T("staff.Holiday.Added", saved.Name));
            return Redirect(StaffPaths.Holidays + "?year=" + saved.Date.Year);
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            await LoadAsync(ct);
            return Page();
        }
    }

    /// <summary>Removes a holiday.</summary>
    public async Task<IActionResult> OnPostRemoveAsync(Guid holiday, CancellationToken ct)
    {
        try
        {
            await holidays.RemoveAsync(holiday, ct);
            Flash(Text.T("staff.Holiday.Removed"));
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(StaffPaths.Holidays + (Year is { } y ? "?year=" + y : string.Empty));
    }

    /// <summary>Copies the holidays of the year before into the year shown.</summary>
    public async Task<IActionResult> OnPostCopyAsync(CancellationToken ct)
    {
        var year = Year ?? (await employees.TodayAsync(ct)).Year;
        try
        {
            var added = await holidays.CopyYearAsync(year - 1, year, ct);
            Flash(Text.T("staff.Holiday.Copied", added, year - 1));
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            FlashError(Text.T(ex.TextKey, [.. ex.Args]));
        }

        return Redirect(StaffPaths.Holidays + "?year=" + year);
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        var today = await employees.TodayAsync(ct);
        Shown = Year is >= 2000 and <= 2100 ? Year.Value : today.Year;
        Holidays = await holidays.ListAsync(Shown, ct);
        Date ??= Shown == today.Year ? today : new DateOnly(Shown, 1, 1);
    }
}
