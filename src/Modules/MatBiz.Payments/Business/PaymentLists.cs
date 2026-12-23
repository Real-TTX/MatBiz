using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Payments.Business;

/// <summary>The list of open items: its search, filters, sorts and columns. The fixed views of the page are values of <see cref="StatusFilter"/>.</summary>
public static class OpenItemList
{
    /// <summary>The id of the list (saved views, CSV).</summary>
    public const string Id = "payments.openItems";

    /// <summary>The filter of the state (<c>status</c>); without it everything open is shown.</summary>
    public const string StatusFilter = "status";

    /// <summary>Something is open and the due day is over.</summary>
    public const string Overdue = "overdue";

    /// <summary>The company owes the contact.</summary>
    public const string Credit = "credit";

    /// <summary>Dunning is blocked for the item or its contact.</summary>
    public const string Blocked = "blocked";

    /// <summary>Nothing is open any more.</summary>
    public const string Settled = "settled";

    /// <summary>The sort by the due day.</summary>
    public const string DueSort = "due";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Overdue, Credit, Blocked, Settled];

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact) => ContactFilter.With(Spec(true, null, default, null).Describe(language), language, contact);

    /// <summary>What a request does to the items on <paramref name="today"/>.</summary>
    /// <param name="names">Whether the search looks at the names of contacts.</param>
    /// <param name="contact">The contact the request names.</param>
    /// <param name="today">Today.</param>
    /// <param name="blocks">The blocks that hold today.</param>
    internal static ListSpec<OpenItem> Spec(bool names, string? contact, DateOnly today, IQueryable<DunningBlock>? blocks) => new()
    {
        Id = Id,
        Title = "payments.OpenItems.Title",
        PageSize = PageSize,
        Search = (items, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return names
                ? items.Where(i => EF.Functions.ILike(i.DocumentNumber!, pattern, SqlLike.Escape) || EF.Functions.ILike(i.ContactName!, pattern, SqlLike.Escape) || EF.Functions.ILike(i.ContactNumber!, pattern, SqlLike.Escape))
                : items.Where(i => EF.Functions.ILike(i.DocumentNumber!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<OpenItem>(StatusFilter, "payments.OpenItems.Filter.Status", [.. Statuses.Select(s => new FilterOptionDto(s, "payments.OpenItems.Status." + s))], (items, status) => status switch
            {
                Overdue => items.Where(i => i.Open > 0m && i.DueDate < today),
                Credit => items.Where(i => i.Open < 0m),
                Blocked when blocks is not null => items.Where(i => blocks.Any(b => b.OpenItemId == i.Id || (b.ContactAppId != null && b.ContactAppId == i.ContactAppId))),
                _ => items,
            }),
            ContactFilter.Spec<OpenItem>(contact, id => i => i.ContactAppId == id),
        ],
        Sorts =
        [
            SortSpec<OpenItem>.By(DueSort, "payments.OpenItems.Sort.Due", i => i.DueDate ?? i.DocumentDate),
            SortSpec<OpenItem>.By("date", "payments.OpenItems.Sort.Date", i => i.DocumentDate),
            SortSpec<OpenItem>.By("number", "payments.OpenItems.Sort.Number", i => i.DocumentNumber),
            SortSpec<OpenItem>.By("contact", "payments.OpenItems.Sort.Contact", i => names ? i.ContactName : null),
            SortSpec<OpenItem>.By("open", "payments.OpenItems.Sort.Open", i => i.Open),
        ],
        DefaultSort = DueSort,
        Columns =
        [
            new ColumnSpec("number", "payments.Column.Document", Fixed: true),
            new ColumnSpec("contact", "payments.Column.Contact"),
            new ColumnSpec("date", "payments.Column.Date", Visible: false),
            new ColumnSpec("due", "payments.Column.Due"),
            new ColumnSpec("amount", "payments.Column.Amount", Numeric: true),
            new ColumnSpec("open", "payments.Column.Open", Numeric: true),
            new ColumnSpec("state", "payments.Column.State"),
        ],
    };
}

/// <summary>The list of bookings: what came in and went out, offsets, write-offs and reversals.</summary>
public static class PaymentList
{
    /// <summary>The id of the list (saved views).</summary>
    public const string Id = "payments.payments";

    /// <summary>The filter of the kind (<c>kind</c>).</summary>
    public const string KindFilter = "kind";

    /// <summary>The filter for payments with something left (<c>rest</c>).</summary>
    public const string RestFilter = "rest";

    /// <summary>The value of <see cref="RestFilter"/>.</summary>
    public const string Unallocated = "unallocated";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The name of the filter by contact.</summary>
    public const string ContactFilter = DocumentLists.ContactFilter;

    /// <summary>The kinds a person knows, as the filter offers them.</summary>
    public static IReadOnlyList<PaymentKind> Kinds { get; } = [PaymentKind.Receipt, PaymentKind.Refund, PaymentKind.Allocation, PaymentKind.Offset, PaymentKind.WriteOff, PaymentKind.Fee];

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact) => Business.ContactFilter.With(Spec(true, null).Describe(language), language, contact);

    /// <summary>What a request does to the bookings.</summary>
    /// <param name="names">Whether the search looks at the names of contacts.</param>
    /// <param name="contact">The contact the request names.</param>
    internal static ListSpec<Payment> Spec(bool names, string? contact) => new()
    {
        Id = Id,
        Title = "payments.Payments.Title",
        PageSize = PageSize,
        Search = (payments, text) =>
        {
            var pattern = SqlLike.Contains(text);
            return names
                ? payments.Where(p => EF.Functions.ILike(p.Reference!, pattern, SqlLike.Escape) || EF.Functions.ILike(p.ContactName!, pattern, SqlLike.Escape))
                : payments.Where(p => EF.Functions.ILike(p.Reference!, pattern, SqlLike.Escape));
        },
        Filters =
        [
            new FilterSpec<Payment>(KindFilter, "payments.Payments.Filter.Kind", [.. Kinds.Select(k => new FilterOptionDto(k.ToString(), "payments.Kind." + k))], (payments, value) =>
                Enum.TryParse<PaymentKind>(value, out var kind) ? payments.Where(p => p.Kind == kind) : payments),
            new FilterSpec<Payment>(RestFilter, "payments.Payments.Filter.Rest", [new FilterOptionDto(Unallocated, "payments.Payments.Rest.Unallocated")], (payments, _) => payments.Where(p => p.Unallocated != 0m)),
            Business.ContactFilter.Spec<Payment>(contact, id => p => p.ContactAppId == id),
        ],
        Sorts =
        [
            SortSpec<Payment>.By("date", "payments.Payments.Sort.Date", p => p.PaymentDate),
            SortSpec<Payment>.By("amount", "payments.Payments.Sort.Amount", p => p.Amount),
            SortSpec<Payment>.By("contact", "payments.Payments.Sort.Contact", p => names ? p.ContactName : null),
        ],
        DefaultSort = "date",
        DefaultDescending = true,
        Columns =
        [
            new ColumnSpec("date", "payments.Column.Date", Fixed: true),
            new ColumnSpec("kind", "payments.Column.Kind"),
            new ColumnSpec("contact", "payments.Column.Contact"),
            new ColumnSpec("documents", "payments.Column.Documents"),
            new ColumnSpec("reference", "payments.Column.Reference"),
            new ColumnSpec("method", "payments.Column.Method", Visible: false),
            new ColumnSpec("amount", "payments.Column.Amount", Numeric: true),
            new ColumnSpec("rest", "payments.Column.Rest", Visible: false, Numeric: true),
        ],
    };
}

/// <summary>The filter by contact of the lists of the module: any id, so that a saved view keeps it; only the one the page names is offered.</summary>
internal static class ContactFilter
{
    public const string Name = DocumentLists.ContactFilter;

    /// <summary>The filter for the contact <paramref name="contact"/> of a request; one that is no id finds nothing.</summary>
    public static FilterSpec<T> Spec<T>(string? contact, Func<Guid, System.Linq.Expressions.Expression<Func<T, bool>>> of) =>
        new(Name, "payments.Filter.Contact", contact is null ? [] : [new FilterOptionDto(contact, "payments.Filter.Contact")], (rows, value) => rows.Where(of(Guid.TryParse(value, CultureInfo.InvariantCulture, out var id) ? id : Guid.Empty)));

    /// <summary>The definition with a filter that takes any contact and offers the one named.</summary>
    public static ListDefinitionDto With(ListDefinitionDto definition, string language, (Guid Id, string Name)? contact) => definition with
    {
        Filters =
        [
            .. definition.Filters.Where(f => f.Name != Name),
            new FilterDefinitionDto(Name, Kernel.Texts.Text.In(language, "payments.Filter.Contact"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
        ],
    };
}
