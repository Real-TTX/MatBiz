using MatBiz.Contracts;
using MatBiz.Contracts.Rental;
using MatBiz.Domain.Rental;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Rental;
using MatBiz.Rental.Business;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Rental.Pages.Contracts;

/// <summary>
/// Money of the deposit (<c>/rental/Contracts/Deposit?id=</c> the contract, <c>&amp;kind=Received|Refunded|Retained</c> for a new entry, <c>&amp;entry=</c> for one that is there). What is
/// kept can go into the next invoice; the person chooses its tax case, none is suggested.
/// </summary>
[RequireRight(RentalModule.Write)]
public sealed class DepositModel(RentalContractService contracts, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public RentalDepositKind Kind { get; set; }

    /// <summary>The entry that is shown; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Entry { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Amount { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Method { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The tax case for the next invoice; empty when it stays off it.</summary>
    [BindProperty]
    public string? TaxCase { get; set; }

    public RentalContractDto Contract { get; private set; } = null!;

    public DepositDto? Stored { get; private set; }

    public IReadOnlyList<Choice> TaxCases { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            Date = await contracts.TodayAsync(ct);
            if (Entry is { } entry)
            {
                if (contract.Deposits.FirstOrDefault(d => d.Id == entry) is not { } known)
                {
                    return NotFound();
                }

                (TaxCase, Revision) = (known.InvoiceTaxCase, known.Revision);
            }
            else
            {
                Revision = contract.Revision;
                Amount = RentalView.PriceField(Kind == RentalDepositKind.Received ? (contract.AgreedDeposit ?? contract.SuggestedDeposit) - contract.HeldDeposit is { } open && open > 0m ? open : null
                    : Kind == RentalDepositKind.Refunded ? contract.HeldDeposit : null);
            }

            return contract.Status is RentalStatus.Closed or RentalStatus.Cancelled || (Entry is null && contract.Status == RentalStatus.Draft) ? Redirect(RentalView.Contract(Id)) : await ShowAsync(ct);
        },
        BackTo(RentalModule.ContractPages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Entry is { } entry)
            {
                await contracts.SetRetainedInvoiceAsync(Id, entry, TaxCase, Revision, ct);
                Flash(Text.T("rental.Flash.DepositSaved"));
                return Redirect(RentalView.Contract(Id));
            }

            var amount = Number(Amount, nameof(Amount));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            return await MakeAsync(
                async () =>
                {
                    await contracts.AddDepositAsync(
                        Id,
                        new DepositInput
                        {
                            Id = ChosenId, Revision = Revision, Kind = Kind, Amount = amount ?? 0m, Date = Date, Method = Method, Reason = Reason,
                            InvoiceTaxCase = Kind == RentalDepositKind.Retained ? TaxCase : null,
                        },
                        ct);
                    Flash(Text.T("rental.Flash.DepositSaved"));
                    return Redirect(RentalView.Contract(Id));
                },
                _ => Task.FromResult<IActionResult?>(null));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field == nameof(DepositInput.InvoiceTaxCase) ? nameof(TaxCase) : ex.Field, Said(ex));
            return ShowAsync(ct, ex is BizConflictException);
        });

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => Entry is not { } entry
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => contracts.RemoveDepositAsync(Id, entry, Revision, ct), Text.T("rental.Flash.DepositRemoved"), RentalView.Contract(Id), RentalView.Deposit(Id, entry));

    /// <summary>The form with what stands in it; after a conflict it says what is held now, so the next try counts.</summary>
    private async Task<IActionResult> ShowAsync(CancellationToken ct, bool anew = false)
    {
        if (await contracts.FindAsync(Id, ct) is not { } contract)
        {
            return NotFound();
        }

        Contract = contract;
        Stored = contract.Deposits.FirstOrDefault(d => d.Id == Entry);
        if (Entry is not null && Stored is null)
        {
            return NotFound();
        }

        Revision = anew ? Stored?.Revision ?? contract.Revision : Revision;
        TaxCases =
        [
            new Choice(string.Empty, Text.T("rental.TaxCase.None")),
            .. (await contracts.RetainedTaxCasesAsync(ct)).Select(k => new Choice(k, TaxTexts.Get(TaxTexts.CaseName(k), BizLanguages.Current))),
        ];
        NewKey();
        return Page();
    }
}
