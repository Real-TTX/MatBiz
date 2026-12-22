using System.Linq.Expressions;
using MatBiz.Contracts.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Lists;

/// <summary>
/// Runs a list request in the database (port of generation 2's <c>ListBuilder.RunAsync</c>, without the request of the page and without the
/// toolbar): count, search, the filters the list offers, count again, sort, the page, the DTOs. Called only inside a module's
/// <c>Business/</c>, on the module's own query; what leaves is a <see cref="PageResult{T}"/>.
/// </summary>
public static class ListRunner
{
    /// <summary>
    /// <paramref name="all"/> narrowed by the search and the filters of <paramref name="request"/>, sorted (an unknown sort is the default
    /// one; the id breaks ties) and cut to its page (a page behind the end becomes the last one; at most <see cref="ListRequest.MaxPageSize"/>
    /// rows), each row made a DTO with <paramref name="select"/> in the database.
    /// </summary>
    /// <returns>The rows with <c>Total</c> (all of <paramref name="all"/>) and <c>Matching</c> (after search and filters).</returns>
    public static async Task<PageResult<TDto>> RunAsync<T, TDto>(
        IQueryable<T> all,
        ListRequest request,
        ListSpec<T> spec,
        Expression<Func<T, TDto>> select,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(select);

        var total = await all.CountAsync(ct);
        var (query, narrowed) = Narrow(all, request, spec);
        var matching = narrowed ? await query.CountAsync(ct) : total;
        query = Sort(query, request, spec);

        var pageSize = Math.Clamp(request.PageSize ?? spec.PageSize, 1, ListRequest.MaxPageSize);
        var pages = Math.Max(1, (matching + pageSize - 1) / pageSize);
        var page = Math.Clamp(request.Page, 1, pages);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).Select(select).ToListAsync(ct);
        return new PageResult<TDto>(items, total, matching, page, pageSize);
    }

    /// <summary>
    /// Every row of <paramref name="all"/> the request selects, without pages (an export, K-21): the search and the filters of
    /// <paramref name="request"/>, its sort (the id breaks ties), each row made a DTO with <paramref name="select"/> in the database and read one by
    /// one. Page and page size of the request do not count.
    /// </summary>
    public static IAsyncEnumerable<TDto> AllAsync<T, TDto>(
        IQueryable<T> all,
        ListRequest request,
        ListSpec<T> spec,
        Expression<Func<T, TDto>> select)
    {
        ArgumentNullException.ThrowIfNull(all);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(select);
        return Sort(Narrow(all, request, spec).Query, request, spec).Select(select).AsAsyncEnumerable();
    }

    /// <summary>The search and the filters of <paramref name="request"/> that <paramref name="spec"/> offers; whether any applied.</summary>
    private static (IQueryable<T> Query, bool Narrowed) Narrow<T>(IQueryable<T> all, ListRequest request, ListSpec<T> spec)
    {
        var query = all;
        var narrowed = false;
        var search = request.Search?.Trim();
        if (!string.IsNullOrEmpty(search) && spec.Search is not null)
        {
            query = spec.Search(query, search);
            narrowed = true;
        }

        foreach (var filter in spec.Filters)
        {
            if (request.Filters.TryGetValue(filter.Name, out var value) && filter.Offers(value))
            {
                query = filter.Apply(query, value);
                narrowed = true;
            }
        }

        return (query, narrowed);
    }

    /// <summary>The sort of <paramref name="request"/> (an unknown one is the default one), the id as the last key.</summary>
    private static IQueryable<T> Sort<T>(IQueryable<T> query, ListRequest request, ListSpec<T> spec)
    {
        var sort = spec.Sorts.FirstOrDefault(s => s.Name == request.Sort) ?? spec.Sorts.FirstOrDefault(s => s.Name == spec.DefaultSort);
        var descending = request.Descending ?? (sort?.Name == spec.DefaultSort && spec.DefaultDescending);
        return ThenById(sort?.Order(query, descending), query, descending);
    }

    /// <summary>The id as the last key of the order (when the row has one), so equal keys keep their place from page to page.</summary>
    private static IQueryable<T> ThenById<T>(IOrderedQueryable<T>? ordered, IQueryable<T> query, bool descending)
    {
        var id = typeof(T).GetProperty("Id");
        if (id is null || id.PropertyType != typeof(long))
        {
            return (IQueryable<T>?)ordered ?? query;
        }

        var row = Expression.Parameter(typeof(T), "row");
        var key = Expression.Lambda<Func<T, long>>(Expression.Property(row, id), row);
        if (ordered is null)
        {
            return descending ? query.OrderByDescending(key) : query.OrderBy(key);
        }

        return descending ? ordered.ThenByDescending(key) : ordered.ThenBy(key);
    }
}
