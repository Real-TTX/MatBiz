using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Rights;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Pages.Company.ApiKeys;

/// <summary>
/// A new key of another program (<c>/Company/ApiKeys/Create</c>): name, an optional last day and its rights (only those the actor has). After
/// saving the page shows the key itself, once.
/// </summary>
[RequireRight(KernelRights.ApiKeysManage)]
public sealed class CreateModel(IBizHost host, ApiKeyService keys, IRightCatalog catalog) : AccessPageModel(host)
{
    [BindProperty]
    public string? Name { get; set; }

    /// <summary>The last day the key works (<c>yyyy-MM-dd</c>, in the actor's time zone); empty for no end.</summary>
    [BindProperty]
    public string? Expires { get; set; }

    /// <summary>The rights the actor may give, by module.</summary>
    public IReadOnlyList<RightGroupDto> Groups { get; private set; } = [];

    /// <summary>The rights that are checked.</summary>
    public IReadOnlySet<string> Checked { get; private set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>The key just created (shown once); null before.</summary>
    public ApiKeyCreatedDto? Created { get; private set; }

    public IActionResult OnGet()
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        Load();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (NeedsCompany() is { } refused)
        {
            return refused;
        }

        var rights = Posted("Right");
        DateTime? expires = null;
        if (!string.IsNullOrWhiteSpace(Expires))
        {
            if (!DateOnly.TryParseExact(Expires.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            {
                AddError(nameof(Expires), Kernel.Texts.Text.T("rights.Error.Date"));
                Checked = rights.ToHashSet(StringComparer.Ordinal);
                Load();
                return Page();
            }

            // the key works through the whole last day in the actor's time zone
            var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Actor.TimeZone, out var found) ? found : TimeZoneInfo.Utc;
            var end = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            expires = TimeZoneInfo.ConvertTimeToUtc(end, zone);
        }

        try
        {
            Created = await keys.CreateAsync(new ApiKeyInput(Name, rights, expires), ct);
        }
        catch (BizException ex)
        {
            Show(ex);
            Checked = rights.ToHashSet(StringComparer.Ordinal);
        }

        Load();
        return Page();
    }

    private void Load()
    {
        var actor = Actor;
        Groups = [.. catalog.For(actor.CompanyId)
            .Select(g => g with { Rights = [.. g.Rights.Where(r => actor.Has(r.Key))] })
            .Where(g => g.Rights.Count > 0)];
    }
}
