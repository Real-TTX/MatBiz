using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Shifts;

/// <summary>
/// Closes a shift with the cash somebody counted (<c>/pos/Shifts/Close?id=</c>). The page does not say what should be there: who counts, counts. The difference stands in the report.
/// </summary>
[RequireRight(PosRights.Close)]
public sealed class CloseModel(ShiftService shifts, IBizHost host) : PosPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>How many sales and moves of cash the page saw: when more came since, it has to be counted again.</summary>
    [BindProperty]
    public int Entries { get; set; }

    [BindProperty]
    public string? CountedCash { get; set; }

    /// <summary>The shift.</summary>
    public PosShiftDto Shift { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(sent: false, ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var report = await shifts.CloseAsync(Id, new PosCloseInput(Typed(CountedCash, nameof(CountedCash)), Entries), ct);
            Flash(Text.T("pos.Flash.Closed", report.Shift.ClosingNumber ?? 0));
            return Redirect(PosView.Shift(Id));
        },
        () => ShowAsync(sent: true, ct));

    private async Task<IActionResult> ShowAsync(bool sent, CancellationToken ct)
    {
        if (await shifts.FindAsync(Id, ct) is not { } shift)
        {
            return NotFound();
        }

        // whatever else was wrong with the form: the page takes the new number only together with the word that something came
        var moved = Text.T("pos.Error.ShiftMoved");
        if (sent && Entries != shift.Entries && !ModelState.Values.Any(v => v.Errors.Any(e => e.ErrorMessage == moved)))
        {
            AddError(null, moved);
        }

        Shift = shift;
        Entries = shift.Entries;
        ModelState.Remove(nameof(Entries));
        return shift.State == TillShiftState.Open ? Page() : Redirect(PosView.Shift(Id));
    }
}
