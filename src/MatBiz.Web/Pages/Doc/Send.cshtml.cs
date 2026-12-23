using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Web.Documents;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Doc;

/// <summary>
/// Sends an issued document by mail (<c>/doc/Send?id=</c>, V-11): recipients, subject and text from the template of its type, the stored files, a link when the
/// installation has a public address. The number of the mail the person was offered goes back with the form, so the same mail never goes out twice.
/// </summary>
public sealed class SendModel(IServiceProvider services, DocumentDispatchService dispatches) : DispatchPageModel(services)
{
    [BindProperty]
    public string? To { get; set; }

    [BindProperty]
    public string? Cc { get; set; }

    [BindProperty]
    public string? Subject { get; set; }

    [BindProperty]
    public string? Body { get; set; }

    /// <summary>Whether the files go with it; a switch that is off posts nothing, so this starts as off.</summary>
    [BindProperty]
    public bool AttachFiles { get; set; }

    [BindProperty]
    public bool IncludeLink { get; set; }

    [BindProperty]
    public int Attempt { get; set; }

    /// <summary>What the mail would be now.</summary>
    public DispatchProposalDto Proposal { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => WithAsync(
        write: true,
        async () =>
        {
            Proposal = await dispatches.ProposeAsync(Id, ct);
            (To, Cc, Subject, Body, AttachFiles, IncludeLink, Attempt) = (Proposal.To, Proposal.Cc, Proposal.Subject, Proposal.Body, true, Proposal.IncludeLink, Proposal.Attempt);
            return Page();
        },
        ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => WithAsync(
        write: true,
        async () =>
        {
            Proposal = await dispatches.ProposeAsync(Id, ct);
            try
            {
                // an empty field is what the person wants, not the proposal; only recipients nobody may change post nothing
                var empty = Proposal.RecipientFixed ? null : string.Empty;
                var sent = await dispatches.SendAsync(Id, new DispatchInput(To ?? empty, Cc ?? empty, Subject ?? string.Empty, Body ?? string.Empty, IncludeLink, AttachFiles, Attempt), automatic: false, ct);
                Flash(T("dispatch.Send.Done", sent.To ?? string.Empty));
                return Redirect(DispatchView.Href(Id));
            }
            catch (BizException ex) when (ex.Code is "mail_waiting" or "mail_changed")
            {
                // another click or another person was first: the page of the sending shows that mail
                FlashError(T(ex.TextKey, [.. ex.Args]));
                return Redirect(DispatchView.Href(Id));
            }
            catch (BizException ex) when (Refusal(ex) is null)
            {
                AddError(ex.Field, T(ex.TextKey, [.. ex.Args]));
                return Page();
            }
        },
        ct);
}
