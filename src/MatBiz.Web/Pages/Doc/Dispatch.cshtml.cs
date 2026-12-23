using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Web.Documents;
using MatBiz.Web.Records;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Doc;

/// <summary>The tab "Versand" of a document (<c>/doc/Dispatch?id=</c>, V-11): every dispatch with what became of it, and the links to it with their buttons.</summary>
public sealed class DispatchModel(IServiceProvider services, DocumentDispatchService dispatches, DocumentShareService shares) : DispatchPageModel(services)
{
    /// <summary>The head with the tabs of the document; null for a type that is no record of its own.</summary>
    public RecordHeadModel? Head { get; private set; }

    /// <summary>The dispatches, newest first.</summary>
    public IReadOnlyList<DispatchDto> Dispatches { get; private set; } = [];

    /// <summary>The shares, newest first; their links only for who may make one.</summary>
    public IReadOnlyList<ShareDto> Shares { get; private set; } = [];

    /// <summary>Whether the person may send and share it now.</summary>
    public bool MaySend => Type.CanWrite && Document.Phase == DocumentPhase.Issued;

    /// <summary>Whether the person may make a link to it now.</summary>
    public bool MayShare { get; private set; }

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => WithAsync(
        write: false,
        async () =>
        {
            Head = await HeadAsync("doc.dispatch", ct);
            Dispatches = await dispatches.ListAsync(Id, ct);
            Shares = await shares.ListAsync(Id, ct);
            MayShare = MaySend && await shares.MayShareAsync(Id, ct);

            // the links stand on this page: no copy of it is kept anywhere
            Response.Headers.CacheControl = "no-store";
            return Page();
        },
        ct);

    /// <summary>Revokes the link <paramref name="share"/>.</summary>
    public async Task<IActionResult> OnPostRevokeAsync(Guid share, CancellationToken ct)
    {
        try
        {
            await shares.RevokeAsync(share, Id, ct);
            Flash(T("dispatch.Share.Revoked"));
            return Redirect(DispatchView.Href(Id));
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
    }
}
