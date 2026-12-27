using MatBiz.Contracts;
using MatBiz.Contracts.Archive;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Archive;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The page "MatPaper" (<c>/Settings/Connections/MatPaper</c>, C-07): address and key, what is filed there and what is fetched, checking and ending the connection. It
/// belongs to the company, so the right <see cref="KernelRights.ConnectionsManage"/> is enough. The key goes in and is never shown again; opening the page asks nobody.
/// </summary>
[RequireRight(KernelRights.ConnectionsManage)]
public sealed class MatPaperModel(IBizHost host, PaperConnectionService connection, IModules modules) : SettingsPageModel(host)
{
    [BindProperty]
    public string? Server { get; set; }

    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public bool FileInvoices { get; set; }

    [BindProperty]
    public string? DocumentType { get; set; }

    [BindProperty]
    public string? Tag { get; set; }

    [BindProperty]
    public string? StorageLocation { get; set; }

    [BindProperty]
    public bool Common { get; set; }

    [BindProperty]
    public string? PullTag { get; set; }

    [BindProperty]
    public string? PullType { get; set; }

    [BindProperty]
    public int PullHours { get; set; }

    [BindProperty]
    public long Revision { get; set; }

    public PaperConnectionDto Status { get; private set; } = new(false, null, false, 0);

    /// <summary>Whether MatPaper answered and the module "Dokumente" is still on: then the page says that it may go.</summary>
    public bool CanReplaceDocuments => Status is { Connected: true, LastCheck: { MessageKey: null } } && modules.IsOn(ModuleIds.Documents, Host.Actor.CompanyId);

    /// <summary>Whether the person may see the lists of the files and the receipts.</summary>
    public bool CanRead => Host.Actor.Has(KernelRights.ArchiveRead);

    /// <summary>Whether the person may file earlier invoices.</summary>
    public bool CanBackfill => Status.IsFiling && Host.Actor.Has(KernelRights.ArchiveManage);

    /// <summary>The storage locations of MatPaper, the default first; one that is gone keeps its number.</summary>
    public IReadOnlyList<Choice> Locations =>
    [
        new(string.Empty, Text.T("archive.StorageLocation.Default")),
        .. Status.Locations.Select(l => new Choice(l.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), l.Name)),
        .. Status.StorageLocation is { } chosen && Status.Locations.All(l => l.Id != chosen) ? new[] { new Choice(chosen.ToString(System.Globalization.CultureInfo.InvariantCulture), Text.T("archive.StorageLocation.Number", chosen)) } : [],
    ];

    /// <summary>How often receipts are fetched.</summary>
    public IReadOnlyList<Choice> Rhythms =>
    [
        new("0", Text.T("archive.PullHours.Never")),
        .. new[] { 1, 4, 12, 24, 168 }.Append(PullHours).Where(h => h > 0).Distinct().Order()
            .Select(h => new Choice(h.ToString(System.Globalization.CultureInfo.InvariantCulture), h == 1 ? Text.T("archive.PullHours.One") : h == 24 ? Text.T("archive.PullHours.Day") : h == 168 ? Text.T("archive.PullHours.Week") : Text.T("archive.PullHours.Hours", h))),
    ];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        Status = await connection.StatusAsync(ct);
        (Server, Revision) = (Status.Address, Status.Revision);
        FillChoices();
        return Page();
    }

    /// <summary>"Verbinden" and "Speichern": keeps it, and asks MatPaper once whether it works.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        Status = await connection.StatusAsync(ct);
        if (!Status.Connected)
        {
            // the first form asks only for address and key; the choices are what they were
            FillChoices();
        }

        try
        {
            await connection.SaveAsync(
                new PaperConnectionInput(Server, Key, Revision)
                {
                    Files = FileInvoices,
                    Type = DocumentType,
                    Tag = Tag,
                    StorageLocation = long.TryParse(StorageLocation, out var location) ? location : null,
                    Common = Common,
                    PullTag = PullTag,
                    PullType = PullType,
                    PullHours = PullHours,
                },
                ct);
        }
        catch (BizConflictException)
        {
            // what is stored now is on the page, with its revision, so that saving again works
            ModelState.Clear();
            await OnGetAsync(ct);
            AddError(null, Text.T("archive.Error.Changed"));
            return Page();
        }
        catch (BizException ex)
        {
            AddError(FieldOf(ex.Field), Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        return await CheckAsync(ct);
    }

    /// <summary>"Prüfen": what went wrong is on the page afterwards.</summary>
    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct) => Refuse(KernelRights.ConnectionsManage) ?? await CheckAsync(ct);

    /// <summary>"Trennen", after the question.</summary>
    public async Task<IActionResult> OnPostDisconnectAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ConnectionsManage) is { } refused)
        {
            return refused;
        }

        await connection.DisconnectAsync(ct);
        Flash(Text.T("archive.Disconnected"));
        return Redirect(PaperConnectionService.Page);
    }

    private async Task<IActionResult> CheckAsync(CancellationToken ct)
    {
        if (await connection.CheckAsync(ct) is null)
        {
            Flash(Text.T("archive.CheckedOk"));
        }

        return Redirect(PaperConnectionService.Page);
    }

    private void FillChoices()
    {
        (FileInvoices, DocumentType, Tag, Common) = (Status.Files, Status.Type, Status.Tag, Status.Common);
        StorageLocation = Status.StorageLocation?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (PullTag, PullType, PullHours) = (Status.PullTag, Status.PullType, Status.PullHours);
    }

    private static string? FieldOf(string? setting) => setting switch
    {
        PaperSettings.Address => nameof(Server),
        PaperSettings.Key => nameof(Key),
        PaperSettings.Type => nameof(DocumentType),
        PaperSettings.Tag => nameof(Tag),
        PaperSettings.StorageLocation => nameof(StorageLocation),
        PaperSettings.PullTag => nameof(PullTag),
        PaperSettings.PullType => nameof(PullType),
        PaperSettings.PullHours => nameof(PullHours),
        _ => null,
    };
}
