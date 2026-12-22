using MatBiz.Contracts;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Mail.Templates;

/// <summary>
/// One template in one language (<c>/Settings/Mail/Templates/Edit?key=…&amp;language=de</c>): a tab per language, subject and text, the
/// placeholders, a preview with sample values ("Vorschau zeigen" renders what is in the form without saving) and "Auf Standard zurücksetzen".
/// </summary>
[RequireRight(KernelRights.MailManage)]
public sealed class EditModel(IBizHost host, IMailTemplates templates) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Key { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Language { get; set; }

    [BindProperty]
    public string? Subject { get; set; }

    [BindProperty]
    public string? Body { get; set; }

    [BindProperty]
    public long Revision { get; set; }

    /// <summary>The template as it holds now.</summary>
    public MailTemplateTextDto Template { get; private set; } = null!;

    /// <summary>The subject of the preview.</summary>
    public string PreviewSubject => MailText.Render(Subject ?? string.Empty, Examples);

    /// <summary>The text of the preview.</summary>
    public string PreviewBody => MailText.Render(Body ?? string.Empty, Examples);

    /// <summary>The placeholders in the form that the template does not know.</summary>
    public IReadOnlyList<string> Unknown => MailText.Unknown((Subject ?? string.Empty) + "\n" + (Body ?? string.Empty), Template.Placeholders.Select(p => p.Name));

    /// <summary>The address of the tab of <paramref name="language"/>.</summary>
    public string UrlOf(string language) => $"/Settings/Mail/Templates/Edit?key={Uri.EscapeDataString(Template.Key)}&language={language}";

    private Dictionary<string, string> Examples => Template.Placeholders.ToDictionary(p => p.Name, p => p.Example, StringComparer.OrdinalIgnoreCase);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        Show(Template);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            Template = await templates.SaveAsync(Template.Key, Template.Language, Subject ?? string.Empty, Body ?? string.Empty, Revision, ct);
        }
        catch (BizConflictException ex)
        {
            AddError(null, Text.T(ex.TextKey));
            return Page();
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        Flash(Text.T("mail.Edit.Saved"));
        return Redirect(UrlOf(Template.Language));
    }

    /// <summary>Shows the preview of what is in the form, without saving.</summary>
    public async Task<IActionResult> OnPostPreviewAsync(CancellationToken ct) => await LoadAsync(ct) ?? Page();

    public async Task<IActionResult> OnPostResetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        Template = await templates.ResetAsync(Template.Key, Template.Language, ct);
        Flash(Text.T("mail.Edit.WasReset"));
        return Redirect(UrlOf(Template.Language));
    }

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (MailPages.Refuse(this, host, KernelRights.MailManage) is { } refused)
        {
            return refused;
        }

        if (string.IsNullOrEmpty(Key) || !BizLanguages.IsSupported(Language))
        {
            return NotFound();
        }

        if (await templates.GetAsync(Key, Language!, ct) is not { } template)
        {
            return NotFound();
        }

        Template = template;
        Language = template.Language;
        return null;
    }

    private void Show(MailTemplateTextDto template)
    {
        Subject = template.Subject;
        Body = template.Body;
        Revision = template.Revision;
    }
}
