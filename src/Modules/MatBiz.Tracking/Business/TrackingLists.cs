using System.Globalization;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tracking;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>A batch in the list.</summary>
internal sealed class BatchListRow
{
    /// <summary>The last key of every order.</summary>
    public long Id { get; init; }

    public required Batch Batch { get; init; }

    /// <summary>What is there over every location.</summary>
    public decimal OnHand { get; init; }

    /// <summary>The days of warning of its item; null for the setting.</summary>
    public int? WarnDays { get; init; }
}

/// <summary>The lists of batches and serial numbers: their search, filters, sorts and columns.</summary>
public static class TrackingLists
{
    /// <summary>The id of the list of batches (saved views).</summary>
    public const string BatchList = "tracking.batches";

    /// <summary>The id of the list of serial numbers.</summary>
    public const string SerialList = "tracking.serials";

    /// <summary>The filter of the state (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>The filter by item.</summary>
    public const string ItemFilter = "item";

    /// <summary>There is something of the batch.</summary>
    public const string Stocked = "stocked";

    /// <summary>Its best before date comes soon or is over, and there is something of it.</summary>
    public const string ExpiringState = "expiring";

    /// <summary>It is blocked.</summary>
    public const string Blocked = "blocked";

    /// <summary>Nothing of it is there.</summary>
    public const string Empty = "empty";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The most items a search finds by name.</summary>
    private const int MaxItems = 100;

    /// <summary>The values of <see cref="StateFilter"/> of the batches.</summary>
    public static IReadOnlyList<string> BatchStates { get; } = [Stocked, ExpiringState, Blocked, Empty];

    /// <summary>The items whose number or name a search finds.</summary>
    internal static async Task<IReadOnlyList<Guid>> ItemsOfAsync(TrackingScope scope, string? search, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(search) ? [] : [.. (await scope.Items.SearchAsync(search, MaxItems, ct: ct)).Select(i => i.AppId)];

    /// <summary>The batches whose date is over or comes within the days (<paramref name="days"/>, else those of the item, else <paramref name="setting"/>).</summary>
    internal static IQueryable<BatchListRow> Expiring(IQueryable<BatchListRow> rows, DateOnly today, int setting, int? days)
    {
        var fixedDays = Math.Clamp(days ?? 0, 0, TrackingSetupService.MaxWarnDays);
        return days is null
            ? rows.Where(r => r.Batch.BestBefore != null && r.Batch.BestBefore <= today.AddDays(r.WarnDays ?? setting))
            : rows.Where(r => r.Batch.BestBefore != null && r.Batch.BestBefore <= today.AddDays(fixedDays));
    }

    internal static ListSpec<BatchListRow> Batches(IReadOnlyList<Guid> items, DateOnly today, int warnDays, ListRequest? request = null) => new()
    {
        Id = BatchList,
        Title = "tracking.Batches.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(r => EF.Functions.ILike(r.Batch.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(r.Batch.SupplierBatch!, pattern, SqlLike.Escape) || items.Contains(r.Batch.ItemAppId));
        },
        Filters =
        [
            new FilterSpec<BatchListRow>(StateFilter, "tracking.Filter.State", [.. BatchStates.Select(s => new FilterOptionDto(s, "tracking.Batches.State." + s))], (all, state) => state switch
            {
                Stocked => all.Where(r => r.OnHand > 0m),
                ExpiringState => Expiring(all.Where(r => r.OnHand > 0m), today, warnDays, null),
                Blocked => all.Where(r => r.Batch.IsBlocked),
                Empty => all.Where(r => r.OnHand == 0m),
                _ => all,
            }),
            new FilterSpec<BatchListRow>(ItemFilter, "tracking.Filter.Item", Named(request), (all, value) => IdOf(value) is var id ? all.Where(r => r.Batch.ItemAppId == id) : all),
        ],
        Sorts =
        [
            // what is gone comes last and what has no date before it, whichever way: nobody looks for a date of what is not there
            new SortSpec<BatchListRow>("bestBefore", "tracking.Sort.BestBefore", (all, descending) => descending
                ? all.OrderBy(r => r.OnHand == 0m).ThenBy(r => r.Batch.BestBefore == null).ThenByDescending(r => r.Batch.BestBefore)
                : all.OrderBy(r => r.OnHand == 0m).ThenBy(r => r.Batch.BestBefore == null).ThenBy(r => r.Batch.BestBefore)),
            SortSpec<BatchListRow>.By("number", "tracking.Sort.Number", r => r.Batch.Number),
            SortSpec<BatchListRow>.By("quantity", "tracking.Sort.Quantity", r => r.OnHand),
            SortSpec<BatchListRow>.By("created", "tracking.Sort.Created", r => r.Batch.Id),
        ],
        DefaultSort = "bestBefore",
        Columns =
        [
            new ColumnSpec("number", "tracking.Column.Batch", Fixed: true),
            new ColumnSpec("item", "tracking.Column.Item"),
            new ColumnSpec("bestBefore", "tracking.Column.BestBefore"),
            new ColumnSpec("quantity", "tracking.Column.OnHand", Numeric: true),
            new ColumnSpec("state", "tracking.Column.State"),
        ],
    };

    internal static ListSpec<Serial> Serials(IReadOnlyList<Guid> items, ListRequest? request = null) => new()
    {
        Id = SerialList,
        Title = "tracking.Serials.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(s => EF.Functions.ILike(s.Number, pattern, SqlLike.Escape) || items.Contains(s.ItemAppId));
        },
        Filters =
        [
            new FilterSpec<Serial>(
                StateFilter, "tracking.Filter.State", [.. Enum.GetNames<SerialStatus>().Select(s => new FilterOptionDto(s, "tracking.SerialStatus." + s))],
                (all, state) => Enum.TryParse<SerialStatus>(state, out var status) ? all.Where(s => s.Status == status) : all),
            new FilterSpec<Serial>(ItemFilter, "tracking.Filter.Item", Named(request), (all, value) => IdOf(value) is var id ? all.Where(s => s.ItemAppId == id) : all),
        ],
        Sorts =
        [
            SortSpec<Serial>.By("created", "tracking.Sort.Created", s => s.Id),
            SortSpec<Serial>.By("number", "tracking.Sort.Number", s => s.Number),
        ],
        DefaultSort = "created",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("number", "tracking.Column.Serial", Fixed: true),
            new ColumnSpec("item", "tracking.Column.Item"),
            new ColumnSpec("location", "tracking.Column.Location"),
            new ColumnSpec("state", "tracking.Column.State"),
        ],
    };

    /// <summary>The definition with the item the filter names, so that a page shows its name.</summary>
    internal static ListDefinitionDto WithItem(ListDefinitionDto definition, ItemRef? item, string? language) => definition with
    {
        Filters =
        [
            .. definition.Filters.Where(f => f.Name != ItemFilter),
            new FilterDefinitionDto(ItemFilter, Text.In(BizLanguages.Normalize(language), "tracking.Filter.Item"), item is null ? [] : [new FilterOptionDto(item.AppId.ToString("D"), item.Name)]) { AnyValue = true },
        ],
    };

    /// <summary>The filter by item takes the one the request names, whichever it is.</summary>
    private static IReadOnlyList<FilterOptionDto> Named(ListRequest? request) =>
        request?.Filters.GetValueOrDefault(ItemFilter) is { Length: > 0 } item ? [new FilterOptionDto(item, "tracking.Filter.Item")] : [];

    private static Guid IdOf(string value) => Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty;
}
