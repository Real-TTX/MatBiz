using System.Globalization;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;

namespace MatBiz.Subscriptions.Business;

/// <summary>Subscriptions as a kind of record (K-13): found by name, contract number and customer.</summary>
internal sealed class SubscriptionSource(IBizHost host, SubscriptionService subscriptions) : IRecordSource
{
    public string RecordType => SubscriptionsNames.SubscriptionRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) => May && await subscriptions.GetAsync(id, ct) is { } found ? Summary(found) : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        May && !string.IsNullOrWhiteSpace(text) ? [.. (await subscriptions.ListAsync(new ListRequest { Search = text, PageSize = max }, ct)).Items.Select(Summary)] : [];

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(SubscriptionsModule.Read);

    private RecordSummaryDto Summary(SubscriptionDto found) => new(
        new RecordRef(RecordType, found.Id),
        found.Name,
        string.Join(" \u00b7 ", new[] { found.ContactName, Text.In(host.Actor.Language, "subscriptions.Interval." + found.Interval) }.Where(p => !string.IsNullOrEmpty(p))),
        SubscriptionsModule.SubscriptionIcon);
}

/// <summary>A run as a kind of record: a notification of it leads to its subscription. The search does not find it, its subscription is there.</summary>
internal sealed class RunSource(IBizHost host, SubscriptionRunner runner) : IRecordSource
{
    public string RecordType => SubscriptionsNames.RunRecord;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        host.Actor.CompanyId is not null && host.Actor.Has(SubscriptionsModule.Read) && await runner.OfRunAsync(id, ct) is { } run
            ? new RecordSummaryDto(new RecordRef(RecordType, id), run.Name, SubscriptionScope.Day(run.Date, host.Actor.Language), SubscriptionsModule.SubscriptionIcon)
            : null;

    public Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct) => Task.FromResult<IReadOnlyList<RecordSummaryDto>>([]);
}

/// <summary>The names of what the module adds to other records.</summary>
public static class SubscriptionTabs
{
    /// <summary>The key of the tab "Abos" at a contact.</summary>
    public const string Contact = "subscriptions.contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";

    /// <summary>The key of the action at an invoice.</summary>
    public const string FromInvoice = "subscriptions.fromInvoice";
}

/// <summary>"Als Abo fortf\u00fchren" at an issued invoice that was not cancelled.</summary>
internal sealed class InvoiceSubscriptionAction(IBizHost host, IDocuments documents) : IRecordActions
{
    public string RecordType => InvoicingDocuments.Invoice;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return host.Actor.Has(SubscriptionsModule.Write) && host.Actor.Has(SubscriptionScope.WriteInvoices) && host.Actor.Has(SubscriptionScope.ReadInvoices)
            && await documents.GetAsync(record.Id, ct) is { } invoice && SubscriptionService.CanGoOn(invoice)
            ?
            [
                new RecordActionDto(
                    SubscriptionTabs.FromInvoice,
                    Text.In(host.Actor.Language, "subscriptions.Action.FromInvoice"),
                    SubscriptionsModule.SubscriptionIcon,
                    SubscriptionsModule.EditPage + "?from=" + record.Id.ToString("D")),
            ]
            : [];
    }
}

/// <summary>The tab "Abos" at a contact, with the number of those that are not over.</summary>
internal sealed class ContactSubscriptionsTab(IBizHost host, SubscriptionService subscriptions) : IRecordTabs
{
    public string RecordType => SubscriptionTabs.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!host.Actor.Has(SubscriptionsModule.Read))
        {
            return [];
        }

        var summary = await subscriptions.SummaryAsync(record.Id, ct);
        var count = summary.Active + summary.Paused;
        return
        [
            new RecordTabDto(
                SubscriptionTabs.Contact, Text.In(host.Actor.Language, "subscriptions.Tab.Contact"), SubscriptionsModule.SubscriptionIcon, SubscriptionsModule.ContactPage + "?id=" + record.Id.ToString("D"), count == 0 ? null : count),
        ];
    }
}

/// <summary>"Zu erledigen": the subscriptions whose last run made no invoice.</summary>
internal sealed class SubscriptionTodoSource(SubscriptionService subscriptions) : ITodoSource
{
    /// <summary>The kind of the point.</summary>
    public const string Kind = "subscription.failed";

    /// <summary>Its key.</summary>
    public const string Key = "subscriptions.failed";

    public string Module => ModuleIds.Subscriptions;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var count = (await subscriptions.SummaryAsync(null, ct)).Failed;
        if (count > 0)
        {
            await sink.RaiseAsync(
                new TodoSignal(Key, Module, Kind, count == 1 ? "subscriptions.Todo.Failed.One" : "subscriptions.Todo.Failed")
                {
                    Args = [count.ToString(CultureInfo.InvariantCulture)],
                    ActionKey = "subscriptions.Todo.Failed.Open",
                    ActionHref = SubscriptionsModule.Pages + "?status=" + SubscriptionList.Failed,
                    Icon = SubscriptionsModule.SubscriptionIcon,
                    Severity = TodoSeverity.Warn,
                    Permission = SubscriptionsModule.Run,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, count > 0 ? [Key] : [], ct);
    }
}

/// <summary>"Zu erledigen": the draft of a last period the end of the contract cut short, until somebody issues or deletes it.</summary>
internal sealed class ShortenedTodoSource(IBizHost host, SubscriptionRunner runner) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "subscription.shortened";

    /// <summary>The key of the point of a draft.</summary>
    public static string KeyOf(Guid document) => "subscriptions.shortened:" + document.ToString("D");

    public string Module => ModuleIds.Subscriptions;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!host.Actor.Has(SubscriptionsModule.Read) || !host.Actor.Has(SubscriptionScope.ReadInvoices))
        {
            return;
        }

        var live = new List<string>();
        foreach (var (name, document) in await runner.ShortenedDraftsAsync(ct))
        {
            live.Add(KeyOf(document));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(document), Module, Kind, "subscriptions.Todo.Shortened")
                {
                    Args = [name],
                    Record = new RecordRef(InvoicingDocuments.Invoice, document),
                    ActionKey = "subscriptions.Todo.Failed.Open",
                    ActionHref = "/Open/" + InvoicingDocuments.Invoice + "/" + document.ToString("D"),
                    Icon = SubscriptionsModule.SubscriptionIcon,
                    Severity = TodoSeverity.Warn,
                    Permission = SubscriptionScope.WriteInvoices,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
