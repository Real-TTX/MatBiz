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

/// <summary>Takes units of a contract back (<c>/rental/Contracts/Return?id=</c>): how each came back, and until when the rent is charged.</summary>
[RequireRight(RentalModule.Write)]
public sealed class ReturnModel(RentalContractService contracts, IBizHost host) : RentalPageModel(host)
{
    /// <summary>What was seen of one line.</summary>
    public sealed class Entry
    {
        public Guid Id { get; set; }

        /// <summary>How it came back (<see cref="RentalReturnState"/>); empty when it is still out.</summary>
        public string? State { get; set; }

        public int? Affected { get; set; }

        public string? Note { get; set; }

        public bool Block { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public DateOnly? ChargeUntil { get; set; }

    [BindProperty]
    public List<Entry> Lines { get; set; } = [];

    public RentalContractDto Contract { get; private set; } = null!;

    public IReadOnlyList<Choice> States { get; } =
        [.. Enum.GetValues<RentalReturnState>().Select(s => new Choice(s.ToString(), Text.T("rental.State." + s))), new Choice(string.Empty, Text.T("rental.State.StillOut"))];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await contracts.FindAsync(Id, ct) is not { } contract)
            {
                return NotFound();
            }

            (Contract, Revision, Date) = (contract, contract.Revision, await contracts.TodayAsync(ct));
            Lines = [.. contract.Lines.Where(l => l.HandedOutOn is not null && l.ReturnedOn is null).Select(l => new Entry { Id = l.Id, State = nameof(RentalReturnState.Ok), Block = true })];
            return Lines.Count > 0 ? Page() : Redirect(RentalView.Contract(Id));
        },
        BackTo(RentalModule.ContractPages));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var back = Lines.Where(l => Enum.TryParse<RentalReturnState>(l.State, out _))
                .Select(l => new ReturnLineInput(l.Id, Enum.Parse<RentalReturnState>(l.State!), l.Affected, l.Note, l.Block)).ToList();
            var after = await contracts.ReturnAsync(Id, new ReturnInput { Revision = Revision, Date = Date, ChargeUntil = ChargeUntil, Lines = back }, ct);
            Flash(Text.T(after.Status == RentalStatus.Returned ? "rental.Flash.Returned" : "rental.Flash.ReturnedSome"));
            return Redirect(RentalView.Contract(Id));
        },
        ex =>
        {
            AddError(ex.Field is nameof(Date) or nameof(ChargeUntil) ? ex.Field : null, Said(ex));
            return ShowAsync(ct);
        });

    /// <summary>The form with what stands in it, for the lines that are still out.</summary>
    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await contracts.FindAsync(Id, ct) is not { } contract)
        {
            return NotFound();
        }

        (Contract, Revision) = (contract, contract.Revision);
        var said = Lines.ToLookup(l => l.Id);
        var still = contract.Lines.Where(l => l.HandedOutOn is not null && l.ReturnedOn is null).ToList();
        if (still.Count != Lines.Count || !still.Select(l => l.Id).SequenceEqual(Lines.Select(l => l.Id)))
        {
            // the rows changed, so what the form said stands at other places
            ModelState.Keys.Where(k => k.StartsWith(nameof(Lines), StringComparison.Ordinal)).ToList().ForEach(k => ModelState.Remove(k));
        }

        Lines = [.. still.Select(l => said[l.Id].FirstOrDefault() ?? new Entry { Id = l.Id, State = nameof(RentalReturnState.Ok), Block = true })];
        if (Lines.Count > 0)
        {
            return Page();
        }

        FlashError(Text.T("rental.Error.AlreadyReturned"));
        return Redirect(RentalView.Contract(Id));
    }
}
