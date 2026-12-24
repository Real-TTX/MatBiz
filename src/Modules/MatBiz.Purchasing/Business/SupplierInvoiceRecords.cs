using System.Globalization;
using System.Runtime.CompilerServices;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>The tab "Rechnungen" at an order, with how many invoices and credit notes of the supplier have lines of it. A draft has none.</summary>
internal sealed class OrderInvoicesTab(PurchasingContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "purchasing.orderInvoices";

    /// <summary>The page of the tab (<c>?id=</c> the order).</summary>
    public const string Page = "/purchasing/OrderInvoices";

    public string RecordType => PurchasingDocuments.Order;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!context.Actor.Has(PurchasingRights.Read) || !context.Actor.Has(PurchasingRights.InvoicesRead)
            || await context.Documents.GetAsync(record.Id, ct) is not { TypeId: PurchasingDocuments.Order } order || order.IssuedAt is null)
        {
            return [];
        }

        var count = await context.Db.InvoiceLineMatch.AsNoTracking().Where(m => m.OrderId == record.Id).Select(m => m.InvoiceAppId).Distinct().CountAsync(ct);
        return [new RecordTabDto(Key, Text.In(context.Actor.Language, "purchasing.Tab.Invoices"), PurchasingModule.InvoiceIcon, Page + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}

/// <summary>The tab "Rechnungen" at a supplier: what it sent and what is open.</summary>
internal sealed class SupplierInvoicesTab(PurchasingContext context) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "purchasing.supplierInvoices";

    /// <summary>The page of the tab (<c>?id=</c> the contact).</summary>
    public const string Page = "/purchasing/SupplierInvoices";

    public string RecordType => PurchasingModule.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return context.Actor.Has(PurchasingRights.InvoicesRead) && await context.Contacts.FindAsync(record.Id, ct) is { IsSupplier: true }
            ? [new RecordTabDto(Key, Text.In(context.Actor.Language, "purchasing.Tab.SupplierInvoices"), PurchasingModule.InvoiceIcon, Page + "?id=" + record.Id.ToString("D"))]
            : [];
    }
}

/// <summary>What the CSV files of the module write the same way.</summary>
internal static class Csv
{
    public static string? Day(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Money(decimal amount) => amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>The invoices and credit notes of suppliers as a CSV file (K-21): what the list shows with its search, filters and sort.</summary>
internal sealed class SupplierInvoiceExport(PurchasingContext context, IncomingInvoiceService invoices) : IExportSource
{
    string IExportSource.Type => SupplierInvoiceList.Id;

    public string LabelKey => "purchasing.Invoices.Title";

    public string Permission => PurchasingModule.Export;

    public string? ListId => SupplierInvoiceList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct)
    {
        context.Demand(PurchasingRights.InvoicesRead);
        return Task.FromResult<IReadOnlyList<string>>(
        [
            "purchasing.Column.ExternalNumber", "purchasing.Column.OwnNumber", "purchasing.Invoices.Filter.Kind", "purchasing.Column.Supplier", "doc.List.Column.Date",
            "purchasing.Column.Due", "doc.List.Column.State", "purchasing.Column.Currency", "doc.List.Column.Net", "doc.List.Column.Gross", "purchasing.Column.Open",
        ]);
    }

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        context.Demand(PurchasingRights.InvoicesRead);
        var language = context.Actor.Language;
        await foreach (var i in invoices.AllAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                i.ExternalNumber,
                i.Number,
                Text.In(language, "purchasing.Invoices.Kind." + (i.TypeId == PurchasingDocuments.CreditNote ? SupplierInvoiceList.CreditNoteKind : SupplierInvoiceList.InvoiceKind)),
                i.ContactName,
                Csv.Day(i.DocumentDate),
                Csv.Day(i.DueDate),
                Text.In(language, PurchasingModule.StateKey(i.TypeId, i.State)),
                i.Currency,
                Csv.Money(i.NetTotal),
                Csv.Money(i.GrossTotal),
                Csv.Money(i.Open),
            ];
        }
    }
}

/// <summary>What the company owes its suppliers as a CSV file (K-21), as in the list.</summary>
internal sealed class PayablesExport(PurchasingContext context, PayablesService payables) : IExportSource
{
    string IExportSource.Type => PayablesList.Id;

    public string LabelKey => "purchasing.Payables.Title";

    public string Permission => PurchasingModule.Export;

    public string? ListId => PayablesList.Id;

    public Task<IReadOnlyList<string>> ColumnsAsync(CancellationToken ct)
    {
        context.Demand(PurchasingRights.InvoicesRead);
        return Task.FromResult<IReadOnlyList<string>>(
        [
            "purchasing.Column.ExternalNumber", "purchasing.Column.OwnNumber", "purchasing.Column.Supplier", "purchasing.Field.Iban", "doc.List.Column.Date", "purchasing.Column.Due",
            "purchasing.Column.Currency", "purchasing.Column.Payable", "purchasing.Column.Paid", "purchasing.Column.CashDiscount", "purchasing.Column.Open",
        ]);
    }

    public async IAsyncEnumerable<IReadOnlyList<string?>> RowsAsync(ListRequest? query, [EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var i in await payables.AllAsync(query ?? ListRequest.Default, ct))
        {
            yield return
            [
                i.ExternalNumber, i.Number, i.SupplierName, i.Iban, Csv.Day(i.InvoiceDate), Csv.Day(i.DueDate), i.Currency,
                Csv.Money(i.Payable), Csv.Money(i.Paid), Csv.Money(i.Discount), Csv.Money(i.Open),
            ];
        }
    }
}

