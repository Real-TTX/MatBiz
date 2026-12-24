using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;

namespace MatBiz.Purchasing.Business;

/// <summary>Orders or goods receipts as a kind of record (K-13): found by number, supplier, reference and subject, with the right to read them.</summary>
internal abstract class PurchasingDocumentSource(PurchasingContext context, string typeId, string right, string titleKey, string icon) : IRecordSource
{
    public string RecordType => typeId;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        May && await context.Documents.GetAsync(id, ct) is { } document && document.TypeId == typeId
            ? Summary(id, document.Number, document.Contact?.Name, document.Subject)
            : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!May || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var found = await context.Documents.ListAsync(new DocumentQuery(typeId, text, Page: new PageQuery(1, max)), ct);
        return [.. found.Items.Take(max).Select(d => Summary(d.Id, d.Number, d.ContactName, d.Subject))];
    }

    private bool May => context.Actor.CompanyId is not null && context.Actor.Has(right);

    private RecordSummaryDto Summary(Guid id, string? number, string? contact, string? subject)
    {
        var parts = new[] { contact, subject }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return new RecordSummaryDto(
            new RecordRef(typeId, id),
            Text.In(context.Actor.Language, titleKey, number ?? string.Empty).TrimEnd(),
            parts.Count == 0 ? null : string.Join(" \u00b7 ", parts),
            icon);
    }
}

/// <summary>The orders for the search, for links and for reference fields.</summary>
internal sealed class PurchaseOrderSource(PurchasingContext context)
    : PurchasingDocumentSource(context, PurchasingDocuments.Order, PurchasingRights.Read, "purchasing.Record.OrderTitle", PurchasingModule.OrderIcon);

/// <summary>The goods receipts for the search, for links and for reference fields.</summary>
internal sealed class ReceiptSource(PurchasingContext context)
    : PurchasingDocumentSource(context, PurchasingDocuments.Receipt, PurchasingRights.Receive, "purchasing.Record.ReceiptTitle", PurchasingModule.ReceiptIcon);

/// <summary>The invoices of suppliers for the search, for links and for reference fields: found by the number of the supplier too.</summary>
internal sealed class SupplierInvoiceSource(PurchasingContext context)
    : PurchasingDocumentSource(context, PurchasingDocuments.Invoice, PurchasingRights.InvoicesRead, "purchasing.Record.InvoiceTitle", PurchasingModule.InvoiceIcon);

/// <summary>The credit notes of suppliers for the search, for links and for reference fields.</summary>
internal sealed class SupplierCreditNoteSource(PurchasingContext context)
    : PurchasingDocumentSource(context, PurchasingDocuments.CreditNote, PurchasingRights.InvoicesRead, "purchasing.Record.CreditNoteTitle", PurchasingModule.CreditNoteIcon);

/// <summary>The files at an order or a goods receipt (K-15): whoever reads the document sees them, whoever writes it adds and removes them, also after it is fixed.</summary>
internal abstract class PurchasingAttachments(PurchasingContext context, string typeId, string read, string write) : IAttachmentAccess
{
    public string RecordType => typeId;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        var actor = context.Actor;
        if (actor.CompanyId is null || !actor.Has(read) || (await context.Documents.TypesAsync(ct)).All(t => t.Id != typeId))
        {
            return AttachmentRights.None;
        }

        return await context.Documents.GetAsync(recordId, ct) is { } document && document.TypeId == typeId
            ? new AttachmentRights(true, actor.Has(write))
            : AttachmentRights.None;
    }
}

/// <summary>The files at an order (the supplier's confirmation).</summary>
internal sealed class PurchaseOrderAttachments(PurchasingContext context)
    : PurchasingAttachments(context, PurchasingDocuments.Order, PurchasingRights.Read, PurchasingModule.Write);

/// <summary>The files at a goods receipt (the supplier's delivery note).</summary>
internal sealed class ReceiptAttachments(PurchasingContext context)
    : PurchasingAttachments(context, PurchasingDocuments.Receipt, PurchasingRights.Receive, PurchasingRights.Receive);

/// <summary>What was added to an invoice of a supplier (a letter, a timesheet); the file it came in with is not among them, nobody removes that.</summary>
internal sealed class SupplierInvoiceAttachments(PurchasingContext context)
    : PurchasingAttachments(context, PurchasingDocuments.Invoice, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite);

/// <summary>What was added to a credit note of a supplier.</summary>
internal sealed class SupplierCreditNoteAttachments(PurchasingContext context)
    : PurchasingAttachments(context, PurchasingDocuments.CreditNote, PurchasingRights.InvoicesRead, PurchasingRights.InvoicesWrite);

