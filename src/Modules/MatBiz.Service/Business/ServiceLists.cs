using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Service.Data;
using MatBiz.Service.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Service.Business;

/// <summary>What the two lists of the module share.</summary>
internal static class ServiceFilters
{
    /// <summary>
    /// A filter by a record of another list: what the address names counts, also when nobody knows it. An option that is not offered would be ignored, and an order that is not found must
    /// never become all of them.
    /// </summary>
    public static FilterSpec<T> Any<T>(string name, string label, string? asked, Func<IQueryable<T>, Guid, IQueryable<T>> apply) =>
        new(name, label, asked is null ? [] : [new FilterOptionDto(asked, label)], (all, value) => apply(all, Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty));

    /// <summary>The definition with the names of what the address names.</summary>
    public static ListDefinitionDto Named(ListDefinitionDto definition, string language, params (string Filter, string Label, Guid? Id, string? Name)[] named) => definition with
    {
        Filters =
        [
            .. definition.Filters.Where(f => named.All(n => n.Filter != f.Name)),
            .. named.Select(n => new FilterDefinitionDto(n.Filter, Text.In(language, n.Label), n is { Id: { } id, Name: { } name } ? [new FilterOptionDto(id.ToString("D"), name)] : []) { AnyValue = true }),
        ],
    };
}

