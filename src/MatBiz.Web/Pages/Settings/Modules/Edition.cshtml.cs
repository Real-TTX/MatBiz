using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Pos.Business;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Modules;

/// <summary>
/// The preview of an industry (<c>/Settings/Modules/Edition?id=…</c>, K-06; without <c>id</c> "own choice"): what applying would do, section
/// by section, with "Anwenden" and "Zurück" under it. Applying needs <see cref="KernelRights.ModulesManage"/> and leads back to the page
/// "Module"; what could not be done stays on this page as a list.
/// </summary>
public sealed class EditionModel(IBizHost host, EditionService editions, SaleService sales) : SettingsPageModel(host)
{
    [BindProperty(SupportsGet = true)]
    public string? Id { get; set; }

    public EditionPreviewDto? Preview { get; private set; }

    /// <summary>Whether the industry brings the till and it is only for practice in the country of the company (E-10: nobody signs its receipts yet).</summary>
    public bool TillIsPractice { get; private set; }

    /// <summary>What applying could not do (after a post).</summary>
    public IReadOnlyList<EditionProblemDto> Problems { get; private set; } = [];

    /// <summary>Whether the actor may apply.</summary>
    public bool CanManage => Host.Actor.Has(KernelRights.ModulesManage);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Host.Actor.CompanyId is null)
        {
            return NotFound();
        }

        return await LoadAsync(ct) ? Page() : NotFound();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (Refuse(KernelRights.ModulesManage) is { } refused)
        {
            return refused;
        }

        EditionResultDto result;
        try
        {
            result = await editions.ApplyAsync(Id, ct);
        }
        catch (BizException ex) when (ex.Code == "edition_unknown")
        {
            return NotFound();
        }

        if (result.Succeeded)
        {
            Flash(Text.T("modules.Edition.Applied", Name(result)));
            return RedirectToPage("/Settings/Modules");
        }

        Problems = result.Problems;
        await LoadAsync(ct);
        return Page();
    }

    /// <summary>The words of a kind of change in the preview.</summary>
    public static string KindText(EditionChangeKind kind) => Text.T("editions.Kind." + kind);

    /// <summary>The tone of the pill of a kind of change.</summary>
    public static string KindTone(EditionChangeKind kind) => kind switch
    {
        EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set => "mat-pill--accent",
        EditionChangeKind.Unavailable => "mat-pill--warn",
        _ => "mat-pill--plain",
    };

    private static string Name(EditionResultDto result) => Text.T(result.Id.Length == 0 ? "editions.Own.Name" : EditionFile.NameKeyOf(result.Id));

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        try
        {
            Preview = await editions.PreviewAsync(Id, ct);
            TillIsPractice = Preview.Sections.Any(s => s.Section == EditionRules.Modules && s.Changes.Any(c => c.Key == ModuleIds.Pos && c.Kind != EditionChangeKind.Unused))
                && await sales.IsPracticeAsync(ct);
            return true;
        }
        catch (BizException ex) when (ex.Code == "edition_unknown")
        {
            return false;
        }
    }
}
