using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Ai;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Connections;

/// <summary>
/// The page "MatAi" (<c>/Settings/Connections/MatAi</c>, C-06): address, key and model of the language model behind the assistant, checking and ending the
/// connection. The key goes in and is never shown again; opening the page asks nobody outside.
/// </summary>
public sealed class MatAiModel(IBizHost host, AiConnectionService connection) : ConnectionPageModel(host)
{
    /// <summary>The address of the page.</summary>
    public const string Address = "/Settings/Connections/MatAi";

    [BindProperty]
    public string? Server { get; set; }

    [BindProperty]
    public string? Key { get; set; }

    [BindProperty]
    public string? AiModel { get; set; }

    [BindProperty]
    public long Revision { get; set; }

    public AiConnectionDto Status { get; private set; } = new(false, false, null, false, null, 0);

    public async Task OnGetAsync(CancellationToken ct)
    {
        Status = await connection.GetAsync(ct);
        (Server, AiModel, Revision) = (Status.Address, Status.Model, Status.Revision);
    }

    /// <summary>"Verbinden" and "Speichern": keeps it and asks once whether it works.</summary>
    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            await connection.SaveAsync(new AiConnectionInput(Server, Key, AiModel, Revision), ct);
        }
        catch (BizConflictException)
        {
            // what is stored now is on the page, with its revision, so that saving again works; the key has to be typed anew anyway
            ModelState.Clear();
            await OnGetAsync(ct);
            AddError(null, Text.T("connections.MatAi.Error.Changed"));
            return Page();
        }
        catch (BizException ex)
        {
            var field = ex.Field switch { AiSettings.Address => nameof(Server), AiSettings.Key => nameof(Key), AiSettings.Model => nameof(AiModel), _ => null };
            return await AgainAsync(field, Text.T(ex.TextKey, [.. ex.Args]), ct);
        }

        return await OnPostCheckAsync(ct);
    }

    /// <summary>"Prüfen": what went wrong is on the page afterwards.</summary>
    public async Task<IActionResult> OnPostCheckAsync(CancellationToken ct)
    {
        if (await connection.CheckAsync(ct) is null)
        {
            Flash(Text.T("connections.MatAi.CheckedOk"));
        }

        return Redirect(Address);
    }

    /// <summary>"Trennen", after the question.</summary>
    public async Task<IActionResult> OnPostDisconnectAsync(CancellationToken ct)
    {
        try
        {
            await connection.DisconnectAsync(ct);
        }
        catch (BizException ex)
        {
            return await AgainAsync(null, Text.T(ex.TextKey, [.. ex.Args]), ct);
        }

        Flash(Text.T("connections.MatAi.Disconnected"));
        return Redirect(Address);
    }

    private async Task<IActionResult> AgainAsync(string? field, string message, CancellationToken ct)
    {
        AddError(field, message);
        Status = await connection.GetAsync(ct);
        return Page();
    }
}
