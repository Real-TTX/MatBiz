using MatBiz.Contracts;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Payments;
using MatBiz.Payments.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Payments.Pages.Dunning;

/// <summary>
/// A dunning letter (<c>/payments/Dunning/Notice?id=</c>): what it asks for, its PDF (<c>?handler=Pdf</c>) and where its mail stands. A letter is never changed; its mail goes out once, and again
/// only when it surely did not arrive.
/// </summary>
[RequireRight(PaymentsModule.Read)]
public sealed class NoticeModel(DunningService dunning, IBizHost host) : PaymentPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>Where the mail goes to.</summary>
    [BindProperty]
    public string? To { get; set; }

    /// <summary>The letter.</summary>
    public DunningNoticeDetailDto Notice { get; private set; } = null!;

    /// <summary>Whether the one who acts may open the PDF, which names the contact.</summary>
    public bool MayOpen => Has(ContactNames.Read);

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => BookAsync(() => ShowAsync(true, ct), () => Task.FromResult<IActionResult>(NotFound()));

    /// <summary>The PDF.</summary>
    public Task<IActionResult> OnGetPdfAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            if (await dunning.NoticePdfAsync(Id, ct) is not { } file)
            {
                return NotFound();
            }

            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.CacheControl = "private, no-cache";
            return File(file.Content, file.ContentType, file.FileName);
        },
        () => Task.FromResult<IActionResult>(NotFound()));

    /// <summary>Sends the letter by mail.</summary>
    public Task<IActionResult> OnPostSendAsync(CancellationToken ct) => BookAsync(
        async () =>
        {
            var sent = await dunning.SendAsync(Id, new DunningMailInput(To), ct);
            Flash(Text.T("payments.Flash.Queued", sent.MailTo ?? string.Empty));
            return Redirect(PaymentView.Notice(Id));
        },
        () => ShowAsync(false, ct));

    private async Task<IActionResult> ShowAsync(bool fill, CancellationToken ct)
    {
        if (await dunning.NoticeAsync(Id, ct) is not { } notice)
        {
            return NotFound();
        }

        Notice = notice;
        To = fill ? notice.Email : To;
        return Page();
    }
}
