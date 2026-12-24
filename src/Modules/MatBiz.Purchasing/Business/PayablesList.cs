using System.Globalization;
using MatBiz.Contracts.Lists;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The list "Offene Posten" of the suppliers (W-04): approved invoices and credit notes with something open, the oldest due first. Without a filter of the state
/// everything open is shown.
/// </summary>
public static class PayablesList
{
    /// <summary>The id of the list (saved views, CSV).</summary>
    public const string Id = "purchasing.payables";

    /// <summary>The filter of the state (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>Something is open and the due day is over.</summary>
    public const string Overdue = "overdue";

    /// <summary>Due within seven days or overdue.</summary>
    public const string Due = "due";

    /// <summary>The cash discount can still be taken today.</summary>
    public const string Discount = "discount";

    /// <summary>The supplier owes the company.</summary>
    public const string Credit = "credit";

    /// <summary>Nothing is open any more.</summary>
    public const string Settled = "settled";

    /// <summary>The sort by the due day.</summary>
    public const string DueSort = "due";

    /// <summary>The rows of a page.</summary>
    public const int PageSize = 25;

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Overdue, Due, Discount, Credit, Settled];

    /// <summary>The definition in <paramref name="language"/>; <paramref name="contact"/> is the one the filter names, if any.</summary>
    internal static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact)
    {
        var definition = Spec(null, default).Describe(language);
        return definition with
        {
            // the filter takes any id, so that a saved view keeps it
            Filters =
            [
                .. definition.Filters.Where(f => f.Name != DocumentLists.ContactFilter),
                new FilterDefinitionDto(DocumentLists.ContactFilter, Text.In(language, "purchasing.Column.Supplier"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
            ],
        };
    }

    /// <summary>What a request does to the rows on <paramref name="today"/>.</summary>
    /// <param name="contact">The supplier the request names; one that is no id finds nothing.</param>
    /// <param name="today">Today.</param>
    internal static ListSpec<SupplierInvoice> Spec(string? contact, DateOnly today)
    {
        var soon = today == default ? today : today.AddDays(IncomingInvoiceService.DueWithin);
        return new ListSpec<SupplierInvoice>
        {
            Id = Id,
            Title = "purchasing.Payables.Title",
            PageSize = PageSize,
            Search = (rows, text) =>
            {
                var pattern = SqlLike.Contains(text);
                return rows.Where(i => EF.Functions.ILike(i.ExternalNumber!, pattern, SqlLike.Escape) || EF.Functions.ILike(i.Number!, pattern, SqlLike.Escape) || EF.Functions.ILike(i.SupplierName!, pattern, SqlLike.Escape));
            },
            Filters =
            [
                new FilterSpec<SupplierInvoice>(StatusFilter, "purchasing.Invoices.Filter.Status", [.. Statuses.Select(s => new FilterOptionDto(s, "purchasing.Payables.Status." + s))], (rows, status) => status switch
                {
                    Overdue => rows.Where(i => i.Open > 0m && i.DueDate < today),
                    Due => rows.Where(i => i.Open > 0m && (i.DueDate == null || i.DueDate <= soon)),
                    Discount => rows.Where(i => i.Open > 0m && !i.Cancelled && i.DiscountPercent > 0m && i.DiscountUntil >= today),
                    Credit => rows.Where(i => i.Open < 0m),
                    _ => rows,
                }),
                new FilterSpec<SupplierInvoice>(
                    DocumentLists.ContactFilter,
                    "purchasing.Column.Supplier",
                    contact is null ? [] : [new FilterOptionDto(contact, "purchasing.Column.Supplier")],
                    (rows, value) =>
                    {
                        var id = Guid.TryParse(value, CultureInfo.InvariantCulture, out var chosen) ? chosen : Guid.Empty;
                        return rows.Where(i => i.SupplierId == id);
                    }),
            ],
            Sorts =
            [
                SortSpec<SupplierInvoice>.By(DueSort, "purchasing.Invoices.Sort.Due", i => i.DueDate ?? i.InvoiceDate),
                SortSpec<SupplierInvoice>.By("date", "doc.List.Sort.Date", i => i.InvoiceDate),
                SortSpec<SupplierInvoice>.By("contact", "purchasing.Column.Supplier", i => i.SupplierName),
                SortSpec<SupplierInvoice>.By("open", "purchasing.Column.Open", i => i.Open),
            ],
            DefaultSort = DueSort,
            Columns =
            [
                new ColumnSpec("external", "purchasing.Column.ExternalNumber", Fixed: true),
                new ColumnSpec("contact", "purchasing.Column.Supplier"),
                new ColumnSpec("number", "purchasing.Column.OwnNumber", Visible: false),
                new ColumnSpec("date", "doc.List.Column.Date", Visible: false),
                new ColumnSpec("due", "purchasing.Column.Due"),
                new ColumnSpec("discount", "purchasing.Column.CashDiscount"),
                new ColumnSpec("amount", "purchasing.Column.Payable", Numeric: true),
                new ColumnSpec("open", "purchasing.Column.Open", Numeric: true),
            ],
        };
    }
}
