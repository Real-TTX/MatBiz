using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Editions;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Web.Pages.Shared;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Settings.Companies;

/// <summary>
/// A company of the installation (<c>/Settings/Companies/Edit</c>), only for an administrator: create one (without id), change its name,
/// short name and address, take it out of use and back. A new company gets the industry chosen here (K-22: its modules, "own choice" all
/// core modules); when that is not applied in full, the page "Module" says what is missing. The industry of an existing company changes on
/// <c>/Settings/Modules</c>. The rest of its master data is edited under <c>/Company</c> while working in it.
/// </summary>
public sealed class EditModel(IBizHost host, CompanyService companies, CompanyCreationService creation, TillPractice till) : UiPageModel
{
    /// <summary>Where a new company goes whose industry was not applied in full.</summary>
    public const string ModulesPath = "/Settings/Modules";

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public string? Name { get; set; }

    [BindProperty]
    public string? Slug { get; set; }

    [BindProperty]
    public string? Street { get; set; }

    [BindProperty]
    public string? PostalCode { get; set; }

    [BindProperty]
    public string? City { get; set; }

    [BindProperty]
    public string? Country { get; set; }

    [BindProperty]
    public long? Revision { get; set; }

    /// <summary>The industry of a new company; empty for "own choice".</summary>
    [BindProperty]
    public string? Edition { get; set; }

    /// <summary>The name the company had when the form was shown (the heading).</summary>
    [BindProperty]
    public string? Shown { get; set; }

    /// <summary>Whether the company is in use (shown, not posted).</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>The industries to choose from (only for a new company).</summary>
    public IReadOnlyList<EditionChoiceDto> Choices { get; private set; } = [];

    /// <summary>The choice as the partial <c>_EditionChoice</c> draws it.</summary>
    public EditionChoiceView EditionChoice => new(Choices, Edition) { Practice = till.EditionsIn(Country) };

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!host.Actor.IsAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (Id is not { } id)
        {
            Country = CompanyDefaults.Country;
            Choices = await creation.ChoicesAsync(ct);
            return Page();
        }

        if (await companies.GetAsync(id, ct) is not { } company)
        {
            return NotFound();
        }

        (Name, Slug, Street, PostalCode, City, Country, Revision, Shown, IsActive) =
            (company.Name, company.Slug, company.Street, company.PostalCode, company.City, company.Country, company.Revision, company.Name, company.IsActive);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (!host.Actor.IsAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        try
        {
            if (Id is { } id)
            {
                var company = await companies.GetAsync(id, ct);
                if (company is null)
                {
                    return NotFound();
                }

                IsActive = company.IsActive;
                var input = company.ToInput() with { Name = Name, Slug = Slug, Street = Street, PostalCode = PostalCode, City = City, Country = Country };
                var saved = await companies.SaveAsync(id, input, Revision, ct);
                if (saved.Currency != company.Currency)
                {
                    // the new country brought its currency (X-04): say so, prices of items carry no currency
                    Flash(Text.T("company.SavedCurrency", saved.Currency));
                    return Redirect("/Settings/Companies");
                }
            }
            else
            {
                var created = await creation.CreateAsync(
                    new CompanyInput { Name = Name, Slug = Slug, Street = Street, PostalCode = PostalCode, City = City, Country = Country }, Edition, ct);
                if (!created.Edition.Succeeded)
                {
                    // the company stays: working in it now, the page "Module" shows the half state and applies again
                    FlashError(Text.T("editions.Choice.Problems", string.Join(" ", created.Edition.Problems.Select(p => p.Message))));
                    MatBiz.Web.Pages.Company.CompanySwitchPageModel.Remember(Response, created.CompanyId, Request.IsHttps);
                    return Redirect(ModulesPath);
                }
            }
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            if (Id is null)
            {
                Choices = await creation.ChoicesAsync(ct);
            }

            return Page();
        }

        Flash(Text.T(Id is null ? "company.Created" : "company.Saved"));
        return Redirect("/Settings/Companies");
    }

    /// <summary>Takes the company out of use.</summary>
    public Task<IActionResult> OnPostDeactivateAsync(CancellationToken ct) => SetActiveAsync(false, "company.Deactivated", ct);

    /// <summary>Takes the company back into use.</summary>
    public Task<IActionResult> OnPostActivateAsync(CancellationToken ct) => SetActiveAsync(true, "company.Activated", ct);

    private async Task<IActionResult> SetActiveAsync(bool active, string done, CancellationToken ct)
    {
        if (!host.Actor.IsAdmin)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        if (Id is not { } id)
        {
            return NotFound();
        }

        try
        {
            await companies.SetActiveAsync(id, active, ct);
        }
        catch (BizException ex)
        {
            AddError(ex.Field, Text.T(ex.TextKey, [.. ex.Args]));
            return Page();
        }

        Flash(Text.T(done));
        return Redirect("/Settings/Companies/Edit?id=" + id);
    }
}
