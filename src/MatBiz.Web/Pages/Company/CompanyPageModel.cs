using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Hosting;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company;

/// <summary>
/// The base of the pages of the company's master data (<c>/Company…</c>): they need a company and <see cref="KernelRights.CompanyManage"/>
/// (without a company 404, without the right 403) and show the company of the one who acts.
/// The guard (K-04) checks the right before the page runs; the page checks it once more for a host without the guard.
/// </summary>
[RequireRight(KernelRights.CompanyManage)]
public abstract class CompanyPageModel(IBizHost host, ICompanyReader reader) : UiPageModel
{
    /// <summary>The company of the actor, read for this request.</summary>
    public CompanyDto Company { get; private set; } = null!;

    /// <summary>Loads <see cref="Company"/>; a result instead when the actor has no company (404) or not the right (403).</summary>
    protected async Task<IActionResult?> LoadAsync(CancellationToken ct)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null)
        {
            return NotFound();
        }

        if (!actor.Has(KernelRights.CompanyManage))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        Company = await reader.CurrentAsync(ct);
        return null;
    }

    /// <summary>Shows what a rule said: at its field, or at the top of the form.</summary>
    protected void Show(BizException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
    }
}
