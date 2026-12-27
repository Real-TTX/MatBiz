using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Tax;
using MatBiz.Tax.Business;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Tax.Pages;

/// <summary>What the company adds to a section of its procedure documentation (<c>/tax/ProcedureText?section=control</c>).</summary>
[RequireRight(TaxModule.Manage)]
public sealed class ProcedureTextModel(ProcedureService procedure, IBizHost host) : TaxPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public string Section { get; set; } = string.Empty;

    [BindProperty]
    public string? Text { get; set; }

    [BindProperty]
    public long Revision { get; set; }

    /// <summary>The section.</summary>
    public ProcedureSectionDto Now { get; private set; } = null!;

    public Task<IActionResult> OnGetAsync(CancellationToken ct) => RunAsync(async () =>
    {
        if (!await LoadAsync(ct))
        {
            return NotFound();
        }

        Text = Now.OwnText;
        Revision = Now.Revision;
        return Page();
    });

    public Task<IActionResult> OnPostAsync(CancellationToken ct) => RunAsync(
        async () =>
        {
            await procedure.SaveTextAsync(Section, new ProcedureTextInput(Text, Revision), ct);
            Flash(Kernel.Texts.Text.T("tax.Flash.ProcedureText"));
            return Redirect(TaxView.ProcedurePage + "#procedure-" + Section);
        },
        async () => await LoadAsync(ct) ? Page() : NotFound());

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        Now = (await procedure.OutlineAsync(ct)).FirstOrDefault(s => s.Key == Section)!;
        return Now is not null;
    }
}
