using MatBiz.Contracts;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Filing;
using MatBiz.Documents;
using MatBiz.Documents.Business;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Fields;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Documents.Pages;

/// <summary>
/// Changes what describes a document (<c>/documents/Edit?id=</c>): title, kind, tags, description, custom fields; deletes it with all its
/// versions after a question (with <see cref="DocumentsModule.Delete"/>). New files go in as versions on the page of the document.
/// </summary>
[RequireRight(DocumentsModule.Write)]
public sealed class EditModel(DocumentService documents, ICustomFields fields, IBizHost host) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public string? Title { get; set; }

    [BindProperty]
    public string? Kind { get; set; }

    /// <summary>The tags, separated by commas.</summary>
    [BindProperty]
    public string? Tags { get; set; }

    [BindProperty]
    public string? Description { get; set; }

    /// <summary>The revision the form shows: saved with it, a newer one in the meantime is a conflict.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The title the document had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>The kinds of the company (and the document's own, if it is switched off).</summary>
    public IReadOnlyList<Choice> Kinds { get; private set; } = [];

    /// <summary>The custom fields of the document.</summary>
    public CustomFieldFormDto Custom { get; private set; } = new(DocumentsModule.DocumentType, []);

    /// <summary>Whether the one who acts may delete the document.</summary>
    public bool CanDelete => host.Actor.Has(DocumentsModule.Delete);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await documents.GetAsync(Id, ct) is not { } document)
        {
            return NotFound();
        }

        (Title, Kind, Tags, Description, Revision, Shown) = (document.Title, document.Kind, string.Join(", ", document.Tags), document.Description, document.Revision, document.Title);
        await LoadAsync(document, null, null, ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var custom = CustomFieldForm.Read(Request.Form);
        var input = new FiledDocumentInput { Title = Title, Kind = Kind, Tags = Api.Documents.DocumentsApi.SplitTags(Tags), Description = Description };
        try
        {
            await documents.SaveAsync(Id, input, Revision, custom, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (DocumentFieldsException ex)
        {
            CustomFieldForm.AddErrors(ModelState, ex.Errors, (key, args) => Text.T(key, args));
            return await ShowAgainAsync(custom, ex.Errors, ct);
        }
        catch (BizException ex) when (ex.Code is not ("forbidden" or "no_company"))
        {
            AddError(ex is BizConflictException ? null : ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(custom, null, ct);
        }

        Flash(Text.T("documents.Saved"));
        return Redirect(DocumentPaths.Details(Id));
    }

    public async Task<IActionResult> OnPostDeleteAsync(CancellationToken ct)
    {
        try
        {
            await documents.DeleteAsync(Id, Revision, ct);
        }
        catch (BizException ex) when (ex.Code == "not_found")
        {
            return NotFound();
        }
        catch (BizException ex) when (ex.Code == "forbidden")
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            AddError(null, Text.T(ex.TextKey, [.. ex.Args]));
            return await ShowAgainAsync(CustomFieldForm.Read(Request.Form), null, ct);
        }

        Flash(Text.T("documents.Deleted"));
        return Redirect("/documents");
    }

    private async Task<IActionResult> ShowAgainAsync(IReadOnlyDictionary<string, string[]> posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        if (await documents.GetAsync(Id, ct) is not { } document)
        {
            return NotFound();
        }

        await LoadAsync(document, posted, errors, ct);
        return Page();
    }

    private async Task LoadAsync(FiledDocumentDto document, IReadOnlyDictionary<string, string[]>? posted, IReadOnlyDictionary<string, CustomFieldError>? errors, CancellationToken ct)
    {
        var kinds = (await documents.KindsAsync(ct)).Select(k => new Choice(k.Key, k.Label)).ToList();
        if (kinds.All(k => k.Value != document.Kind))
        {
            kinds.Add(new Choice(document.Kind, document.KindLabel));
        }

        Kinds = kinds;
        Custom = await fields.FormAsync(DocumentsModule.DocumentType, document.CustomFields?.GetRawText(), posted, errors, ct);
    }
}
