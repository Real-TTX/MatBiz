using MatBiz.Contracts;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>Gives a contract up before anything was handed out (<c>/rental/Contracts/Cancel?id=</c>).</summary>
[RequireRight(RentalModule.Write)]
public sealed class CancelModel(RentalContractService contracts, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    public RentalContractDto Contract { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            await contracts.CancelAsync(Id, Reason, Revision, ct);
            Flash(Text.T("rental.Flash.Cancelled"));
            return Redirect(RentalView.Contract(Id));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await contracts.FindAsync(Id, ct) is not { } contract)
        {
            return NotFound();
        }

        (Contract, Revision) = (contract, contract.Revision);
        return RentalRules.CanFollow(contract.Status, RentalStatus.Cancelled) ? Page() : Redirect(RentalView.Contract(Id));
    }
}
