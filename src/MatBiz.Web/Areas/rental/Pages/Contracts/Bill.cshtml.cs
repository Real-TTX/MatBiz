using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>Bills the rent of a contract (<c>/rental/Contracts/Bill?id=</c>, <c>&amp;until=</c> the last day): it shows what goes on the invoice, then makes its draft and opens it.</summary>
[RequireRight(RentalModule.Bill)]
public sealed class BillModel(RentalContractService contracts, RentalBillingService billing, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The last day a section may end on; null for today, and for everything once all is back.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Until { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>Whether the person said yes to a second invoice.</summary>
    [BindProperty]
    public bool Again { get; set; }

    public RentalDueDto Due { get; private set; } = null!;

    /// <summary>The invoice that names this contract already although nothing of it stands there.</summary>
    public RentalInvoiceRef? OtherInvoice { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            if (!RentalRules.IsBillable(contract.Status))
            {
                return Redirect(RentalView.Contract(Id));
            }

            (Due, Revision) = (await billing.PreviewAsync(Id, Until, ct), contract.Revision);
            OtherInvoice = await billing.OtherInvoiceAsync(contract, ct);
            return Page();
        },
        BackTo(RentalView.Contract(Id)));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await billing.BillAsync(Id, Until, Revision, Again, ct);
            Flash(Text.T(result.Existing ? "rental.Flash.BilledBefore" : "rental.Flash.Billed"));
            return Redirect(RentalView.Invoice(result.InvoiceId));
        },
        BackTo(RentalView.Bill(Id, Until)));
}
