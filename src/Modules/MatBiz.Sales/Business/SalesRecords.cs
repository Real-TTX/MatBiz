using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Sales.Business;

/// <summary>Quotes or orders as a kind of record (K-13): found by number, contact, reference and subject, with the right to read them.</summary>
internal abstract class SalesDocumentSource(IBizHost host, IDocuments documents, string typeId, string right, string titleKey, string icon) : IRecordSource
{
    public string RecordType => typeId;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        May && await documents.GetAsync(id, ct) is { } document && document.TypeId == typeId
            ? Summary(id, document.Number, document.Contact?.Name, document.Subject)
            : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!May || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var found = await documents.ListAsync(new DocumentQuery(typeId, text, Page: new PageQuery(1, max)), ct);
        return [.. found.Items.Take(max).Select(d => Summary(d.Id, d.Number, d.ContactName, d.Subject))];
    }

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(right);

    private RecordSummaryDto Summary(Guid id, string? number, string? contact, string? subject)
    {
        var parts = new[] { contact, subject }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return new RecordSummaryDto(
            new RecordRef(typeId, id),
            Text.In(host.Actor.Language, titleKey, number ?? string.Empty).TrimEnd(),
            parts.Count == 0 ? null : string.Join(" \u00b7 ", parts),
            icon);
    }
}

/// <summary>The quotes for the search, for links and for reference fields.</summary>
internal sealed class QuoteSource(IBizHost host, IDocuments documents)
    : SalesDocumentSource(host, documents, SalesDocuments.Quote, SalesModule.QuotesRead, "sales.Record.QuoteTitle", SalesModule.QuoteIcon);

/// <summary>The orders for the search, for links and for reference fields.</summary>
internal sealed class OrderSource(IBizHost host, IDocuments documents)
    : SalesDocumentSource(host, documents, SalesDocuments.Order, SalesModule.OrdersRead, "sales.Record.OrderTitle", SalesModule.OrderIcon);

/// <summary>The files at a quote or an order (K-15): whoever reads the document sees them, whoever writes it adds and removes them, also after the issue.</summary>
internal abstract class SalesAttachments(IBizHost host, IDocuments documents, string typeId, string read, string write) : IAttachmentAccess
{
    public string RecordType => typeId;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null || !actor.Has(read) || (await documents.TypesAsync(ct)).All(t => t.Id != typeId))
        {
            return AttachmentRights.None;
        }

        return await documents.GetAsync(recordId, ct) is { } document && document.TypeId == typeId
            ? new AttachmentRights(true, actor.Has(write))
            : AttachmentRights.None;
    }
}

/// <summary>The files at a quote.</summary>
internal sealed class QuoteAttachments(IBizHost host, IDocuments documents)
    : SalesAttachments(host, documents, SalesDocuments.Quote, SalesModule.QuotesRead, SalesModule.QuotesWrite);

/// <summary>The files at an order.</summary>
internal sealed class OrderAttachments(IBizHost host, IDocuments documents)
    : SalesAttachments(host, documents, SalesDocuments.Order, SalesModule.OrdersRead, SalesModule.OrdersWrite);

/// <summary>The tab "Angebote &amp; Aufträge" at a contact, with the number of both, for whoever may read one of them.</summary>
internal sealed class ContactSalesTab(IBizHost host, IDocuments documents) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "sales.documents";

    /// <summary>The page of the tab (<c>?id=</c> the contact).</summary>
    public const string Page = "/sales/Contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";

    public string RecordType => ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var actor = host.Actor;
        var count = 0;
        var may = false;
        foreach (var (type, right) in new[] { (SalesDocuments.Quote, SalesModule.QuotesRead), (SalesDocuments.Order, SalesModule.OrdersRead) })
        {
            if (actor.Has(right))
            {
                may = true;
                count += (await documents.SummaryAsync(new DocumentQuery(type, ContactId: record.Id), ct)).Count;
            }
        }

        return may
            ? [new RecordTabDto(Key, Text.In(actor.Language, "sales.Tab.Contact"), SalesModule.OrderIcon, Page + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)]
            : [];
    }
}
