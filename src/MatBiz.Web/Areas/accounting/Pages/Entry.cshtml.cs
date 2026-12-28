using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>An entry of the journal (<c>/accounting/Entry?id=</c>); the button undoes it with another one.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class EntryModel(JournalService journal, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public JournalEntryDto Entry { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await ReadyAsync(ct);
        if (await journal.FindAsync(Id, ct) is not { } entry)
        {
            return NotFound();
        }

        Entry = entry;
        return Page();
    }

    public Task<IActionResult> OnPostReverseAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var undone = await journal.ReverseAsync(Id, ct);
            Flash(Text.T("accounting.Flash.Reversed", undone.Number));
            return Redirect(AccountingView.Entry(undone.Id));
        },
        BackTo(AccountingView.Entry(Id)));
}
