using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Texts;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The list of the invoices and credit notes of suppliers in one (W-04): its search, filters, sorts and columns, and what a request asks of the document core.
/// The fixed views of the page ("Zu prüfen", "Offen", "Überfällig", "Bezahlt") are values of the filter <see cref="StatusFilter"/>.
/// </summary>
public static class SupplierInvoiceList
{
    /// <summary>The id of the list (saved views, CSV).</summary>
    public const string Id = "purchasing.invoices";

    /// <summary>The filter of the state as a person sees it (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The filter of the kind (<c>kind</c>): invoice or credit note.</summary>
    public const string KindFilter = "kind";

    /// <summary>To be checked and approved.</summary>
    public const string Draft = "draft";

    /// <summary>Approved, and something is open.</summary>
    public const string Open = "open";

    /// <summary>Something is open and the due day is over.</summary>
    public const string Overdue = "overdue";

    /// <summary>Nothing is open any more.</summary>
    public const string Paid = "paid";

    /// <summary>Refused.</summary>
    public const string Rejected = "rejected";

    /// <summary>Taken back completely.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The value of <see cref="KindFilter"/> for invoices.</summary>
    public const string InvoiceKind = "invoice";

    /// <summary>The value of <see cref="KindFilter"/> for credit notes.</summary>
    public const string CreditNoteKind = "creditNote";

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Draft, Open, Overdue, Paid, Rejected, Cancelled];

    /// <summary>The values of <see cref="KindFilter"/>.</summary>
    public static IReadOnlyList<string> Kinds { get; } = [InvoiceKind, CreditNoteKind];

    /// <summary>
    /// The definition in <paramref name="language"/>. The filter of the contact takes any id, so that a saved view keeps it; <paramref name="contact"/> is the
    /// one it names (its id and name), if any.
    /// </summary>
    public static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact = null)
    {
        string T(string key) => Text.In(language, key);
        return new ListDefinitionDto(
            Id,
            T("purchasing.Invoices.Title"),
            true,
            [
                new(StatusFilter, T("purchasing.Invoices.Filter.Status"), [.. Statuses.Select(s => new FilterOptionDto(s, T("purchasing.Invoices.Status." + s)))]),
                new(KindFilter, T("purchasing.Invoices.Filter.Kind"), [.. Kinds.Select(k => new FilterOptionDto(k, T("purchasing.Invoices.Kind." + k)))]),
                new(DocumentLists.ContactFilter, T("purchasing.Column.Supplier"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
                new(DocumentLists.PeriodFilter, T("doc.List.Filter.Period"), [.. DocumentLists.Periods.Select(p => new FilterOptionDto(p, T("doc.List.Period." + p)))]),
            ],
            [
                new(DocumentSorts.Date, T("doc.List.Sort.Date")),
                new(DocumentSorts.Due, T("purchasing.Invoices.Sort.Due")),
                new(DocumentSorts.Number, T("doc.List.Sort.Number")),
                new(DocumentSorts.Gross, T("doc.List.Sort.Gross")),
            ],
            DocumentSorts.Date,
            true,
            [
                new("external", T("purchasing.Column.ExternalNumber"), Fixed: true),
                new("contact", T("purchasing.Column.Supplier")),
                new("date", T("doc.List.Column.Date")),
                new("due", T("purchasing.Column.Due")),
                new("number", T("purchasing.Column.OwnNumber")),
                new("kind", T("purchasing.Invoices.Filter.Kind"), Visible: false),
                new("net", T("doc.List.Column.Net"), Visible: false, Numeric: true),
                new("gross", T("doc.List.Column.Gross"), Numeric: true),
                new("open", T("purchasing.Column.Open"), Visible: false, Numeric: true),
                new("state", T("doc.List.Column.State")),
            ],
            DocumentLists.PageSize);
    }

    /// <summary>The query of <paramref name="request"/> as seen on <paramref name="today"/>.</summary>
    internal static DocumentQuery Query(ListRequest request, ListDefinitionDto definition, DateOnly today)
    {
        var status = request.Filters.GetValueOrDefault(StatusFilter);
        var kind = request.Filters.GetValueOrDefault(KindFilter);
        return DocumentLists.Query(kind == CreditNoteKind ? PurchasingDocuments.CreditNote : PurchasingDocuments.Invoice, request, definition, today) with
        {
            AlsoTypes = kind is null && status != Overdue ? [PurchasingDocuments.CreditNote] : [],
            States = status switch
            {
                Draft => [PurchaseInvoiceStates.Draft],
                Open or Overdue => [PurchaseInvoiceStates.Approved, PurchaseInvoiceStates.PartiallyPaid],
                Paid => [PurchaseInvoiceStates.Paid],
                Rejected => [PurchaseInvoiceStates.Rejected],
                Cancelled => [PurchaseInvoiceStates.Cancelled],
                _ => [],
            },

            // what a supplier owes us is never overdue here: nobody pays it (one with a day to pay by has open money too, only below zero)
            DueBefore = status != Overdue ? null : kind == CreditNoteKind ? DateOnly.MinValue : today,
        };
    }
}
