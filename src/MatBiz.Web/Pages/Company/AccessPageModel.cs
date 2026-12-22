using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The base of the pages of access in a company (K-04: persons, roles, rights, keys): they need a company (404 without); the right each one needs is
/// its <c>[RequireRight]</c>, checked by the guard before the page runs, and once more by the services.
/// </summary>
public abstract class AccessPageModel(IBizHost host) : UiPageModel
{
    /// <summary>Who acts.</summary>
    protected BizActor Actor => host.Actor;

    /// <summary>404 when the actor works in no company; null when it does.</summary>
    protected IActionResult? NeedsCompany() => host.Actor.CompanyId is null ? NotFound() : null;

    /// <summary>Shows what a rule said: at its field, or at the top of the form.</summary>
    protected void Show(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
    }

    /// <summary>The label of a level of a default role.</summary>
    public static string LevelName(Contracts.Modules.RightLevel level) => Text.T("rights.Level." + level);

    /// <summary>The checks of a form posted as <c>&lt;name&gt;=&lt;value&gt;</c>, each once.</summary>
    protected IReadOnlyList<string> Posted(string name) =>
        [.. Request.HasFormContentType ? Request.Form[name].OfType<string>().Where(v => v.Length > 0).Distinct(StringComparer.Ordinal) : []];
}
