using MatBiz.Modules.Accounting.Data;
using MatBiz.Modules.Accounting.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace MatBiz.Modules.Accounting.Pages;

/// <summary>An entry: shown with its lines (and reversed with one click), or a new one by hand with up to six lines.</summary>
[RequirePermission(AccountingModule.Permissions.Read)]
public sealed class EntryModel(AccountingService accounting, IPlatformContext platform, IRecordLinks links) : PageModelBase
{
    public sealed class LineModel
    {
        public string? Account { get; set; }

        public decimal? Debit { get; set; }

        public decimal? Credit { get; set; }
    }

    [BindProperty(SupportsGet = true)]
    public long? Id { get; set; }

    [BindProperty]
    public DateOnly? Date { get; set; }

    [BindProperty]
    public string? Text { get; set; }

    [BindProperty]
    public List<LineModel> Lines { get; set; } = [];

    public JournalEntry? Entry { get; private set; }

    public List<SelectListItem> Accounts { get; private set; } = [];

    public string? Error { get; private set; }

    public bool CanBook => platform.Has(AccountingModule.Permissions.Book);

    public string? ReferenceHref => Entry is null ? null : links.Href(Entry.ReferenceType, Entry.ReferenceId);

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is { } id)
        {
            Entry = await accounting.FindAsync(id, HttpContext.RequestAborted);
            if (Entry is null)
            {
                return NotFound();
            }
        }
        else if (!CanBook)
        {
            return Forbid();
        }

        await PrepareAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var lines = Lines.Where(l => !string.IsNullOrWhiteSpace(l.Account)).Select(l => new PostingLine(l.Account!, l.Debit ?? 0, l.Credit ?? 0)).ToList();
        var (entry, error) = await accounting.PostAsync(new Posting(Date ?? accounting.Today, Text ?? "", lines), ct: HttpContext.RequestAborted);
        if (entry is null)
        {
            Error = error;
            await PrepareAsync();
            return Page();
        }

        Flash($"Buchung Nr. {entry.Number} ist gebucht.");
        return Redirect($"/accounting/Entry?id={entry.Id}");
    }

    public async Task<IActionResult> OnPostReverseAsync()
    {
        if (!CanBook)
        {
            return Forbid();
        }

        var (reversal, error) = await accounting.ReverseAsync(Id ?? 0, HttpContext.RequestAborted);
        if (reversal is null)
        {
            Flash(error!);
            return Redirect($"/accounting/Entry?id={Id}");
        }

        Flash($"Storniert mit Buchung Nr. {reversal.Number}.");
        return Redirect($"/accounting/Entry?id={reversal.Id}");
    }

    private async Task PrepareAsync()
    {
        ViewData["ActiveHref"] = "/accounting";
        var title = Entry is null ? "Buchung erfassen" : $"Buchung Nr. {Entry.Number}";
        Head(title, Entry?.Text, ("Finanzen", null), ("Journal", "/accounting"), (title, null));
        Accounts = [.. (await accounting.AccountsAsync(HttpContext.RequestAborted)).Select(a => new SelectListItem($"{a.Number} · {a.Name}", a.Number))];
        while (Lines.Count < 6)
        {
            Lines.Add(new LineModel());
        }
    }
}
