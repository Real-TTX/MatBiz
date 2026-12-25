using MatBiz.Bank.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Bank;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>A movement (<c>/bank/Transaction?id=</c>): what the bank wrote, what it paid, and which invoices it could pay, each with the reasons. Choosing leads to a page of its own.</summary>
[RequireRight(BankRights.Read)]
public sealed class TransactionModel(MatchingService matching, IRecordLinks links, IBizHost host) : BankPage(host)
{
    /// <summary>The suggestions the page shows.</summary>
    private const int Shown = 5;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The movement.</summary>
    public BankTransactionDto Movement { get; private set; } = null!;

    /// <summary>The best suggestions; none for a movement that does not wait.</summary>
    public IReadOnlyList<BankMatchDto> Matches { get; private set; } = [];

    /// <summary>The pages of the documents it paid, by allocation.</summary>
    public Dictionary<Guid, string> Hrefs { get; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await matching.FindAsync(Id, ct) is not { } movement)
        {
            return NotFound();
        }

        Movement = movement;
        Matches = [.. (await matching.CandidatesAsync(Id, ct: ct)).Take(Shown)];
        foreach (var allocation in movement.Allocations)
        {
            if (allocation.DocumentId is { } document && await DocumentHref.FindAsync(links, allocation.Kind, document, ct) is { } href)
            {
                Hrefs[allocation.Id] = href;
            }
        }

        return Page();
    }

    /// <summary>Brings a movement back that was set aside.</summary>
    public Task<IActionResult> OnPostReopenAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await matching.ReopenAsync(Id, ct);
            Flash(Text.T("bank.Flash.Reopened"));
            return Redirect(BankView.Transaction(Id));
        },
        () => Task.FromResult<IActionResult>(Leave(BankView.Transaction(Id))));
}

/// <summary>Where a document a movement paid is shown.</summary>
internal static class DocumentHref
{
    /// <summary>The page of the document; null when it is gone, its module is off or the one who acts may not see it.</summary>
    public static async Task<string?> FindAsync(IRecordLinks links, BankItemKind kind, Guid document, CancellationToken ct)
    {
        foreach (var record in BankView.Records(kind, document))
        {
            if (await links.FindAsync(record, ct) is not null)
            {
                return links.HrefOf(record);
            }
        }

        return null;
    }
}
