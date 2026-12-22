using MatBiz.Contracts;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings;

/// <summary>A page of the company's administration (<c>/Settings/…</c>): it needs a company (else 404) and its right (else 403).</summary>
public abstract class SettingsPageModel(IBizHost host) : UiPageModel
{
    /// <summary>Who acts.</summary>
    protected IBizHost Host { get; } = host;

    /// <summary>A result instead of the page when the actor has no company (404) or not <paramref name="right"/> (403); null when all is well.</summary>
    protected IActionResult? Refuse(string right)
    {
        var actor = Host.Actor;
        if (actor.CompanyId is null)
        {
            return NotFound();
        }

        return actor.Has(right) ? null : StatusCode(StatusCodes.Status403Forbidden);
    }

    /// <summary>Shows what a rule said: at its field (<paramref name="prefix"/> before the field's name), or at the top of the form.</summary>
    protected void Show(BizException ex, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(ex);
        AddError(ex.Field is null ? null : prefix + ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
    }
}
