using MatBiz.Contracts.Settings;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatBiz.Web.Settings;

/// <summary>Which entries of the page "Settings" have a page in this app (a page of a package that is not merged yet does not show).</summary>
public static class SettingsPages
{
    /// <summary><paramref name="groups"/> without the entries whose page is not among the Razor Pages of <paramref name="endpoints"/>; empty groups left out.</summary>
    public static IReadOnlyList<SettingsGroupDto> Existing(IReadOnlyList<SettingsGroupDto> groups, EndpointDataSource endpoints)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(endpoints);
        var pages = endpoints.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<PageActionDescriptor>() is not null)
            .Select(e => "/" + (e.RoutePattern.RawText ?? string.Empty).Trim('/'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return [.. groups
            .Select(g => g with { Entries = [.. g.Entries.Where(e => pages.Contains(PathOf(e.Href)))] })
            .Where(g => g.Entries.Count > 0)];
    }

    private static string PathOf(string href)
    {
        var query = href.IndexOfAny(['?', '#']);
        var path = query < 0 ? href : href[..query];
        return "/" + path.Trim('/');
    }
}
