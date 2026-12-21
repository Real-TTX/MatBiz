namespace MatBiz.Contracts.Lists;

/// <summary>Which page of a list: the page (from 1) and how many rows a page has.</summary>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record PageQuery(int Page = 1, int PageSize = PageQuery.DefaultPageSize)
{
    /// <summary>The rows of a page when nobody says otherwise.</summary>
    public const int DefaultPageSize = 50;

    /// <summary>The most rows a page may have.</summary>
    public const int MaxPageSize = 500;

    /// <summary>The same query within the limits: page at least 1, page size between 1 and <see cref="MaxPageSize"/>.</summary>
    public PageQuery Normalized() => new(Math.Max(1, Page), Math.Clamp(PageSize, 1, MaxPageSize));

    /// <summary>The rows before this page (of the normalized query).</summary>
    public int Skip
    {
        get
        {
            var q = Normalized();
            return (q.Page - 1) * q.PageSize;
        }
    }
}
