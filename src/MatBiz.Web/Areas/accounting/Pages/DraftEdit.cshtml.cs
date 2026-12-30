using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>The day and the text of an entry by hand (<c>/accounting/DraftEdit</c>, <c>?unposted=</c> for one that settles something that is not booked, <c>?id=</c> to change one).</summary>
[RequireRight(AccountingRights.Book)]
public sealed class DraftEditModel(JournalService journal, UnpostedService unposted, BooksService books, ICompanyClock clock, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    /// <summary>What of "not booked" it settles.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Unposted { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public DateOnly? EntryDate { get; set; }

    [BindProperty]
    public string? Text { get; set; }

    /// <summary>Where "Zurück" leads.</summary>
    public string BackHref => Id is { } id ? AccountingView.Draft(id) : Unposted is { } open ? AccountingView.Unposted(open) : AccountingModule.JournalPage;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (!await ReadyAsync(ct))
            {
                return ToSetup();
            }

            if (Id is { } id)
            {
                if (await journal.DraftAsync(id, ct) is not { } draft)
                {
                    return NotFound();
                }

                (Revision, EntryDate, Text, Unposted) = (draft.Revision, draft.EntryDate, draft.Text, draft.UnpostedId);
            }
            else if (Unposted is { } open)
            {
                if (await unposted.FindAsync(open, ct) is not { } item)
                {
                    return NotFound();
                }

                (EntryDate, Text) = (Ledger.OpenDay(item.Date, Books.ClosedUntil), item.Text);
            }
            else
            {
                EntryDate = await clock.TodayAsync(ct);
            }

            NewKey();
            return Page();
        },
        BackTo(AccountingModule.JournalPage));

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            NeedDay(EntryDate, nameof(EntryDate));
            if (!ModelState.IsValid)
            {
                return Again();
            }

            var input = new EntryDraftInput { Id = ChosenId, EntryDate = EntryDate, Text = Text, UnpostedId = Unposted, Revision = Revision };
            if (Id is { } id)
            {
                await journal.SaveDraftAsync(input, id, ct);
                return Redirect(AccountingView.Draft(id));
            }

            return await MakeAsync(
                async () => Redirect(AccountingView.Line((await journal.SaveDraftAsync(input, null, ct)).Id)),
                async made => await journal.DraftAsync(made, ct) is not null ? Redirect(AccountingView.Draft(made)) : await journal.FindAsync(made, ct) is not null ? Redirect(AccountingView.Entry(made)) : null);
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return Task.FromResult(Again());
        });

    public Task<IActionResult> OnPostDeleteAsync(CancellationToken ct) => Id is not { } id
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => journal.DeleteDraftAsync(id, ct), Kernel.Texts.Text.T("accounting.Flash.DraftDeleted"), AccountingModule.JournalPage, AccountingView.EditDraft(id));

    private IActionResult Again()
    {
        NewKey();
        return Page();
    }
}
