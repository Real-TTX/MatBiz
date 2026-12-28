using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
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

/// <summary>Makes or changes a rental contract (<c>/rental/Contracts/Edit</c>, <c>?id=</c> for one that exists, <c>?contact=</c> for a new one); deletes a draft. A new one goes on with its first unit.</summary>
[RequireRight(RentalModule.Write)]
public sealed class EditModel(RentalContractService contracts, IContactReader contacts, IBizHost host) : RentalPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>The customer: a contact.</summary>
    [BindProperty]
    public Guid? ContactId { get; set; }

    [BindProperty]
    public DateOnly? FromDate { get; set; }

    [BindProperty]
    public DateOnly? ToDate { get; set; }

    [BindProperty]
    public RentalCycle Cycle { get; set; }

    [BindProperty]
    public string? AgreedDeposit { get; set; }

    [BindProperty]
    public string? Notes { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The contract as it is stored; null for a new one.</summary>
    public RentalContractDto? Stored { get; private set; }

    /// <summary>The customer that is chosen.</summary>
    public IReadOnlyList<Choice> Contacts { get; private set; } = [];

    /// <summary>Whether another customer can be chosen: in a draft, and when the one of the contract is locked or gone.</summary>
    public bool CanChooseContact { get; private set; }

    public IReadOnlyList<Choice> Cycles { get; } = [.. Enum.GetValues<RentalCycle>().Select(c => new Choice(c.ToString(), Text.T("rental.Cycle." + c)))];

    public Task<IActionResult> OnGetAsync(Guid? contact, CancellationToken ct) => TryAsync(
        async () =>
        {
            if (Id is { } id)
            {
                if (await contracts.FindAsync(id, ct) is not { } c)
                {
                    return NotFound();
                }

                if (c.Status is RentalStatus.Closed or RentalStatus.Cancelled)
                {
                    return Redirect(RentalView.Contract(id));
                }

                (ContactId, FromDate, ToDate, Cycle, AgreedDeposit, Notes, Revision) = (c.ContactId, c.FromDate, c.ToDate, c.Cycle, RentalView.PriceField(c.AgreedDeposit), c.Notes, c.Revision);
            }
            else
            {
                var today = await contracts.TodayAsync(ct);
                (ContactId, FromDate, ToDate, Cycle) = (contact, today, today, contracts.DefaultCycle);
            }

            return await ShowAsync(ct);
        },
        BackTo(RentalModule.ContractPages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var deposit = Number(AgreedDeposit, nameof(AgreedDeposit));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new RentalContractInput { Id = ChosenId, Revision = Revision, ContactId = ContactId, FromDate = FromDate, ToDate = ToDate, Cycle = Cycle, AgreedDeposit = deposit, Notes = Notes };
            if (Id is { } id)
            {
                Flash(Text.T("rental.Flash.ContractSaved", (await contracts.SaveAsync(input, id, ct)).Number));
                return Redirect(RentalView.Contract(id));
            }

            return await MakeAsync(
                async () =>
                {
                    var made = await contracts.SaveAsync(input, ct: ct);
                    Flash(Text.T("rental.Flash.ContractMade", made.Number));
                    return Redirect(RentalView.LinePage(made.Id));
                },
                async made => await contracts.FindAsync(made, ct) is null ? null : Redirect(RentalView.Contract(made)));
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => contracts.DeleteAsync(id, Revision, ct), Text.T("rental.Flash.ContractDeleted"), RentalModule.ContractPages, RentalView.EditContract(id));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        Stored = Id is { } id ? await contracts.FindAsync(id, ct) : null;
        if (Id is not null && Stored is null)
        {
            return NotFound();
        }

        CanChooseContact = Stored is null or { Status: RentalStatus.Draft } || await contacts.FindAsync(Stored.ContactId, ct) is null or { Status: ContactStatus.Locked };
        if (ContactId is { } contact)
        {
            var name = (Has("contacts.read") ? (await contacts.FindAsync(contact, ct))?.Name : null) ?? (Stored?.ContactId == contact ? Stored.ContactName : null);
            Contacts = [new Choice(contact.ToString("D"), name ?? Text.T("doc.List.UnknownContact"))];
        }

        NewKey();
        return Page();
    }
}
