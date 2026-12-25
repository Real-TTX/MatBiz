using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Lists;
using MatBiz.Production.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Production.Business;

/// <summary>The list of orders: its search, filters, sorts and columns. The fixed views of the page are values of <see cref="StatusFilter"/>.</summary>
public static class ProductionLists
{
    /// <summary>The id of the list (saved views, export).</summary>
    public const string Orders = "production.orders";

    /// <summary>The filter of the state.</summary>
    public const string StatusFilter = "status";

    /// <summary>The filter by article (its id).</summary>
    public const string ItemFilter = "item";

    /// <summary>Planned or started.</summary>
    public const string Open = "open";

    /// <summary>Nobody began it.</summary>
    public const string Planned = "planned";

    /// <summary>Somebody works on it.</summary>
    public const string Started = "started";

    /// <summary>Open, and its day is over.</summary>
    public const string Overdue = "overdue";

    /// <summary>Done.</summary>
    public const string Completed = "completed";

    /// <summary>Given up.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Open, Planned, Started, Overdue, Completed, Cancelled];

    internal static ListSpec<ProductionOrder> Spec(DateOnly today, string? item) => new()
    {
        Id = Orders,
        Title = "production.Title",
        PageSize = 25,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(o => EF.Functions.ILike(o.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(o.ItemNumber, pattern, SqlLike.Escape)
                                  || EF.Functions.ILike(o.ItemName, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<ProductionOrder>(StatusFilter, "production.Filter.Status", [.. Statuses.Select(s => new FilterOptionDto(s, "production.Filter.Status." + s))], (all, status) => status switch
            {
                Open => all.Where(o => o.Status == ProductionStatus.Planned || o.Status == ProductionStatus.Started),
                Planned => all.Where(o => o.Status == ProductionStatus.Planned),
                Started => all.Where(o => o.Status == ProductionStatus.Started),
                Overdue => all.Where(o => (o.Status == ProductionStatus.Planned || o.Status == ProductionStatus.Started) && o.DueDate != null && o.DueDate < today),
                Completed => all.Where(o => o.Status == ProductionStatus.Completed),
                Cancelled => all.Where(o => o.Status == ProductionStatus.Cancelled),
                _ => all,
            }),
            new FilterSpec<ProductionOrder>(ItemFilter, "production.Filter.Item", item is null ? [] : [new FilterOptionDto(item, "production.Filter.Item")], (all, value) =>
            {
                var id = Guid.TryParse(value, out var known) ? known : Guid.Empty;
                return all.Where(o => o.ItemId == id);
            }),
        ],
        Sorts =
        [
            // what has no day comes last, whichever way
            new SortSpec<ProductionOrder>("due", "production.Sort.Due", (all, descending) => descending
                ? all.OrderBy(o => o.DueDate == null).ThenByDescending(o => o.DueDate)
                : all.OrderBy(o => o.DueDate == null).ThenBy(o => o.DueDate)),
            SortSpec<ProductionOrder>.By("number", "production.Sort.Number", o => o.Number),
            SortSpec<ProductionOrder>.By("item", "production.Sort.Item", o => o.ItemName),
            SortSpec<ProductionOrder>.By("created", "production.Sort.Created", o => o.CreateDate),
        ],
        DefaultSort = "created",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("number", "production.Column.Number", Fixed: true),
            new ColumnSpec("item", "production.Column.Item"),
            new ColumnSpec("quantity", "production.Column.Quantity", Numeric: true),
            new ColumnSpec("made", "production.Column.Made", Numeric: true),
            new ColumnSpec("due", "production.Column.Due"),
            new ColumnSpec("state", "production.Column.State"),
            new ColumnSpec("start", "production.Column.Start", Visible: false),
            new ColumnSpec("completed", "production.Column.Completed", Visible: false),
        ],
    };
}