/// <summary>How many invoices of suppliers wait to be checked, at "Eingangsrechnungen".</summary>
internal sealed class InvoiceInboxBadge(PurchasingContext context, IncomingInvoiceService invoices) : IMenuBadge
{
    public string Href => SupplierInvoiceTypes.InvoicePages;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        if (context.Actor.CompanyId is null || !context.Actor.Has(PurchasingRights.InvoicesRead))
        {
            return null;
        }

        var count = await invoices.DraftCountAsync(ct);
        return count == 0 ? null : MenuBadge.Count(count, MenuBadgeTone.Accent, Text.In(context.Actor.Language, "purchasing.Badge.Drafts", count));
    }
}

/// <summary>How many invoices of suppliers are overdue, at "Zu bezahlen".</summary>
internal sealed class PayablesBadge(PurchasingContext context, PayablesService payables) : IMenuBadge
{
    public string Href => PurchasingModule.PayablesPage;

    public async Task<MenuBadge?> GetAsync(CancellationToken ct)
    {
        if (context.Actor.CompanyId is null || !context.Actor.Has(PurchasingRights.InvoicesRead))
        {
            return null;
        }

        var count = await payables.OverdueCountAsync(ct);
        return count == 0 ? null : MenuBadge.Count(count, MenuBadgeTone.Error, Text.In(context.Actor.Language, "purchasing.Badge.Overdue", count));
    }
}

/// <summary>
/// "Zu erledigen" (K-17), "E-Rechnungen im Eingang": one point for all files that wait to be checked, with who sent them. Its key names the newest of them, so
/// that a further invoice brings the point back after somebody ticked it off.
/// </summary>
internal sealed class InvoiceInboxTodoSource(IncomingInvoiceService invoices) : ITodoSource
{
    /// <summary>The kind of the point.</summary>
    public const string Kind = "invoices.inbox";

    /// <summary>How many suppliers the second line names.</summary>
    private const int Names = 3;

    /// <summary>The key of the point, by the newest invoice in it.</summary>
    public static string KeyOf(Guid newest) => "purchasing.invoices.inbox:" + newest.ToString("D");

    public string Module => ModuleIds.Purchasing;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var waiting = await invoices.InboxAsync(ct);
        if (waiting.Count == 0)
        {
            await sink.ResolveMissingAsync(Module, Kind, [], ct);
            return;
        }

        // ids are made in the order of time (version 7)
        var key = KeyOf(waiting.Max(i => i.Id));
        var structured = waiting.All(i => i.Source is InvoiceSources.Xml or InvoiceSources.PdfXml);
        var senders = waiting.Select(i => i.ContactName ?? i.ExternalNumber).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToList();
        await sink.RaiseAsync(
            new TodoSignal(key, Module, Kind, (structured ? "purchasing.Todo.EInvoices" : "purchasing.Todo.Files") + (waiting.Count == 1 ? ".One" : string.Empty))
            {
                Args = [waiting.Count.ToString(CultureInfo.InvariantCulture), string.Join(", ", senders.Take(Names)) + (senders.Count > Names ? " \u2026" : string.Empty)],
                ActionKey = "purchasing.Todo.Check",
                ActionHref = waiting.Count == 1
                    ? SupplierInvoiceTypes.PagesOf(waiting[0].TypeId) + "/Details?id=" + waiting[0].Id.ToString("D")
                    : SupplierInvoiceTypes.InvoicePages + "?" + SupplierInvoiceList.StatusFilter + "=" + SupplierInvoiceList.Draft,
                Icon = PurchasingModule.InvoiceIcon,
                Severity = TodoSeverity.Info,
                Permission = PurchasingRights.InvoicesRead,
            },
            ct);
        await sink.ResolveMissingAsync(Module, Kind, [key], ct);
    }
}

/// <summary>
/// "Zu erledigen" (K-17), "Rechnung fällig": an invoice to be paid within seven days or overdue, and before that one whose cash discount is about to end. One point
/// per invoice under the stable key <c>purchasing.invoice.due:&lt;id&gt;</c>, for whoever pays.
/// </summary>
internal sealed class PayableTodoSource(PurchasingContext context, PayablesService payables) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "invoice.due";

    /// <summary>The key of an invoice's point.</summary>
    public static string KeyOf(Guid invoice) => "purchasing.invoice.due:" + invoice.ToString("D");

    public string Module => ModuleIds.Purchasing;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var today = await context.TodayAsync(ct);
        var soon = today.AddDays(IncomingInvoiceService.DueWithin);
        var live = new List<string>();
        foreach (var item in (await payables.OpenAsync(ct: ct)).Where(i => i.Open > 0m))
        {
            var discount = item is { CashDiscount: > 0m, CashDiscountUntil: { } until } && until >= today && until <= soon;
            if (!discount && item.DueDate > soon)
            {
                continue;
            }

            live.Add(KeyOf(item.InvoiceId));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(item.InvoiceId), Module, Kind, item.Overdue ? "purchasing.Todo.Overdue" : discount ? "purchasing.Todo.Discount" : "purchasing.Todo.Due")
                {
                    Args = [item.ExternalNumber ?? item.Number ?? string.Empty, item.SupplierName ?? string.Empty],
                    Record = new RecordRef(item.TypeId, item.InvoiceId),
                    ActionKey = "purchasing.Todo.Pay",
                    ActionHref = "/purchasing/Pay?id=" + item.InvoiceId.ToString("D"),
                    Icon = PurchasingModule.InvoiceIcon,
                    Severity = item.Overdue ? TodoSeverity.Urgent : discount || item.DueDate <= today || item.DueDate is null ? TodoSeverity.Warn : TodoSeverity.Info,
                    DueDate = discount && !item.Overdue ? item.CashDiscountUntil : item.DueDate ?? today,
                    Permission = PurchasingRights.InvoicesPay,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
