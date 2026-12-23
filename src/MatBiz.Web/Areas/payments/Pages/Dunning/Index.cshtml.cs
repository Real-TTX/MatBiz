using MatBiz.Contracts;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Dunning;

/// <summary>
/// The dunning run (<c>/payments/Dunning</c>): who gets a letter today, a card per contact with its invoices ticked. Only the button writes the letters of the ticked ones; what was paid or
/// blocked since the page was drawn stays away and is named afterwards.
/// </summary>
[RequireRight(PaymentsModule.Dunning)]
[RequestFormLimits(ValueCountLimit = DunningService.MaxItems + 100)]
public sealed class IndexModel(DunningService dunning, IMail mail, IBizHost host) : PaymentPageModel(host)
{
    /// <summary>How many numbers a message names.</summary>
    private const int Named = 5;

    /// <summary>The day the page was drawn for.</summary>
    [BindProperty]
    public DateOnly? AsOf { get; set; }

    /// <summary>The ticked invoices.</summary>
    [BindProperty]
    public List<Guid> Items { get; set; } = [];

    /// <summary>The letters go out by mail at once.</summary>
    [BindProperty]
    public bool Mail { get; set; }

    /// <summary>What a run would write.</summary>
    public DunningProposalDto Proposal { get; private set; } = null!;

    /// <summary>Whether there is a way for mails, and the one who acts may send one to a contact.</summary>
    public bool MayMail { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            await LoadAsync(ct);
            Items = [.. Proposal.Contacts.SelectMany(c => c.Items).Select(i => i.ItemId)];
            Mail = MayMail;
            return Page();
        },
        () => Task.FromResult<IActionResult>(Page()));

    /// <summary>Writes the letters of the ticked invoices.</summary>
    public Task<IActionResult> OnPostAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            var run = await dunning.RunAsync(new DunningSelection(Items, AsOf, Mail), ct);
            if (run.Notices.Count > 0)
            {
                Flash(run.Notices.Count == 1 ? Text.T("payments.Flash.Dunned.One", run.Notices[0].Number) : Text.T("payments.Flash.Dunned", run.Notices.Count));
            }

            // one message for all of it: a second one would replace the first
            List<string> news = [];
            if (run.Failed.Count > 0)
            {
                news.Add(Text.T("payments.Flash.Failed", Some(run.Failed)));
            }

            if (run.AlreadyDunned.Count > 0)
            {
                news.Add(Text.T("payments.Flash.AlreadyDunned", Some(run.AlreadyDunned)));
            }

            if (run.LeftOut.Except(run.AlreadyDunned).ToList() is { Count: > 0 } gone)
            {
                news.Add(Text.T("payments.Flash.LeftOut", Some(gone)));
            }

            if (run.NotSent > 0)
            {
                news.Add(run.NotSent == 1 ? Text.T("payments.Flash.NotSent.One") : Text.T("payments.Flash.NotSent", run.NotSent));
            }

            if (news.Count > 0)
            {
                FlashError(string.Join(" ", news));
            }

            return Redirect(run.Notices.Count switch
            {
                0 when run.AlreadyDunned.Count == 0 => PaymentsModule.DunningPages,
                1 when run.Failed.Count == 0 => PaymentView.Notice(run.Notices[0].Id),
                _ => PaymentsModule.NoticePages,
            });
        },
        async () =>
        {
            await LoadAsync(ct);
            return Page();
        });

    /// <summary>The first numbers of a list, and how many more there are.</summary>
    private static string Some(IReadOnlyList<string> numbers) => string.Join(", ", numbers.Take(Named)) + (numbers.Count > Named ? " +" + (numbers.Count - Named) : string.Empty);

    private async Task LoadAsync(CancellationToken ct)
    {
        Proposal = await dunning.ProposeAsync(null, ct);
        AsOf = Proposal.AsOf;
        MayMail = Has(ContactNames.Read) && (await mail.StatusAsync(ct)).Available;
    }
}
