using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Invoicing.Business;

/// <summary>Invoices or credit notes as a kind of record (K-13): found by number, contact, reference and subject, with the right to read them.</summary>
internal abstract class InvoicingDocumentSource(IBizHost host, IDocuments documents, string typeId, string icon) : IRecordSource
{
    public string RecordType => typeId;

    public async Task<RecordSummaryDto?> FindAsync(Guid id, CancellationToken ct) =>
        May && await documents.GetAsync(id, ct) is { } document && document.TypeId == typeId
            ? Summary(id, document.Kind, document.Number, document.Contact?.Name, document.Subject)
            : null;

    public async Task<IReadOnlyList<RecordSummaryDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        if (!May || string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var found = await documents.ListAsync(new DocumentQuery(typeId, text, Page: new PageQuery(1, max)), ct);
        return [.. found.Items.Take(max).Select(d => Summary(d.Id, d.Kind, d.Number, d.ContactName, d.Subject))];
    }

    private bool May => host.Actor.CompanyId is not null && host.Actor.Has(InvoicingModule.Read);

    private RecordSummaryDto Summary(Guid id, DocumentKind kind, string? number, string? contact, string? subject)
    {
        var parts = new[] { contact, subject }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        var name = Text.In(host.Actor.Language, "invoicing.List.Kind." + InvoiceList.KindOf(kind));
        return new RecordSummaryDto(
            new RecordRef(typeId, id),
            string.IsNullOrEmpty(number) ? Text.In(host.Actor.Language, "invoicing.Record.Draft", name) : name + " " + number,
            parts.Count == 0 ? null : string.Join(" \u00b7 ", parts),
            icon);
    }
}

/// <summary>The invoices for the search, for links and for reference fields.</summary>
internal sealed class InvoiceSource(IBizHost host, IDocuments documents)
    : InvoicingDocumentSource(host, documents, InvoicingDocuments.Invoice, InvoicingModule.InvoiceIcon);

/// <summary>The credit notes for the search, for links and for reference fields.</summary>
internal sealed class CreditNoteSource(IBizHost host, IDocuments documents)
    : InvoicingDocumentSource(host, documents, InvoicingDocuments.CreditNote, InvoicingModule.CreditNoteIcon);

/// <summary>The files at an invoice or a credit note (K-15): whoever reads it sees them, whoever writes it adds and removes them, also after the issue.</summary>
internal abstract class InvoicingAttachments(IBizHost host, IDocuments documents, string typeId) : IAttachmentAccess
{
    public string RecordType => typeId;

    public async Task<AttachmentRights> ForAsync(Guid recordId, CancellationToken ct = default)
    {
        var actor = host.Actor;
        if (actor.CompanyId is null || !actor.Has(InvoicingModule.Read) || (await documents.TypesAsync(ct)).All(t => t.Id != typeId))
        {
            return AttachmentRights.None;
        }

        return await documents.GetAsync(recordId, ct) is { } document && document.TypeId == typeId
            ? new AttachmentRights(true, actor.Has(InvoicingModule.Write))
            : AttachmentRights.None;
    }
}

/// <summary>The files at an invoice.</summary>
internal sealed class InvoiceAttachments(IBizHost host, IDocuments documents) : InvoicingAttachments(host, documents, InvoicingDocuments.Invoice);

/// <summary>The files at a credit note.</summary>
internal sealed class CreditNoteAttachments(IBizHost host, IDocuments documents) : InvoicingAttachments(host, documents, InvoicingDocuments.CreditNote);

/// <summary>The names of the tab "Rechnungen" at a contact.</summary>
public static class ContactInvoices
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "invoicing.invoices";

    /// <summary>The page of the tab (<c>?id=</c> the contact).</summary>
    public const string Page = "/invoicing/Contact";

    /// <summary>The kind of record of the module contacts.</summary>
    public const string ContactType = "contacts.contact";
}

/// <summary>The tab "Rechnungen" at a contact, with the number of its invoices and credit notes.</summary>
internal sealed class ContactInvoicesTab(IBizHost host, IDocuments documents) : IRecordTabs
{
    public string RecordType => ContactInvoices.ContactType;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var actor = host.Actor;
        if (!actor.Has(InvoicingModule.Read))
        {
            return [];
        }

        var count = (await documents.SummaryAsync(new DocumentQuery(InvoicingDocuments.Invoice, ContactId: record.Id) { AlsoTypes = [InvoicingDocuments.CreditNote] }, ct)).Count;
        return [new RecordTabDto(ContactInvoices.Key, Text.In(actor.Language, "invoicing.Tab.Contact"), InvoicingModule.InvoiceIcon, ContactInvoices.Page + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}
