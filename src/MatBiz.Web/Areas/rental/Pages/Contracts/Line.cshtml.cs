using MatBiz.Contracts;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>
/// A unit of a contract (<c>/rental/Contracts/Line?id=</c> the contract, <c>&amp;line=</c> to change one). "Speichern und nächste" comes back for the next one. Once it is handed out only
/// its last day can be changed.
/// </summary>
[RequireRight(RentalModule.Write)]
public sealed class LineModel(RentalContractService contracts, RentalUnitService units, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The line that is changed; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Line { get; set; }

    /// <summary>The first day that was agreed, for a new line. The contract spans its lines, so after a shorter one it says less; from line to line the address remembers it.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    /// <summary>The last day that was agreed.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public Guid? UnitId { get; set; }

    [BindProperty]
    public int Quantity { get; set; } = 1;

    [BindProperty]
    public DateOnly? FromDate { get; set; }

    [BindProperty]
    public DateOnly? ToDate { get; set; }

    public RentalContractDto Contract { get; private set; } = null!;

    /// <summary>The line as it is stored; null for a new one.</summary>
    public RentalLineDto? Stored { get; private set; }

    /// <summary>The unit that is chosen.</summary>
    public IReadOnlyList<Choice> Units { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            if (Line is { } known)
            {
                if (contract.Lines.FirstOrDefault(l => l.Id == known) is not { } line)
                {
                    return NotFound();
                }

                (Revision, UnitId, Quantity, FromDate, ToDate) = (line.Revision, line.UnitId, line.Quantity, line.FromDate, line.ToDate);
                if (contract.Status is RentalStatus.Closed or RentalStatus.Cancelled or RentalStatus.Returned || line.ReturnedOn is not null)
                {
                    return Redirect(RentalView.Contract(Id));
                }
            }
            else
            {
                Agree(contract);
                (FromDate, ToDate) = (From, To);
                if (contract.Status is not (RentalStatus.Draft or RentalStatus.Reserved))
                {
                    // whatever tab still shows the button
                    return Redirect(RentalView.Contract(Id));
                }
            }

            return await ShowAsync(ct);
        },
        BackTo(RentalModule.ContractPages));

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            if (Line is { } known)
            {
                // the form of one that is out has its last day only; everything else stays
                var line = (await contracts.FindAsync(Id, ct))?.Lines.FirstOrDefault(l => l.Id == known);
                if (line is null)
                {
                    return NotFound();
                }

                var isOut = line.HandedOutOn is not null;
                await contracts.ChangeLineAsync(
                    Id,
                    known,
                    new RentalLineInput { Revision = Revision, UnitId = isOut ? line.UnitId : UnitId, Quantity = isOut ? line.Quantity : Quantity, FromDate = isOut ? line.FromDate : FromDate, ToDate = ToDate },
                    ct);
                Flash(Text.T("rental.Flash.LineSaved"));
                return Redirect(RentalView.Contract(Id));
            }

            var input = new RentalLineInput { Id = ChosenId, UnitId = UnitId, Quantity = Quantity, FromDate = FromDate, ToDate = ToDate };
            return await MakeAsync(
                async () =>
                {
                    if (await contracts.FindAsync(Id, ct) is { } before)
                    {
                        Agree(before);
                    }

                    var made = (await contracts.AddLineAsync(Id, input, ct)).Lines.FirstOrDefault(l => l.Id == ChosenId);
                    if (made is not null && (made.UnitId != UnitId || made.Quantity != Quantity || (FromDate is { } f && made.FromDate != f) || (ToDate is { } t && made.ToDate != t)))
                    {
                        // the answer to the first try got lost, and then something was changed: what is there is shown, so the change is made there
                        FlashError(Text.T("rental.Error.LineBefore"));
                        return Redirect(RentalView.LinePage(Id, made.Id));
                    }

                    Flash(Text.T("rental.Flash.LineAdded", made?.UnitName ?? string.Empty));
                    return Redirect(next && (From, To) is ({ } first, { } last) ? RentalView.NextLine(Id, first, last) : RentalView.Contract(Id));
                },
                _ => Task.FromResult<IActionResult?>(null));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => Line is not { } known
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => contracts.RemoveLineAsync(Id, known, Revision, ct), Text.T("rental.Flash.LineRemoved"), RentalView.Contract(Id), RentalView.LinePage(Id, known));

    /// <summary>The days that were agreed; those of the contract when the address names none.</summary>
    private void Agree(RentalContractDto contract)
    {
        if (Line is not null || From is not { } from || To is not { } to || from > to)
        {
            (From, To) = (contract.FromDate, contract.ToDate);
        }
    }

    /// <summary>The units the picker offers, each with what is free on the days that were agreed.</summary>
    public Task<IActionResult> OnGetUnitsAsync(string? q, [FromQuery(Name = "page")] int? page, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            var number = Math.Clamp(page ?? 1, 1, 100);
            Agree(contract);
            var (first, end) = (From!.Value, To!.Value);
            var last = first.DayNumber > DateOnly.MaxValue.DayNumber - RentalUnitService.MaxDays ? end : first.AddDays(RentalUnitService.MaxDays - 1);
            var free = await units.AvailabilityAsync(first, end < last ? end : last, q, number, ct);
            return new JsonResult(new
            {
                items = free.Units.Select(u => new
                {
                    value = u.Id.ToString("D"),
                    name = u.Number + " \u00b7 " + u.Name,
                    description = RentalView.IsBlocked(u.IsAvailable, u.OutOfService, u.Quantity) ? Text.T("rental.Unit.Blocked") : u.Free == 0 ? Text.T("rental.Unit.Taken") : Text.T("rental.Unit.Free.Of", u.Free, u.Quantity),
                }),
                more = free.Total > number * RentalUnitService.CalendarSize,
            });
        },
        ex => Task.FromResult<IActionResult>(BadRequest(Said(ex))));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await contracts.FindAsync(Id, ct) is not { } contract)
        {
            return NotFound();
        }

        Contract = contract;
        Agree(contract);
        Stored = contract.Lines.FirstOrDefault(l => l.Id == Line);
        if (Line is not null && Stored is null)
        {
            return NotFound();
        }

        if (UnitId is { } unit)
        {
            Units = [new Choice(unit.ToString("D"), await units.FindAsync(unit, ct) is { } found ? found.Number + " \u00b7 " + found.Name : Text.T("rental.Filter.Unknown"))];
        }

        NewKey();
        return Page();
    }
}
