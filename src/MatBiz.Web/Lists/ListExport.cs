using System.Web;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Web.Lists;

/// <summary>
/// The action "Exportieren" of a list (K-21): the address of the CSV of the list's source with the search, filters and sort the list shows now
/// (<c>/transfer/export?type=&lt;source&gt;&amp;q=…&amp;status=…&amp;sort=…&amp;dir=…</c>), drawn in the row of the views above the toolbar
/// (<c>_BizViews</c>). A list page names the type of its source; the action is there only when the person may export it.
/// </summary>
public static class ListExport
{
    /// <summary>
    /// The address of the export of <paramref name="sourceType"/> with what <paramref name="request"/> selects (the request that counts, with a
    /// saved view applied); null when the person may not export the source (its module off, a right missing).
    /// </summary>
    public static async Task<string?> HrefAsync(ITransfers transfers, string sourceType, ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        ArgumentNullException.ThrowIfNull(request);
        return await transfers.SourceAsync(sourceType, ct) is null ? null : Href(sourceType, request);
    }

    /// <summary>The address of the export of <paramref name="sourceType"/> with the search, filters and sort of <paramref name="request"/>.</summary>
    public static string Href(string sourceType, ListRequest request)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceType);
        ArgumentNullException.ThrowIfNull(request);
        var pairs = new List<(string Key, string Value)> { ("type", sourceType) };
        pairs.AddRange(ListAddress.Query(request).Select(p => (p.Key, p.Value)));
        return "/transfer/export?" + string.Join("&", pairs.Select(p => $"{HttpUtility.UrlEncode(p.Key)}={HttpUtility.UrlEncode(p.Value)}"));
    }
}
