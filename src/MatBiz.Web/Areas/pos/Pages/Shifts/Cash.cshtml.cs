using MatBiz.Contracts.Pos;
using MatBiz.Domain.Pos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Pos.Pages.Shifts;

/// <summary>Puts cash into the drawer or takes some out (<c>/pos/Shifts/Cash?id=</c>). Sent twice it moves once.</summary>
[RequireRight(PosRights.Close)]
public sealed class CashModel(ShiftService shifts, IBizHost host) : PosPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The id of the move: the form sent twice makes one.</summary>
    [BindProperty]
    public Guid Key { get; set; }

    [BindProperty]
    public CashMoveKind Kind { get; set; } = CashMoveKind.Deposit;

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The shift.</summary>
    public PosShiftDto Shift { get; private set; } = null!;

    /// <summary>The two ways.</summary>
    public IReadOnlyList<Choice> Kinds { get; } = [.. Enum.GetValues<CashMoveKind>().Select(k => new Choice(k.ToString(), Text.T("pos.Move." + k)))];

    public Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Key = Guid.CreateVersion7();
        return ShowAsync(ct);
    }

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            var shift = await shifts.MoveCashAsync(Id, new PosCashInput(Kind, Typed(Amount, nameof(Amount)), Reason, Key == Guid.Empty ? null : Key), ct);
            Flash(Text.T("pos.Flash.Cash", PosView.Money(shift.ExpectedCash, shift.Currency)));
            return Redirect(Has(PosRights.Read) ? PosView.Shift(Id) : PosView.Till(shift.RegisterId));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await shifts.FindAsync(Id, ct) is not { } shift)
        {
            return NotFound();
        }

        Shift = shift;
        return shift.State == TillShiftState.Open || !Has(PosRights.Read) ? Page() : Redirect(PosView.Shift(Id));
    }
}
