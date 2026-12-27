using MatBiz.Contracts;
using MatBiz.Contracts.Numbers;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

using MatBiz.Contracts.Rights;
using MatBiz.Web.Hosting;

namespace MatBiz.Web.Pages.Settings.Numbers;

/// <summary>
/// One number range of the company (<c>/Settings/Numbers/Edit?key=…</c>): its pattern with an example for today that follows the typing
/// (<c>?handler=Example</c>, read by <c>numbers.js</c>), "go on at" and the way back to the default pattern. A pattern that counts in another
/// period says so when it is saved and the page stays open for "go on at". Without a company 404, without the right 403.
/// </summary>
[RequireRight(KernelRights.NumbersManage)]
public sealed class EditModel(IBizHost host, NumberRangeService numbers) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Key { get; set; }

    [BindProperty]
    public string? Pattern { get; set; }

    [BindProperty]
    public long? Next { get; set; }

    /// <summary>The jump the person agreed to: another one is asked about again.</summary>
    [BindProperty]
    public long? SkipTo { get; set; }

    /// <summary>Whether the person has to agree before numbers are left out for good.</summary>
    public bool AsksToSkip { get; private set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The range as it is stored (heading, default pattern, the counter now).</summary>
    public NumberRangeDto Range { get; private set; } = null!;

    /// <summary>What the pattern of the form gives today.</summary>
    public NumberExampleDto Example { get; private set; } = new(null, null, false);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        (Pattern, Revision) = (Range.Pattern, Range.Revision);
        Example = new NumberExampleDto(Range.Next, null, false);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        NumberRangeDto saved;
        bool newPeriod;
        try
        {
            newPeriod = Next is null && (await numbers.ExampleAsync(Range.Key, Pattern, null, ct)).NewPeriod;
            saved = await numbers.SaveAsync(Range.Key, new NumberRangeInput(Pattern ?? string.Empty, Next, SkipTo), Revision, ct);
        }
        catch (BizException ex)
        {
            AsksToSkip = ex.Code == "numbers_gap";
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            Example = await numbers.ExampleAsync(Range.Key, Pattern, Next, ct);
            return Page();
        }

        if (newPeriod)
        {
            // the counter of the new period starts at 1: stay here, so "go on at" is one step away
            Flash(Text.T("numbers.SavedNewPeriod", saved.Next));
            return Redirect(EditUrl(saved.Key));
        }

        Flash(Text.T("numbers.Saved", saved.Next));
        return Redirect("/Settings/Numbers");
    }

    /// <summary>The range counts with its default pattern again.</summary>
    public async Task<IActionResult> OnPostResetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        try
        {
            await numbers.ResetPatternAsync(Range.Key, Revision, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            Example = await numbers.ExampleAsync(Range.Key, Pattern, Next, ct);
            return Page();
        }

        Flash(Text.T("numbers.ResetDone"));
        return Redirect(EditUrl(Range.Key));
    }

    /// <summary>The example of a pattern while it is typed, as JSON (<see cref="NumberExampleDto"/>).</summary>
    public async Task<IActionResult> OnGetExampleAsync(string? pattern, long? next, CancellationToken ct)
    {
        if (await LoadAsync(ct) is { } refused)
        {
            return refused;
        }

        return new JsonResult(await numbers.ExampleAsync(Range.Key, pattern, next, ct));
    }

    /// <summary>The address of the page of <paramref name="key"/>.</summary>
    public static string EditUrl(string key) => "/Settings/Numbers/Edit?key=" + Uri.EscapeDataString(key);

    private async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        if (NumbersPage.Refuse(this, host) is { } refused)
        {
            return refused;
        }

        if (Key is null || await numbers.GetAsync(Key, ct) is not { } range)
        {
            return NotFound();
        }

        Range = range;
        return null;
    }
}
