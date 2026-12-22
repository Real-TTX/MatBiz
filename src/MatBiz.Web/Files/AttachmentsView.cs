using MatBiz.Contracts.Files;
using MatBiz.Contracts.Records;
using MatBiz.Kernel.Files;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Web.Files;

/// <summary>
/// What the partial <c>_Attachments</c> draws: the attachments of one record, whether the actor may add and remove, where a form goes back to,
/// and the limits of an upload. A module's detail page makes it with <see cref="LoadAsync"/> (after it checked that the actor may read the
/// record) and draws <c>&lt;partial name="_Attachments" model="Model.Attachments" /&gt;</c> in its tab „Anhänge“.
/// </summary>
/// <param name="Record">The record.</param>
/// <param name="Items">Its attachments in their order.</param>
/// <param name="CanWrite">Whether the actor may add and remove.</param>
/// <param name="ReturnUrl">The local address the forms come back to (the detail page with its tab).</param>
/// <param name="Accept">The <c>accept</c> of the file field (<c>.pdf,.docx,…</c>).</param>
/// <param name="MaxSizeMb">The limit in MB.</param>
public sealed record AttachmentsView(
    RecordRef Record,
    IReadOnlyList<AttachmentDto> Items,
    bool CanWrite,
    string ReturnUrl,
    string Accept,
    int MaxSizeMb)
{
    /// <summary>The attachments of <paramref name="record"/> and the actor's rights on them.</summary>
    /// <exception cref="Contracts.BizException"><c>no_company</c>, <c>forbidden</c> (the actor may not read the record's attachments).</exception>
    public static async Task<AttachmentsView> LoadAsync(IAttachments attachments, KernelFileOptions options, RecordRef record, string returnUrl, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(attachments);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(record);
        var items = await attachments.ListAsync(record, ct);
        var rights = await attachments.RightsAsync(record, ct);
        return new AttachmentsView(record, items, rights.CanWrite, returnUrl, options.Accept, options.MaxSizeMbClamped);
    }

    /// <summary>The address of the download of a file.</summary>
    public static string DownloadUrl(FileDto file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return "/Files/" + file.Id.ToString("D");
    }
}
