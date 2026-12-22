using MatBiz.Contracts;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Settings;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings;

/// <summary>
/// The base of the pages that change the settings of one module (<c>/Settings/General</c> for the kernel, <c>/Settings/Module?id=…</c>): the
/// level from <c>?level=company|global</c> (the company's by default, when the actor may change it), the form of <see cref="SettingsService"/>,
/// and saving what was posted. Without the right 403; an unknown module, one without settings or one that is off 404.
/// </summary>
public abstract class SettingsFormPageModel(SettingsService settings) : UiPageModel
{
    /// <summary><c>company</c> or <c>global</c>.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Level { get; set; }

    /// <summary>The revision the form showed.</summary>
    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>What the partial <c>_SettingsForm</c> draws.</summary>
    public SettingsFormView View { get; private set; } = null!;

    /// <summary>The module whose settings the page changes.</summary>
    protected abstract string ModuleId { get; }

    /// <summary>The page without the level (<c>/Settings/General</c>).</summary>
    protected abstract string PageUrl { get; }

    /// <summary>The service of the settings.</summary>
    protected SettingsService Settings => settings;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        try
        {
            return await LoadAsync(null, ct) ?? Page();
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            if (await LoadAsync(null, ct) is { } refused)
            {
                return refused;
            }

            // a field that is hidden by its condition is disabled and posts nothing: it stays as it is
            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            var clear = new List<string>();
            foreach (var d in View.Form.Definitions)
            {
                if (Request.Form.TryGetValue(SettingsFormView.FieldPrefix + d.Key, out var posted))
                {
                    values[d.Key] = posted.ToString();
                }

                if (d.Type == SettingType.Secret && Request.Form[SettingsFormView.ClearPrefix + d.Key].Any(v => v == "true"))
                {
                    clear.Add(d.Key);
                }
            }

            SettingsSaveResult result;
            try
            {
                result = await settings.SaveAsync(ModuleId, View.Form.Level, new SettingsInput(values, clear, Revision), ct);
            }
            catch (BizConflictException ex)
            {
                AddError(null, Text.T(ex.TextKey));
                return Page();
            }

            if (!result.Saved)
            {
                foreach (var (key, error) in result.Errors)
                {
                    AddError(SettingsFormView.FieldPrefix + key, Text.T(error.TextKey, [.. error.Args]));
                }

                View = new SettingsFormView(View.Form, View.Url, View.Levels, values);
                return Page();
            }

            Flash(Text.T("settings.Saved"));
            return Redirect(View.UrlOf(View.Form.Level));
        }
        catch (BizException ex)
        {
            return Refused(ex);
        }
    }

    /// <summary>Loads the form of the level; a result instead when the actor may change no level of the module.</summary>
    private async Task<IActionResult?> LoadAsync(IReadOnlyDictionary<string, string?>? posted, CancellationToken ct)
    {
        var definitions = (await settings.DefinitionsAsync(ModuleId, ct)).Where(Shows).ToList();
        if (definitions.Count == 0)
        {
            return NotFound();
        }

        var levels = new List<SettingScope>();
        if (settings.MayChange(SettingScope.Company) && definitions.Any(d => d.Scope == SettingScope.Company))
        {
            levels.Add(SettingScope.Company);
        }

        if (settings.MayChange(SettingScope.Global))
        {
            levels.Add(SettingScope.Global);
        }

        if (levels.Count == 0)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var level = SettingsService.ParseLevel(Level) is { } asked && levels.Contains(asked) ? asked : levels[0];
        if (Level is { Length: > 0 } && SettingsService.ParseLevel(Level) is { } wanted && !levels.Contains(wanted))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        View = new SettingsFormView(Only(await settings.FormAsync(ModuleId, level, ct)), PageUrl, levels, posted);
        Level = SettingsFormView.LevelName(level);
        return null;
    }

    /// <summary>Whether the page draws <paramref name="definition"/>: all by default; a setting with a page of its own (the mail, K-20) is left out.</summary>
    protected virtual bool Shows(SettingDefinition definition) => true;

    private SettingsFormDto Only(SettingsFormDto form) => form with
    {
        Definitions = [.. form.Definitions.Where(Shows)],
        Values = [.. form.Values.Where(v => form.Definitions.FirstOrDefault(d => d.Key == v.Key) is not { } d || Shows(d))],
        Installation = [.. form.Installation.Where(v => form.Definitions.FirstOrDefault(d => d.Key == v.Key) is not { } d || Shows(d))],
    };

    private IActionResult Refused(BizException ex) =>
        ex.Code == "forbidden" ? StatusCode(StatusCodes.Status403Forbidden) : NotFound();
}