/// <summary>The tab "Wareneingang" at an order, with the number of its goods receipts. A draft expects nothing and gets none.</summary>
internal sealed class OrderReceiptsTab(PurchasingContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "purchasing.receipts";

    /// <summary>The page of the tab (<c>?id=</c> the order).</summary>
    public const string Page = "/purchasing/OrderReceipts";

    public string RecordType => PurchasingDocuments.Order;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!context.Actor.Has(PurchasingRights.Read) || await context.Documents.GetAsync(record.Id, ct) is not { TypeId: PurchasingDocuments.Order } order || order.IssuedAt is null)
        {
            return [];
        }

        int count;
        using (context.ReadOrders())
        {
            count = (await context.Documents.ChainAsync(record.Id, ct)).Successors.Count(d => d.TypeId == PurchasingDocuments.Receipt && d.Phase != DocumentPhase.Cancelled);
        }

        return [new RecordTabDto(Key, Text.In(context.Actor.Language, "purchasing.Tab.Receipts"), PurchasingModule.ReceiptIcon, Page + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The orders as a CSV file (K-21): what the list shows with its search, filters and sort.</summary>
internal sealed class PurchaseOrderExport(PurchasingContext context) : IExportSource
{
    string IExportSource.Type => PurchasingDocuments.Order;

    public string LabelKey => "purchasing.Orders.Title";

    public string Permission => PurchasingModule.Export;

    public string? ListId => DocumentLists.ListId(PurchasingDocuments.Order);

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct)
    {
        context.Demand(PurchasingRights.Read);
        return Task.FromResult<IReadOnlyList<string>>(
        [
            "doc.List.Column.Number", "purchasing.Column.Supplier", "doc.List.Column.Date", "doc.List.Column.State", "purchasing.Column.Currency",
            "doc.List.Column.Net", "doc.List.Column.Gross",
        ]);
    }

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        context.Demand(PurchasingRights.Read);
        var language = context.Actor.Language;
        var type = (await context.Documents.TypesAsync(ct)).First(t => t.Id == PurchasingDocuments.Order);
        var definition = DocumentLists.Definition(type, language);
        var today = await context.TodayAsync(ct);
        for (var page = 1; ; page++)
        {
            var asked = (query ?? ListRequest.Default) with { Page = page, PageSize = ListRequest.MaxPageSize };
            var found = await context.Documents.ListAsync(DocumentLists.Query(PurchasingDocuments.Order, asked, definition, today), ct);
            foreach (var d in found.Items)
            {
                yield return
                [
                    d.Number, d.ContactName, d.DocumentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    Text.In(language, PurchasingModule.StateKey(PurchasingDocuments.Order, d.State)), d.Currency, Money(d.NetTotal), Money(d.GrossTotal),
                ];
            }

            if (found.Items.Count == 0 || page * ListRequest.MaxPageSize >= found.Matching)
            {
                yield break;
            }
        }
    }

    private static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>The orders whose goods are expected, at "Wareneingang".</summary>
internal sealed class ExpectedBadge(PurchasingContext context) : IMenuBadge
{
    public string Href => PurchasingModule.ReceivePage;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        if (context.Actor.CompanyId is null || !context.Actor.Has(PurchasingRights.Receive))
        {
            return null;
        }

        int count;
        using (context.ReadOrders())
        {
            count = (await context.Documents.SummaryAsync(new DocumentQuery(PurchasingDocuments.Order) { States = [PurchaseOrderStates.Ordered, PurchaseOrderStates.PartiallyReceived] }, ct)).Count;
        }

        return count == 0 ? null : MenuBadge.Count(count, MenuBadgeTone.Accent, Text.In(context.Actor.Language, "purchasing.Badge.Expected", count));
    }
}

/// <summary>
/// "Zu erledigen" (K-17): the goods of an order that are due, from their day until everything is here. An order without a day is not brought up. One point
/// per order under the stable key <c>purchasing.goods.expected:&lt;id&gt;</c>, for whoever books goods in; it names no price.
/// </summary>
internal sealed class ExpectedTodoSource(PurchasingContext context, ReceiptService receipts) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "goods.expected";

    /// <summary>The key of an order's point.</summary>
    public static string KeyOf(Guid order) => "purchasing.goods.expected:" + order.ToString("D");

    public string Module => ModuleIds.Purchasing;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var today = await context.TodayAsync(ct);
        var live = new List<string>();
        foreach (var order in (await receipts.ExpectedAsync(ct)).Where(o => o.ExpectedDate <= today))
        {
            live.Add(KeyOf(order.OrderId));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(order.OrderId), Module, Kind, order.IsLate ? "purchasing.Todo.Late" : "purchasing.Todo.Expected")
                {
                    Args = [order.Number ?? string.Empty, order.SupplierName ?? string.Empty],
                    Record = new RecordRef(PurchasingDocuments.Order, order.OrderId),
                    ActionKey = "purchasing.Todo.Open",
                    ActionHref = PurchasingModule.ReceivePage + "?id=" + order.OrderId.ToString("D"),
                    Icon = PurchasingModule.ReceiptIcon,
                    Severity = order.IsLate ? TodoSeverity.Warn : TodoSeverity.Info,
                    DueDate = order.ExpectedDate,
                    Permission = PurchasingRights.Receive,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
