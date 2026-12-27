using MatBiz.Contracts;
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

/// <summary>
/// A line of a sheet (<c>/site/Measurements/Line?id=</c> the sheet, <c>&amp;line=</c> to change one, <c>&amp;extra=true</c> for work no order has). "Speichern und nächste" goes on with the next
/// line of the order at the same place.
/// </summary>
[RequireRight(SiteModule.Measure)]
public sealed class LineModel(MeasurementService sheets, SiteService sites, IBizHost host) : SitePageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The line that is changed; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Line { get; set; }

    /// <summary>Whether it is work no order has.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Extra { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? OrderLineId { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    [BindProperty]
    public string? Location { get; set; }

    [BindProperty]
    public string? Formula { get; set; }

    [BindProperty]
    public string? Unit { get; set; }

    [BindProperty]
    public string? UnitPrice { get; set; }

    public MeasurementDto Sheet { get; private set; } = null!;

    /// <summary>The lines of the orders that can be measured.</summary>
    public IReadOnlyList<Choice> OrderLines { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(string? place, Guid? after, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await sheets.FindAsync(Id, ct) is not { } sheet)
            {
                return NotFound();
            }

            if (Line is { } known)
            {
                if (sheet.Lines.FirstOrDefault(l => l.Id == known) is not { } line)
                {
                    return NotFound();
                }

                (Extra, Revision, OrderLineId, Description) = (line.OrderLineId is null, line.Revision, line.OrderLineId, line.Description);
                (Location, Formula, Unit, UnitPrice) = (line.Location, line.Formula, line.Unit, SiteView.PriceField(line.UnitPrice));
            }
            else
            {
                Location = place;
            }

            if (sheet.Status == MeasurementStatus.Final)
            {
                return Redirect(SiteView.Sheet(Id));
            }

            var shown = await ShowAsync(ct);
            if (Line is null && !Extra)
            {
                var at = OrderLines.ToList().FindIndex(l => l.Value == after?.ToString("D"));
                OrderLineId = OrderLines.Count > 0 && Guid.TryParse(OrderLines[Math.Min(at + 1, OrderLines.Count - 1)].Value, out var next) ? next : null;
            }

            return shown;
        },
        BackTo(SiteModule.SheetPages));

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => TryAsync(
        async () =>
        {
            var price = Extra && Has(SiteModule.ReadOrders) ? Number(UnitPrice, nameof(UnitPrice)) : null;
            if (!Extra && OrderLineId is null)
            {
                AddError(nameof(OrderLineId), Text.T("site.Error.LineRequired"));
            }

            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new MeasurementLineInput
            {
                Id = ChosenId,
                Revision = Revision,
                OrderLineId = Extra ? null : OrderLineId,
                Description = Description,
                Location = Location,
                Formula = Formula,
                Unit = Unit,
                UnitPrice = price,
            };
            if (Line is { } known)
            {
                Said(await sheets.ChangeLineAsync(Id, known, input, ct), known);
                return Redirect(SiteView.Sheet(Id));
            }

            return await MakeAsync(
                async () =>
                {
                    Said(await sheets.AddLineAsync(Id, input, ct), ChosenId);
                    return Redirect(next ? SiteView.Line(Id, extra: Extra, location: Location, after: OrderLineId) : SiteView.Sheet(Id));
                },
                async made => (await sheets.FindAsync(Id, ct))?.Lines.Any(l => l.Id == made) == true ? Redirect(SiteView.Line(Id, made)) : null);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => Line is not { } known
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => sheets.RemoveLineAsync(Id, known, Revision, ct), Text.T("site.Flash.LineRemoved"), SiteView.Sheet(Id));

    /// <summary>What the formula came to: the person sees it before the next line.</summary>
    private void Said(MeasurementDto sheet, Guid? id)
    {
        if (sheet.Lines.FirstOrDefault(l => l.Id == id) is { } line)
        {
            Flash(Text.T("site.Flash.LineSaved", line.Description, SiteView.Quantity(line.Quantity, line.Unit)));
        }
    }

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await sheets.FindAsync(Id, ct) is not { } sheet)
        {
            return NotFound();
        }

        Sheet = sheet;
        if (!Extra)
        {
            // a line with a state in percent is not measured as well
            var orders = (await sites.ProgressAsync(sheet.SiteId, ct)).Orders;
            OrderLines =
            [
                .. orders.SelectMany(o => o.Lines.Where(l => l.Percent is null).Select(l => new Choice(
                    l.OrderLineId.ToString("D"), (orders.Count > 1 ? o.Number + " \u00b7 " : string.Empty) + l.Name + " (" + SiteView.Quantity(l.Ordered, l.Unit) + ")"))),
            ];
        }

        NewKey();
        return Page();
    }
}
