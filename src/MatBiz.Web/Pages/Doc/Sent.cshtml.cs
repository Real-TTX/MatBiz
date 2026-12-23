using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Web.Documents;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Doc;

/// <summary>Notes that a document went out by post, in person or with the person's own mail program (<c>/doc/Sent?id=</c>, V-11).</summary>
public sealed class SentModel(IServiceProvider services, DocumentDispatchService dispatches) : DispatchPageModel(services)
{
    /// <summary>The ways a person can note.</summary>
    public static IReadOnlyList<DispatchChannel> Channels { get; } = [DispatchChannel.Post, DispatchChannel.Handover, DispatchChannel.Client];

    [BindProperty]
    public DispatchChannel Channel { get; set; } = DispatchChannel.Post;

    [BindProperty]
    public string? Note { get; set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => WithAsync(write: true, () => Task.FromResult<IActionResult>(Page()), ct);

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => WithAsync(
        write: true,
        async () =>
        {
            try
            {
                await dispatches.MarkSentAsync(Id, Channel, Note, ct);
                Flash(T("dispatch.Mark.Done"));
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
