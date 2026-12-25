using MatBiz.Bank.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>Takes an assignment back (<c>/bank/Unassign?id=&amp;allocation=</c>): its payment is reversed, invoice and movement are open again.</summary>
[RequireRight(BankRights.Match)]
public sealed class UnassignModel(MatchingService matching, IBizHost host) : BankPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid Allocation { get; set; }

    [BindProperty]
    public string? Reason { get; set; }

    /// <summary>The movement.</summary>
    public BankTransactionDto Movement { get; private set; } = null!;

    /// <summary>What is taken back: the document and the amount.</summary>
    public string Name { get; private set; } = string.Empty;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Leave(BankView.Transaction(Id))));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await matching.UnassignAsync(Id, Allocation, Reason, ct);
            Flash(Text.T("bank.Flash.Unassigned"));
            return Redirect(BankView.Transaction(Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await matching.FindAsync(Id, ct) is not { } movement || movement.Allocations.FirstOrDefault(a => a.Id == Allocation) is not { } allocation)
        {
            return NotFound();
        }

        if (allocation.TakenBack)
        {
            // somebody was faster
            return Leave(BankView.Transaction(Id));
        }

        Movement = movement;
        Name = (allocation.DocumentNumber is { } number ? number + " \u00b7 " : string.Empty) + BankView.Money(allocation.Amount + allocation.Credit, movement.Currency);
        return Page();
    }
}
