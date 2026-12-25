using MatBiz.Bank.Business;
using MatBiz.Contracts.Bank;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Bank.Pages;

/// <summary>The tab "Bankumsätze" of an invoice (<c>/bank/Document?kind=&amp;id=</c>): the movements that paid it. 404 for a document the one who acts does not see.</summary>
[RequireRight(BankRights.Read)]
public sealed class DocumentModel(MatchingService matching, IRecordLinks links, IRecordContributions contributions, IBizHost host) : BankPage(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>What the document is.</summary>
    [BindProperty(SupportsGet = true)]
    public BankItemKind Kind { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The movements, the newest first.</summary>
    public IReadOnlyList<BankTransactionDto> Movements { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        foreach (var record in BankView.Records(Kind, Id))
        {
            if (await RecordView.HeadAsync(links, contributions, record, BankTabs.Document, ct) is { } head)
            {
                (Head, Movements) = (head, await matching.OfDocumentAsync(Kind, Id, ct));
                return Page();
            }
        }

        return NotFound();
    }
}
