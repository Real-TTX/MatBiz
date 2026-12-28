using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>Hands out units of a contract (<c>/rental/Contracts/HandOut?id=</c>), all of them unless somebody takes a tick away.</summary>
[RequireRight(RentalModule.Write)]
public sealed class HandOutModel(RentalContractService contracts, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The lines with a tick.</summary>
    [BindProperty]
    public List<Guid> Lines { get; set; } = [];

    public RentalContractDto Contract { get; private set; } = null!;

    /// <summary>What was not handed out yet.</summary>
    public IReadOnlyList<RentalLineDto> Waiting => [.. Contract.Lines.Where(l => l.HandedOutOn is null)];

    /// <summary>Where the deposit is booked that has to come first; null when nothing is missing.</summary>
    public string? DepositHref => contracts.DepositRequired && ((Contract.AgreedDeposit ?? Contract.SuggestedDeposit) is { } needed ? Contract.HeldDeposit < needed : Contract.HeldDeposit <= 0m)
        ? RentalView.Deposit(Id, RentalDepositKind.Received)
        : null;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            (Contract, Revision) = (contract, contract.Revision);
            Lines = [.. Waiting.Select(l => l.Id)];
            return contract.Status is RentalStatus.Reserved or RentalStatus.Out && Lines.Count > 0 ? Page() : Redirect(RentalView.Contract(Id));
        },
        BackTo(RentalModule.ContractPages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            await contracts.HandOutAsync(Id, Lines, Revision, ct);
            Flash(Text.T("rental.Flash.HandedOut"));
            return Redirect(RentalView.Contract(Id));
        },
        async ex =>
        {
            AddError(null, Said(ex));
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            (Contract, Revision) = (contract, contract.Revision);
            return Page();
        });
}
