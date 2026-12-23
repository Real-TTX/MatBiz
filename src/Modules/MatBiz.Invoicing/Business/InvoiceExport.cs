using System.Globalization;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Invoicing.Business;

/// <summary>Invoices and credit notes as a CSV file (K-21): what the list shows with its search, filters and sort, a credit note with negative amounts.</summary>
internal sealed class InvoiceExport(InvoiceService invoices, IBizHost host) : IExportSource
{
    public string Type => InvoiceList.Id;

    public string LabelKey => "invoicing.List.Title";

    public string Permission => InvoicingModule.Export;

    public string? ListId => InvoiceList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(
    [
        "doc.List.Column.Number", "invoicing.List.Column.Kind", "invoicing.List.Column.Customer", "doc.List.Column.Date", "invoicing.List.Column.Due",
        "doc.List.Column.State", "invoicing.List.Column.Currency", "doc.List.Column.Net", "invoicing.List.Column.Tax", "doc.List.Column.Gross", "invoicing.List.Column.Paid",
        "invoicing.List.Column.Open",
    ]);

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var language = host.Actor.Language;
        await foreach (var i in invoices.AllAsync(query ?? ListRequest.Default, ct))
        {
            var issued = i.TypeId == InvoicingDocuments.Invoice && i.Phase != DocumentPhase.Draft;
            yield return
            [
                i.Number,
                Text.In(language, "invoicing.List.Kind." + InvoiceList.KindOf(i.Kind)),
                i.ContactName,
                Day(i.DocumentDate),
                Day(i.DueDate),
                Text.In(language, i.Overdue ? "invoicing.List.Status.overdue" : InvoicingModule.StateKey(i.State)),
                i.Currency,
                Money(i.NetTotal),
                Money(i.GrossTotal - i.NetTotal),
                Money(i.GrossTotal),
                issued ? Money(i.Paid) : null,
                issued ? Money(i.Open) : null,
            ];
        }
    }

    private static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}
