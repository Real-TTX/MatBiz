namespace MatBiz.Contracts.Lists;

/// <summary>One page of a list.</summary>
/// <typeparam name="T">The DTO of a row.</typeparam>
/// <param name="Items">The rows of this page.</param>
/// <param name="Total">All rows the list has without a filter.</param>
/// <param name="Matching">The rows that match the filter (equal to <paramref name="Total"/> without one).</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">The rows of a page.</param>
public sealed record PageResult<T>(IReadOnlyList<T> Items, int Total, int Matching, int Page, int PageSize)
{
    /// <summary>The pages of the matching rows (at least 1).</summary>
    public int Pages => PageSize <= 0 ? 1 : Math.Max(1, (Matching + PageSize - 1) / PageSize);
}
