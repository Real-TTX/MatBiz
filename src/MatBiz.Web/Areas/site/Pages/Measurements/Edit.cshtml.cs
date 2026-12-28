using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Site;
using MatBiz.Site.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Site.Pages.Measurements;

/// <summary>Makes a sheet or changes the head of one that is not finished (<c>/site/Measurements/Edit</c>, <c>?site=</c> for a new one, <c>?id=</c> for one that exists).</summary>
[RequireRight(SiteModule.Measure)]
public sealed class EditModel(MeasurementService sheets, SiteService sites, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public Guid? SiteId { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    [BindProperty]
    public DateOnly? MeasureDate { get; set; }

    [BindProperty]
    public long? PersonId { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The sheet as it is stored; null for a new one.</summary>
    public MeasurementDto? Stored { get; private set; }

    /// <summary>The site that is chosen.</summary>
    public IReadOnlyList<Choice> Sites { get; private set; } = [];

    /// <summary>The members of the company.</summary>
    public IReadOnlyList<Choice> Persons { get; private set; } = [];

    /// <summary>Where "Zurück" leads.</summary>
    public string BackHref => Stored is { } sheet ? SiteView.Sheet(sheet.Id) : SiteId is { } site ? SiteView.Details(site, SiteView.MeasurementsTab) : SiteModule.SheetPages;

    public Task<IActionResult> OnGetAsync(Guid? site, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await sheets.FindAsync(id, ct) is not { } m)
                {
                    return NotFound();
                }

                if (m.Status == MeasurementStatus.Final)
                {
                    return Redirect(SiteView.Sheet(id));
                }

                (SiteId, Title, MeasureDate, PersonId, Notes, Revision) = (m.SiteId, m.Title, m.MeasureDate, m.PersonId, m.Notes, m.Revision);
            }
            else
            {
                (SiteId, MeasureDate, PersonId) = (site, await sites.TodayAsync(ct), Acts);
            }

            return await ShowAsync(ct);
        },
        BackTo(SiteModule.SheetPages));

    /// <summary>The sites the picker offers.</summary>
    public async Task<IActionResult> OnGetSitesAsync(string? q, CancellationToken ct)
    {
        var found = await sites.ListAsync(new ListRequest { Search = q, Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [SiteList.StatusFilter] = SiteList.Open } }, ct);
        return new JsonResult(new { items = found.Items.Select(s => new { value = s.Id.ToString("D"), name = s.Name, description = s.Number }), more = found.Matching > found.Items.Count });
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is null && SiteId is null)
            {
                AddError(nameof(SiteId), Text.T("site.Error.SiteRequired"));
            }

            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new MeasurementInput { Id = ChosenId, Revision = Revision, SiteId = SiteId ?? Guid.Empty, Title = Title, MeasureDate = MeasureDate, PersonId = PersonId, Notes = Notes };
            if (Id is { } id)
            {
                Flash(Text.T("site.Flash.SheetSaved", (await sheets.SaveAsync(input, id, ct)).Title));
                return Redirect(SiteView.Sheet(id));
            }

            return await MakeAsync(
                async () => Redirect(SiteView.Line((await sheets.SaveAsync(input, null, ct)).Id)),
                async known => await sheets.FindAsync(known, ct) is { } made ? Redirect(SiteView.Sheet(made.Id)) : null);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => sheets.DeleteAsync(id, Revision, ct), Text.T("site.Flash.SheetDeleted"), SiteId is { } site ? SiteView.Details(site, SiteView.MeasurementsTab) : SiteModule.SheetPages, SiteView.EditSheet(id));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await sheets.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        if (Stored is null && SiteId is { } chosen)
        {
            Sites = [new Choice(chosen.ToString("D"), (await sites.FindAsync(chosen, ct))?.Name ?? Text.T("site.Filter.Unknown"))];
        }

        var people = await sites.PeopleAsync(ct);
        Persons = Pages.EditModel.Choices(people, PersonId, Stored?.PersonId == PersonId ? Stored?.PersonName : null);
        if (Stored is null ? people.Any(p => p.PersonId == Acts) : Stored.PersonId is not null)
        {
            // somebody measured: left empty it stays who it was, so "nobody" is no choice
            Persons = [.. Persons.Where(p => p.Value.Length > 0)];
        }

        NewKey();
        return Page();
    }
}
