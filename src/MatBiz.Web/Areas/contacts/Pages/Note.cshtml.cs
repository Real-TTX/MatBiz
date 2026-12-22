using MatBiz.Contacts;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Contacts;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Contacts.Pages;

/// <summary>An entry of the history of a contact (<c>/contacts/Note?contact=</c>): a note, a call, a meeting or an e-mail with its text.</summary>
[RequireRight(ContactsModule.Write)]
public sealed class NoteModel(ContactService contacts, ContactNoteService notes) : UiPageModel
{
    /// <summary>The contact.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid Contact { get; set; }

    [BindProperty]
    public NoteKind Kind { get; set; } = NoteKind.Note;

    [BindProperty]
    public string? Text { get; set; }

    /// <summary>The name of the contact (the heading).</summary>
    public string ContactName { get; private set; } = string.Empty;

    public IReadOnlyList<Choice> Kinds { get; } = ContactView.NoteKinds();

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await contacts.GetAsync(Contact, ct) is not { } contact)
        {
            return NotFound();
        }

        ContactName = contact.Name;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await notes.AddAsync(Contact, new NoteInput { Kind = Kind, Text = Text }, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Kernel.Texts.Text.T(ex.TextKey, [.. ex.Args]));
            ContactName = (await contacts.GetAsync(Contact, ct))?.Name ?? string.Empty;
            return Page();
        }

        Flash(Kernel.Texts.Text.T("contacts.Note.Saved"));
        return Redirect($"/contacts/Details?id={Contact}&tab=history");
    }
}
