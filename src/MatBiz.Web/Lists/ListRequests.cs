using MatBiz.Contracts.Lists;

namespace MatBiz.Web.Lists;

/// <summary>
/// Reading a list request from the address of a page or an API call (K-12): <c>q</c>, <c>sort</c>, <c>dir</c>, <c>page</c>, <c>view</c>,
/// <c>cols</c> and one name per filter of the list (the rule is <see cref="ListAddress.Read"/>); a value the list does not offer is dropped.
/// </summary>
public static class ListRequests
{
    /// <summary>
    /// The request in the query string of <paramref name="request"/> for the list <paramref name="definition"/>. <paramref name="pageSize"/>:
    /// the API also reads <c>pageSize</c> (at most 200); a page always has the list's own size.
    /// </summary>
    public static ListRequest Read(HttpRequest request, ListDefinitionDto definition, bool pageSize = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(definition);
        var values = request.Query.ToDictionary(p => p.Key, p => (string?)p.Value.ToString(), StringComparer.Ordinal);
        return ListAddress.Read(values, definition, pageSize);
    }
}
