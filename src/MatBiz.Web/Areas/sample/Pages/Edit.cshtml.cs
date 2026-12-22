using MatBiz.Contracts;
using MatBiz.Contracts.Audit;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Sample;
using MatBiz.Sample.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Sample.Pages;

/// <summary>A note of the sample module: new (without id), change, delete. The page asks the service and shows what the rules say.</summary>
[RequireRight(SampleModule.NotesRead)]
public sealed class EditModel(SampleService notes, AuditTrail audit, IRecordContributions contributions) : UiPageModel
{
    /// <summary>The key of the note's own tab.</summary>
    public const string NoteTab = "sample.note";

    /// <summary>The actions other modules offer on the note (K-13); none for a new one.</summary>
    public IReadOnlyList<RecordActionDto> Actions { get; private set; } = [];

    /// <summary>The tab bar of the note: its own page and the tabs of other modules (K-13); null for a new one.</summary>
    public RecordTabsModel? Tabs { get; private set; }

    /// <summary>The history of the note (the tab "Verlauf" of K-14); null for a new one.</summary>
    public PageResult<AuditEntryDto>? History { get; private set; }

    /// <summary>The note; null for a new one.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    [BindProperty]
    public string? Body { get; set; }

    /// <summary>The revision the form shows: saved with it, a newer one in the meantime is a conflict.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The title the note had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return Page();
        }

        if (await notes.GetAsync(id, ct) is not { } note)
        {
            return NotFound();
        }

        (Title, Body, Revision, Shown) = (note.Title, note.Body, note.Revision, note.Title);
        var record = new RecordRef(SampleService.RecordType, id);
        History = await audit.HistoryAsync(record, ct: ct);
        Actions = await contributions.ActionsAsync(record, ct);
        Tabs = await RecordView.TabsAsync(contributions, record, [new RecordTabDto(NoteTab, Text.T("sample.Tab.Note"), "file-text", "/sample/Edit?id=" + id)], NoteTab, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await notes.SaveAsync(new SampleNoteInput(Id, Title ?? string.Empty, Body), Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        Flash(Text.T(Id is null ? "sample.Created" : "sample.Saved"));
        return Redirect("/sample");
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await notes.DeleteAsync(id, Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        Flash(Text.T("sample.Deleted"));
        return Redirect("/sample");
    }
}
