using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Documents;

/// <summary>What the pages say about a dispatch and a share (V-11).</summary>
public static class DispatchView
{
    /// <summary>The page of the sending and the shares of a document.</summary>
    public static string Href(Guid document) => "/doc/Dispatch?id=" + document.ToString("D");

    /// <summary>The colour of the state of a dispatch.</summary>
    public static string Pill(DispatchState state) => DocumentFormat.Pill(state switch
    {
        DispatchState.Sent => DocumentTone.Success,
        DispatchState.Failed => DocumentTone.Danger,
        DispatchState.Unclear => DocumentTone.Warning,
        _ => DocumentTone.Info,
    });

    /// <summary>The colour of the state of a share.</summary>
    public static string Pill(ShareState state) => DocumentFormat.Pill(state switch
    {
        ShareState.Active => DocumentTone.Success,
        ShareState.Expired => DocumentTone.Neutral,
        _ => DocumentTone.Danger,
    });

    /// <summary>A dispatch in one line for the head of its document: "per Mail an … am …".</summary>
    public static string Line(DispatchDto dispatch)
    {
        ArgumentNullException.ThrowIfNull(dispatch);
        var when = UiDates.Stamp(dispatch.Sent ?? dispatch.Created);
        if (dispatch.Channel != DispatchChannel.Mail)
        {
            return Text.T("dispatch.Head.Other", Text.T("dispatch.Channel." + dispatch.Channel), when);
        }

        var to = dispatch.To ?? string.Empty;
        return dispatch.State switch
        {
            DispatchState.Sent => Text.T("dispatch.Head.Mail", to, when),
            DispatchState.Failed => Text.T("dispatch.Head.Failed", to),
            DispatchState.Unclear => Text.T("dispatch.Head.Unclear", to),
            _ => Text.T("dispatch.Head.Waiting", to),
        };
    }
}

/// <summary>
/// The pages of the sending and sharing of one document of any type (<c>/doc/Send</c>, <c>/doc/Sent</c>, <c>/doc/Share</c>, <c>/doc/Dispatch</c>, V-11): the document of
/// the address names its type, which says the rights.
/// </summary>
public abstract class DispatchPageModel(IServiceProvider services) : DocumentPageModel(services)
{
    private string _typeId = string.Empty;

    protected override string TypeId => _typeId;

    /// <summary>The document.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    /// <summary>The document as the person sees it.</summary>
    public DocumentDto Document { get; private set; } = null!;

    /// <summary>Its type.</summary>
    public DocumentTypeDto Type { get; private set; } = null!;

    /// <summary>Its type and number.</summary>
    public string Name => Type.Name + " " + Document.Number;

    /// <summary>Its view.</summary>
    public string DetailsHref => ListHref(Type) + "/Details?id=" + Id;

    /// <summary>Whether the person has <paramref name="right"/>.</summary>
    public bool Has(string right) => Actor.Has(right);

    /// <summary>The way back to the list and the document, then <paramref name="page"/>.</summary>
    public List<(string, string?)> Crumbs(string page) => [(Document.Number ?? Type.Name, DetailsHref), (Text.T("dispatch.Tab"), DispatchView.Href(Id)), (page, null)];

    /// <summary>
    /// Runs <paramref name="show"/> with the document: 404 for one that is not there or cannot be sent, 403 without the right (with <paramref name="write"/> the one to
    /// write the type); one that was never issued goes back to its view, which says what to do.
    /// </summary>
    protected async Task<IActionResult> WithAsync(bool write, Func<Task<IActionResult>> show, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(show);
        try
        {
            if (await Documents.GetAsync(Id, ct) is not { } document)
            {
                return NotFound();
            }

            _typeId = document.TypeId;
            if (await TypeAsync(ct) is not { CanBeSent: true } type)
            {
                return NotFound();
            }

            if (write && !type.CanWrite)
            {
                return StatusCode(StatusCodes.Status403Forbidden);
            }

            Document = document;
            Type = type;
            if (document.IssuedAt is null || (write && document.Phase != DocumentPhase.Issued))
            {
                FlashError(T(document.IssuedAt is null ? "dispatch.Error.NotIssued" : "dispatch.Error.Cancelled"));
                return Redirect(DetailsHref);
            }

            return await show();
        }
        catch (BizException ex) when (Refusal(ex) is { } refused)
        {
            return refused;
        }
    }

    /// <summary>The head with the tabs of the document; null when its type is no record of its own.</summary>
    protected async Task<RecordHeadModel?> HeadAsync(string active, CancellationToken ct) => Type.RecordType is { } kind
        ? await RecordView.HeadAsync(Service<Kernel.Records.IRecordLinks>(), Service<Kernel.Records.IRecordContributions>(), new RecordRef(kind, Id), active, ct)
        : null;
}
