using MatBiz.Contracts;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Units;

/// <summary>Makes or changes a unit (<c>/rental/Units/Edit</c>, <c>?id=</c> for one that exists); deletes one that is on no contract.</summary>
[RequireRight(RentalModule.Units)]
public sealed class EditModel(RentalUnitService units, IItemReader items, IBizHost host) : RentalPageModel(host)
{
    /// <summary>How many articles the picker offers at once.</summary>
    private const int PickSize = 20;

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public int Quantity { get; set; } = 1;

    [BindProperty]
    public int OutOfService { get; set; }

    [BindProperty]
    public string? SerialNumber { get; set; }

    [BindProperty]
    public string? DayPrice { get; set; }

    [BindProperty]
    public string? WeekPrice { get; set; }

    [BindProperty]
    public string? MonthPrice { get; set; }

    [BindProperty]
    public string? Deposit { get; set; }

    [BindProperty]
    public Guid? ItemId { get; set; }

    [BindProperty]
    public string? Condition { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public bool IsAvailable { get; set; }

    /// <summary>The unit as it is stored; null for a new one.</summary>
    public RentalUnitDto? Stored { get; private set; }

    /// <summary>The article that is chosen.</summary>
    public IReadOnlyList<Choice> Items { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        IsAvailable = true;
        if (Id is { } id)
        {
            if (await units.FindAsync(id, ct) is not { } u)
            {
                return NotFound();
            }

            (Revision, Name, Quantity, OutOfService, SerialNumber, ItemId) = (u.Revision, u.Name, u.Quantity, u.OutOfService, u.SerialNumber, u.ItemId);
            (DayPrice, WeekPrice, MonthPrice, Deposit) = (RentalView.PriceField(u.DayPrice), RentalView.PriceField(u.WeekPrice), RentalView.PriceField(u.MonthPrice), RentalView.PriceField(u.Deposit));
            (Condition, Notes, IsAvailable) = (u.Condition, u.Notes, u.IsAvailable);
        }

        return await ShowAsync(ct);
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var input = new RentalUnitInput
            {
                Id = ChosenId,
                Revision = Revision,
                Name = Name,
                Quantity = Quantity,
                OutOfService = OutOfService,
                SerialNumber = SerialNumber,
                DayPrice = Number(DayPrice, nameof(DayPrice)),
                WeekPrice = Number(WeekPrice, nameof(WeekPrice)),
                MonthPrice = Number(MonthPrice, nameof(MonthPrice)),
                Deposit = Number(Deposit, nameof(Deposit)),
                ItemId = ItemId,
                Condition = Condition,
                Notes = Notes,
                IsAvailable = IsAvailable,
            };
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            return Id is { } id
                ? Done(await units.SaveAsync(input, id, ct))
                : await MakeAsync(async () => Done(await units.SaveAsync(input, ct: ct)), async made => await units.FindAsync(made, ct) is null ? null : Redirect(RentalView.Unit(made)));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    private RedirectResult Done(RentalUnitDto saved)
    {
        Flash(Text.T("rental.Flash.UnitSaved", saved.Name));
        return Redirect(RentalView.Unit(saved.Id));
    }

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => units.DeleteAsync(id, Revision, ct), Text.T("rental.Flash.UnitDeleted"), RentalModule.UnitPages, RentalView.EditUnit(id));

    /// <summary>The articles the picker offers.</summary>
    public async Task<IActionResult> OnGetItemsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct)
    {
        if (!Has("items.read"))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var number = Math.Clamp(page ?? 1, 1, 100);
        var found = await items.SearchAsync(q ?? string.Empty, Math.Min((number * PickSize) + 1, 100), null, ct);
        return new JsonResult(new
        {
            items = found.Skip((number - 1) * PickSize).Take(PickSize).Select(i => new { value = i.AppId.ToString("D"), name = Named(i), description = i.UnitLabel }),
            more = found.Count > number * PickSize,
        });
    }

    private static string Named(ItemRef item) => item.Number + " \u00b7 " + item.Name;

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await units.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        if (ItemId is { } item)
        {
            var found = Has("items.read") ? await items.FindAsync(item, ct) : null;
            Items = [new Choice(item.ToString("D"), found is not null ? Named(found) : (Stored?.ItemId == item ? Stored.ItemName : null) ?? Text.T("rental.Filter.Unknown"))];
        }

        NewKey();
        return Page();
    }
}
