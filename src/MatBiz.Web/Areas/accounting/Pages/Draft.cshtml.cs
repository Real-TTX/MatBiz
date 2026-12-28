using MatBiz.Accounting.Business;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>An entry by hand while it is written (<c>/accounting/Draft?id=</c>): its lines and what is missing. Once both sides are the same, the button books it.</summary>
[RequireRight(AccountingRights.Book)]
public sealed class DraftModel(JournalService journal, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public EntryDraftDto Draft { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        await ReadyAsync(ct);
        if (await journal.DraftAsync(Id, ct) is not { } draft)
        {
            // booked meanwhile: the entry has its id
            return await journal.FindAsync(Id, ct) is not null ? Redirect(AccountingView.Entry(Id)) : NotFound();
        }

        Draft = draft;
        return Page();
    }

    public Task<IActionResult> OnPostPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var entry = await journal.PostDraftAsync(Id, ct);
            Flash(Text.T("accounting.Flash.Posted", entry.Number));
            return Redirect(AccountingView.Entry(entry.Id));
        },
        BackTo(AccountingView.Draft(Id)));
}
