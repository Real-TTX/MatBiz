using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Texts;

namespace MatBiz.Invoicing.Business;

/// <summary>
/// The list of invoices and credit notes in one (V-09): its search, filters, sorts and columns, and what a request asks of the document core. The fixed
/// views of the page ("Offen", "Überfällig", "Entwürfe", "Bezahlt") are values of the filter <see cref="StatusFilter"/>.
/// </summary>
public static class InvoiceList
{
    /// <summary>The id of the list (saved views, CSV).</summary>
    public const string Id = "invoicing.invoices";

    /// <summary>The filter of the state as a person sees it (<c>status</c>).</summary>
    public const string StatusFilter = "status";

    /// <summary>The filter of the kind (<c>kind</c>): invoice, credit note, cancellation.</summary>
    public const string KindFilter = "kind";

    /// <summary>Something is open.</summary>
    public const string Open = "open";

    /// <summary>Something is open and the due day is over.</summary>
    public const string Overdue = "overdue";

    /// <summary>Not issued yet, invoices and credit notes.</summary>
    public const string Draft = "draft";

    /// <summary>Nothing is open any more.</summary>
    public const string Paid = "paid";

    /// <summary>Taken back completely.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The values of <see cref="StatusFilter"/>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = [Open, Overdue, Draft, Paid, Cancelled];

    /// <summary>The values of <see cref="KindFilter"/>.</summary>
    public static IReadOnlyList<string> Kinds { get; } = ["invoice", "creditNote", "cancellation"];

    /// <summary>
    /// The definition in <paramref name="language"/>. The filter of the contact takes any id, so that a saved view keeps it; <paramref name="contact"/> is
    /// the one it names (its id and name), if any.
    /// </summary>
    public static ListDefinitionDto Definition(string language, (Guid Id, string Name)? contact = null)
    {
        string T(string key) => Text.In(language, key);
        return new ListDefinitionDto(
            Id,
            T("invoicing.List.Title"),
            true,
            [
                new(StatusFilter, T("invoicing.List.Filter.Status"), [.. Statuses.Select(s => new FilterOptionDto(s, T("invoicing.List.Status." + s)))]),
                new(KindFilter, T("invoicing.List.Filter.Kind"), [.. Kinds.Select(k => new FilterOptionDto(k, T("invoicing.List.Kind." + k)))]),
                new(DocumentLists.ContactFilter, T("doc.List.Filter.Contact"), contact is { } c ? [new FilterOptionDto(c.Id.ToString("D"), c.Name)] : []) { AnyValue = true },
                new(DocumentLists.PeriodFilter, T("doc.List.Filter.Period"), [.. DocumentLists.Periods.Select(p => new FilterOptionDto(p, T("doc.List.Period." + p)))]),
            ],
            [
                new(DocumentSorts.Date, T("doc.List.Sort.Date")),
                new(DocumentSorts.Due, T("invoicing.List.Sort.Due")),
                new(DocumentSorts.Number, T("doc.List.Sort.Number")),
                new(DocumentSorts.Gross, T("doc.List.Sort.Gross")),
            ],
            DocumentSorts.Date,
            true,
            [
                new("number", T("doc.List.Column.Number"), Fixed: true),
                new("contact", T("invoicing.List.Column.Customer")),
                new("date", T("doc.List.Column.Date")),
                new("due", T("invoicing.List.Column.Due")),
                new("kind", T("invoicing.List.Column.Kind"), Visible: false),
                new("net", T("doc.List.Column.Net"), Visible: false, Numeric: true),
                new("gross", T("doc.List.Column.Gross"), Numeric: true),
                new("open", T("invoicing.List.Column.Open"), Visible: false, Numeric: true),
                new("state", T("doc.List.Column.State")),
            ],
            DocumentLists.PageSize);
    }

    /// <summary>The value of the filter <see cref="InvoiceList.KindFilter"/> for <paramref name="kind"/>.</summary>
    public static string KindOf(DocumentKind kind) => kind switch
    {
        DocumentKind.Correction => "creditNote",
        DocumentKind.Cancellation => "cancellation",
        _ => "invoice",
    };

    /// <summary>The query of <paramref name="request"/> as seen on <paramref name="today"/>.</summary>
    internal static DocumentQuery Query(ListRequest request, ListDefinitionDto definition, DateOnly today)
    {
        var status = request.Filters.GetValueOrDefault(StatusFilter);

        // open, overdue, paid and cancelled are states of an invoice; an issued credit note is none of them
        var both = status is null or Draft;
        return DocumentLists.Query(InvoicingDocuments.Invoice, request, definition, today) with
        {
            AlsoTypes = both ? [InvoicingDocuments.CreditNote] : [],
            State = status == Paid ? InvoiceStates.Paid : null,
            States = status is Open or Overdue ? InvoiceStates.Open : [],
            Phase = status switch { Draft => DocumentPhase.Draft, Cancelled => DocumentPhase.Cancelled, _ => null },
            DueBefore = status == Overdue ? today : null,
            Kind = request.Filters.GetValueOrDefault(KindFilter) switch
            {
                "invoice" => DocumentKind.Regular,
                "creditNote" => DocumentKind.Correction,
                "cancellation" => DocumentKind.Cancellation,
                _ => null,
            },
        };
    }
}
