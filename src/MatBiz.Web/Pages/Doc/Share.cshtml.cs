using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Web.Documents;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Doc;

/// <summary>Makes a link to an issued document for somebody without an account (<c>/doc/Share?id=</c>, V-11); without a public address it says what to set.</summary>
public sealed class ShareModel(IServiceProvider services, DocumentShareService shares) : DispatchPageModel(services)
{
    [BindProperty]
    public string? Heading { get; set; }

    [BindProperty]
    public string? Message { get; set; }

    [BindProperty]
    public string? RecipientName { get; set; }

    [BindProperty]
    public int? Days { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    /// <summary>Whether links can be made.</summary>
    public bool CanShare => shares.CanShare;

    /// <summary>Whether the person may enter the public address: it is a setting of the installation.</summary>
    public bool IsAdmin => Actor.IsAdmin;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => WithAsync(
        write: true,
        async () =>
        {
            if (!await shares.MayShareAsync(Id, ct))
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }

            RecipientName = Document.Contact?.Name;
            Days = shares.Days;
            return Page();
        },
        ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => WithAsync(
        write: true,
        async () =>
        {
            if (Days is null)
            {
                AddError(nameof(Days), T("dispatch.Error.Days", DocumentShareService.MaxDays));
                return Page();
            }

            try
            {
                await shares.CreateAsync(Id, new ShareInput(Heading, Message, RecipientName, Days, Password), ct);
                Flash(T("dispatch.Share.Done"));
                return Redirect(DispatchView.Href(Id));
            }
            catch (BizException ex) when (Refusal(ex) is null)
            {
                AddError(ex.Field == nameof(ShareInput.Title) ? nameof(Heading) : ex.Field, T(ex.TextKey, [.. ex.Args]));
                return Page();
            }
        },
        ct);
}
