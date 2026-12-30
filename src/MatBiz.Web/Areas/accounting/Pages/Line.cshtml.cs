using MatBiz.Accounting.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Accounting.Pages;

/// <summary>A line of an entry by hand (<c>/accounting/Line?id=</c> the draft, <c>&amp;line=</c> to change one). A new one begins with what is still missing.</summary>
[RequireRight(AccountingRights.Book)]
public sealed class LineModel(JournalService journal, AccountService accounts, BooksService books, IBizHost host) : AccountingPageModel(host, books)
{
    /// <summary>How many accounts the picker offers at once.</summary>
    private const int Offered = 30;

    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The line that is changed; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Line { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The number of the account.</summary>
    [BindProperty]
    public string? Account { get; set; }

    [BindProperty]
    public string? Debit { get; set; }

    [BindProperty]
    public string? Credit { get; set; }

    public EntryDraftDto Draft { get; private set; } = null!;

    /// <summary>The account that is chosen.</summary>
    public IReadOnlyList<Choice> Accounts { get; private set; } = [];

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => TryAsync(
        async () =>
        {
            if (await journal.DraftAsync(Id, ct) is not { } draft)
            {
                return NotFound();
            }

            if (Line is { } known)
            {
                if (draft.Lines.FirstOrDefault(l => l.Id == known) is not { } line)
                {
                    return NotFound();
                }

                (Revision, Account, Debit, Credit) = (line.Revision, line.Account, AccountingView.Field(line.Debit), AccountingView.Field(line.Credit));
            }
            else if (draft.Difference != 0m)
            {
                (Debit, Credit) = draft.Difference > 0m ? ((string?)null, AccountingView.Field(draft.Difference)) : (AccountingView.Field(-draft.Difference), (string?)null);
            }

            return await ShowAsync(ct);
        },
        BackTo(AccountingView.Draft(Id)));

    /// <summary>The accounts the picker offers.</summary>
    public async Task<IActionResult> OnGetAccountsAsync(string? q, CancellationToken ct)
    {
        var found = await accounts.SearchAsync(q, Offered + 1, activeOnly: true, ct);
        return new JsonResult(new
        {
            items = found.Take(Offered).Select(a => new { value = a.Number, name = a.Number + " " + a.Name, description = Text.T("accounting.Type." + a.Type) }), more = found.Count > Offered,
        });
    }

    public Task<IActionResult> OnPostAsync(bool next, CancellationToken ct) => TryAsync(
        async () =>
        {
            var (debit, credit) = (AmountOf(Debit, nameof(Debit)), AmountOf(Credit, nameof(Credit)));
            if (!ModelState.IsValid)
            {
                return await ShowAsync(ct);
            }

            var input = new EntryDraftLineInput { Id = ChosenId, Account = Account, Debit = debit ?? 0m, Credit = credit ?? 0m, Revision = Revision };
            if (Line is { } known)
            {
                await journal.ChangeLineAsync(Id, known, input, ct);
                return Redirect(AccountingView.Draft(Id));
            }

            return await MakeAsync(
                async () =>
                {
                    await journal.AddLineAsync(Id, input, ct);
                    return Redirect(next ? AccountingView.Line(Id) : AccountingView.Draft(Id));
                },
                async made =>
                {
                    if ((await journal.DraftAsync(Id, ct))?.Lines.FirstOrDefault(l => l.Id == made) is not { } there)
                    {
                        return null;
                    }

                    if ((there.Account, there.Debit, there.Credit) == (Account?.Trim(), input.Debit, input.Credit))
                    {
                        return Redirect(AccountingView.Draft(Id));
                    }

                    // the form came back with other values: its line is there, and stays as it is until it is changed
                    FlashError(Text.T("accounting.Error.LineThere"));
                    return Redirect(AccountingView.Line(Id, made));
                });
        },
        ex =>
        {
            AddError(ex is BizConflictException ? null : ex.Field, Said(ex));
            return ShowAsync(ct);
        });

    public Task<IActionResult> OnPostRemoveAsync(CancellationToken ct) => Line is not { } known
        ? Task.FromResult<IActionResult>(NotFound())
        : DoAsync(() => journal.RemoveLineAsync(Id, known, Revision, ct), Text.T("accounting.Flash.LineRemoved"), AccountingView.Draft(Id));

    private async Task<IActionResult> ShowAsync(CancellationToken ct)
    {
        if (await journal.DraftAsync(Id, ct) is not { } draft)
        {
            return NotFound();
        }

        Draft = draft;
        Accounts = await accounts.ByNumberAsync(Account, ct) is { } chosen ? [new Choice(chosen.Number, chosen.Number + " " + chosen.Name)] : [];
        NewKey();
        return Page();
    }
}
