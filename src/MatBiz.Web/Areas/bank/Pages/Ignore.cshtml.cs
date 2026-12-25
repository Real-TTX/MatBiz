using MatBiz.Bank.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>Sets a movement aside that belongs to no invoice (<c>/bank/Ignore?id=</c>): the note says why.</summary>
[RequireRight(BankRights.Match)]
public sealed class IgnoreModel(MatchingService matching, IBizHost host) : BankPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    /// <summary>The movement.</summary>
    public BankTransactionDto Movement { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(() => ShowAsync(ct), () => Task.FromResult<IActionResult>(Leave(BankView.Transaction(Id))));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await matching.IgnoreAsync(Id, Note, ct);
            Flash(Text.T("bank.Flash.Ignored"));
            return Redirect(BankView.Transaction(Id));
        },
        () => ShowAsync(ct));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await matching.FindAsync(Id, ct) is not { } movement)
        {
            return NotFound();
        }

        Movement = movement;
        return movement is { State: BankTransactionState.Open, Assigned: 0m } ? Page() : Leave(BankView.Transaction(Id));
    }
}