/// <summary>The list of service orders: its search, filters, sorts and columns.</summary>
public static class OrderList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "service.orders";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The value of <see cref="StatusFilter"/> for all there is something to do for.</summary>
    public const string Open = "open";

    /// <summary>The value of <see cref="StatusFilter"/> for open ones whose day has passed.</summary>
    public const string Late = "late";

    /// <summary>The value of <see cref="StatusFilter"/> for done ones with something on them that is on no invoice.</summary>
    public const string Unbilled = "unbilled";

    /// <summary>The filter of the kind (<c>kind</c>).</summary>
    public const string KindFilter = "kind";

    /// <summary>The filter by who does it (<c>technician</c>).</summary>
    public const string TechnicianFilter = "technician";

    /// <summary>The value of <see cref="TechnicianFilter"/> for the one who asks.</summary>
    public const string Mine = "me";

    /// <summary>The filter by customer (<c>contact</c>).</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The filter by installation (<c>asset</c>).</summary>
    public const string AssetFilter = "asset";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>What a request does.</summary>
    /// <param name="db">The context the items come from.</param>
    /// <param name="request">The request: a customer and an installation are values of their own.</param>
    /// <param name="persons">The people to choose from.</param>
    /// <param name="me">The one who asks; null for nobody.</param>
    /// <param name="today">Today in the company.</param>
    /// <param name="language">The language of the labels that are no keys.</param>
    internal static ListSpec<ServiceOrder> Spec(ServiceDbContext db, ListRequest? request, IReadOnlyList<(long Id, string Name)> persons, long? me, DateOnly today, string language)
    {
        var technician = request?.Filters.GetValueOrDefault(TechnicianFilter);
        List<FilterOptionDto> people = [new FilterOptionDto(Mine, Text.In(language, "service.Filter.Technician.me")), .. persons.Select(p => new FilterOptionDto(p.Id.ToString(CultureInfo.InvariantCulture), p.Name))];
        if (!string.IsNullOrEmpty(technician) && people.All(p => p.Value != technician))
        {
            people.Add(new FilterOptionDto(technician, Text.In(language, "service.Filter.Unknown")));
        }

        return new ListSpec<ServiceOrder>
        {
            Id = Id,
            Title = "service.Orders.Title",
            PageSize = PageSize,
            Search = (all, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return all.Where(o => EF.Functions.ILike(o.Title, pattern, SqlLike.Escape) || EF.Functions.ILike(o.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(o.ContactName!, pattern, SqlLike.Escape)
                    || EF.Functions.ILike(o.Asset!.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(o.Asset!.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(o.Asset!.SerialNumber!, pattern, SqlLike.Escape));
            },
            Filters =
            [
                new FilterSpec<ServiceOrder>(
                    StatusFilter,
                    "service.Filter.Status",
                    [
                        .. new[] { Open, Late, Unbilled }.Select(s => new FilterOptionDto(s, "service.Filter.Status." + s)),
                        .. Enum.GetValues<ServiceOrderStatus>().Select(s => new FilterOptionDto(s.ToString(), "service.Status." + s)),
                    ],
                    (all, value) => value switch
                    {
                        Open => ServiceScope.Open(all),
                        Late => ServiceScope.Open(all).Where(o => o.ScheduledDate < today),
                        Unbilled => all.Where(o => o.Status == ServiceOrderStatus.Done && db.ServiceOrderItem.Any(i => i.OrderId == o.Id)),
                        _ => Enum.TryParse<ServiceOrderStatus>(value, out var status) ? all.Where(o => o.Status == status) : all.Where(o => false),
                    }),
                new FilterSpec<ServiceOrder>(KindFilter, "service.Filter.Kind", [.. Enum.GetValues<ServiceOrderKind>().Select(k => new FilterOptionDto(k.ToString(), "service.Kind." + k))],
                    (all, value) => Enum.TryParse<ServiceOrderKind>(value, out var kind) ? all.Where(o => o.Kind == kind) : all.Where(o => false)),
                new FilterSpec<ServiceOrder>(TechnicianFilter, Text.In(language, "service.Filter.Technician"), people, (all, value) =>
                {
                    var person = value == Mine ? me : long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
                    return person is null ? all.Where(o => false) : all.Where(o => o.TechnicianId == person);
                }) { Literal = true },
                ServiceFilters.Any<ServiceOrder>(ContactFilter, "service.Filter.Contact", request?.Filters.GetValueOrDefault(ContactFilter), (all, id) => all.Where(o => o.ContactId == id)),
                ServiceFilters.Any<ServiceOrder>(AssetFilter, "service.Filter.Asset", request?.Filters.GetValueOrDefault(AssetFilter), (all, id) => all.Where(o => o.Asset!.AppId == id)),
            ],
            Sorts =
            [
                SortSpec<ServiceOrder>.By("number", "service.Sort.Number", o => o.Number),
                SortSpec<ServiceOrder>.By("title", "service.Sort.Title", o => o.Title),
                SortSpec<ServiceOrder>.By("contact", "service.Sort.Contact", o => o.ContactName),

                // what has no day comes last, whichever way
                new SortSpec<ServiceOrder>("date", "service.Sort.Date", (all, descending) => descending
                    ? all.OrderBy(o => o.ScheduledDate == null).ThenByDescending(o => o.ScheduledDate)
                    : all.OrderBy(o => o.ScheduledDate == null).ThenBy(o => o.ScheduledDate)),
                SortSpec<ServiceOrder>.By("priority", "service.Sort.Priority", o =>
                    o.Priority == ServicePriority.Urgent ? 3 : o.Priority == ServicePriority.High ? 2 : o.Priority == ServicePriority.Normal ? 1 : 0),
            ],
            DefaultSort = "number",
            DefaultDescending = true,
            Columns =
            [
                new ColumnSpec("title", "service.Column.Order", Fixed: true),
                new ColumnSpec("contact", "service.Column.Contact"),
                new ColumnSpec("asset", "service.Column.Asset"),
                new ColumnSpec("date", "service.Column.Date"),
                new ColumnSpec("technician", "service.Column.Technician"),
                new ColumnSpec("status", "service.Column.Status"),
                new ColumnSpec("amount", "service.Column.Amount", Numeric: true),
            ],
        };
    }
}

/// <summary>The list of installations: its search, filters, sorts and columns.</summary>
public static class AssetList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "service.assets";

    /// <summary>The filter of the maintenance (<c>maintenance</c>).</summary>
    public const string MaintenanceFilter = "maintenance";

    /// <summary>It is due.</summary>
    public const string Due = "due";

    /// <summary>It is due, and no order for it is open.</summary>
    public const string Unplanned = "unplanned";

    /// <summary>Its day has passed.</summary>
    public const string Overdue = "overdue";

    /// <summary>The filter of whether they are still looked after (<c>state</c>).</summary>
    public const string StateFilter = "state";

    /// <summary>They are.</summary>
    public const string Active = "active";

    /// <summary>They are not.</summary>
    public const string Inactive = "inactive";

    /// <summary>The filter by customer (<c>contact</c>).</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The installations whose maintenance is due until <paramref name="until"/>.</summary>
    internal static IQueryable<Asset> IsDue(IQueryable<Asset> assets, DateOnly until) => assets.Where(a => a.IsActive && a.NextMaintenance <= until);

    /// <summary>Those of <paramref name="assets"/> no maintenance is open for.</summary>
    internal static IQueryable<Asset> WithoutOpen(ServiceDbContext db, IQueryable<Asset> assets)
    {
        var open = ServiceScope.Open(db.ServiceOrder).Where(o => o.Kind == ServiceOrderKind.Maintenance);
        return assets.Where(a => !open.Any(o => o.AssetId == a.Id));
    }

    /// <summary>What a request does.</summary>
    /// <param name="db">The context the open maintenances come from.</param>
    /// <param name="request">The request: a customer is a value of its own.</param>
    /// <param name="today">Today in the company.</param>
    /// <param name="until">The last day a maintenance is due now.</param>
    internal static ListSpec<Asset> Spec(ServiceDbContext db, ListRequest? request, DateOnly today, DateOnly until) => new()
    {
        Id = Id,
        Title = "service.Assets.Title",
        PageSize = PageSize,
        Search = (all, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return all.Where(a => EF.Functions.ILike(a.Name, pattern, SqlLike.Escape) || EF.Functions.ILike(a.Number, pattern, SqlLike.Escape) || EF.Functions.ILike(a.SerialNumber!, pattern, SqlLike.Escape)
                || EF.Functions.ILike(a.ContactName!, pattern, SqlLike.Escape) || EF.Functions.ILike(a.Location!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Asset>(
                MaintenanceFilter,
                "service.Filter.Maintenance",
                [.. new[] { Due, Unplanned, Overdue }.Select(m => new FilterOptionDto(m, "service.Filter.Maintenance." + m))],
                (all, value) => value switch
                {
                    Due => IsDue(all, until),
                    Unplanned => WithoutOpen(db, IsDue(all, until)),
                    _ => IsDue(all, today.AddDays(-1)),
                }),
            new FilterSpec<Asset>(StateFilter, "service.Filter.State", [.. new[] { Active, Inactive }.Select(s => new FilterOptionDto(s, "service.Filter.State." + s))],
                (all, value) => all.Where(a => a.IsActive == (value == Active))),
            ServiceFilters.Any<Asset>(ContactFilter, "service.Filter.Contact", request?.Filters.GetValueOrDefault(ContactFilter), (all, id) => all.Where(a => a.ContactId == id)),
        ],
        Sorts =
        [
            SortSpec<Asset>.By("number", "service.Sort.Number", a => a.Number),
            SortSpec<Asset>.By("name", "service.Sort.Name", a => a.Name),
            SortSpec<Asset>.By("contact", "service.Sort.Contact", a => a.ContactName),
            new SortSpec<Asset>("next", "service.Sort.Next", (all, descending) => descending
                ? all.OrderBy(a => a.NextMaintenance == null).ThenByDescending(a => a.NextMaintenance)
                : all.OrderBy(a => a.NextMaintenance == null).ThenBy(a => a.NextMaintenance)),
        ],
        DefaultSort = "next",
        Columns =
        [
            new ColumnSpec("name", "service.Column.Asset", Fixed: true),
            new ColumnSpec("contact", "service.Column.Contact"),
            new ColumnSpec("location", "service.Column.Location"),
            new ColumnSpec("serial", "service.Column.Serial", Visible: false),
            new ColumnSpec("interval", "service.Column.Interval"),
            new ColumnSpec("next", "service.Column.Next"),
        ],
    };
}
