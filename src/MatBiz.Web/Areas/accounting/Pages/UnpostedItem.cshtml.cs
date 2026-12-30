using MatBiz.Accounting;
using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>Something that is not booked (<c>/accounting/UnpostedItem?id=</c>): why, and its three ways out: try again, book it by hand, say why it is not booked.</summary>
[RequireRight(AccountingRights.Read)]
public sealed class UnpostedItemModel(UnpostedService unposted, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    public UnpostedDto Item { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => ShowAsync(ct);

    /// <summary>Says why it is not booked.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            await unposted.DismissAsync(Id, new DismissInput(Note, Revision), ct);
            Flash(Text.T("accounting.Flash.Dismissed"));
            return Redirect(AccountingModule.UnpostedPage);
        },
        async ex =>
        {
            // settled meanwhile, the page has no form any more that could say it
            if (await unposted.FindAsync(Id, ct) is { State: not UnpostedState.Open })
            {
                FlashError(Said(ex));
                return Redirect(AccountingView.Unposted(Id));
            }

            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return await ShowAsync(ct);
        });

    public Task<IActionResult> OnPostRetryAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            var result = await unposted.RetryAsync(Id, ct);
            if (result.Left > 0)
            {
                FlashError(Text.T("accounting.Flash.StillUnposted"));
                return Redirect(AccountingView.Unposted(Id));
            }

            Flash(Text.T("accounting.Flash.Retried.One", 1));
            return Redirect(await unposted.FindAsync(Id, ct) is { EntryId: { } entry } ? AccountingView.Entry(entry) : AccountingModule.UnpostedPage);
        },
        BackTo(AccountingView.Unposted(Id)));

    public Task<IActionResult> OnPostReopenAsync(CancellationToken ct) =>
        DoAsync(() => unposted.ReopenAsync(Id, Revision, ct), Text.T("accounting.Flash.Reopened"), AccountingView.Unposted(Id));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        await ReadyAsync(ct);
        if (await unposted.FindAsync(Id, ct) is not { } item)
        {
            return NotFound();
        }

        (Item, Revision) = (item, item.Revision);
        return Page();
    }
}
