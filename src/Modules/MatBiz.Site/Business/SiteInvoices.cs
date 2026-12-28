using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Site;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Kernel.Documents;
using MatBiz.Site.Data;
using MatBiz.Site.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Site.Business;

/// <summary>
/// The invoices of a site as the documents stand now: those the module made, and those somebody made of an order of the site without it. The amounts are what was billed less what
/// credit notes took back, with the tax of the document; a cancelled one has none.
/// </summary>
internal sealed class SiteInvoices(SiteScope scope)
{
    /// <summary>
    /// The invoices of <paramref name="sites"/>, those that are issued first, in the order they were issued. Reading a draft works it out with every check of it: a check that asks here says
    /// no to <paramref name="drafts"/>.
    /// </summary>
    public async Task<Dictionary<long, List<InvoiceOfSite>>> ForAsync(
        SiteDbContext context, IReadOnlyCollection<long> sites, IReadOnlyCollection<OrderOfSite> orders, bool drafts, CancellationToken ct)
    {
        var rows = await context.SiteInvoice.AsNoTracking().Include(i => i.Site).Where(i => sites.Contains(i.SiteId)).OrderBy(i => i.Id).ToListAsync(ct);
        var ids = rows.Select(r => (r.SiteId, Id: r.DocumentId)).ToHashSet();
        return await scope.AsSystemAsync(async documents =>
        {
            foreach (var order in orders.Where(o => o.Document is not null))
            {
                foreach (var made in (await documents.ChainAsync(order.Row.OrderId, ct)).Successors.Where(s => s is { TypeId: InvoicingDocuments.Invoice, Kind: DocumentKind.Regular }))
                {
                    ids.Add((order.Row.SiteId, made.Id));
                }
            }

            var issued = await documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice], Ids: [.. ids.Select(i => i.Id).Distinct()]), ct);
            var place = issued.Select((d, index) => (d.Id, index)).ToDictionary(d => d.Id, d => d.index);
            var found = new List<(long Site, int Place, InvoiceOfSite Invoice)>();
            foreach (var (site, id) in ids)
            {
                var document = place.TryGetValue(id, out var index) ? issued[index] : drafts ? await documents.GetAsync(id, ct) : null;
                if (document is null)
                {
                    // a draft nobody asked for, or one that is deleted while the news of it is on its way
                    continue;
                }

                var row = rows.Find(r => r.SiteId == site && r.DocumentId == id);
                found.Add((site, place.TryGetValue(id, out var at) ? at : int.MaxValue, new InvoiceOfSite(document, row, await TaxesAsync(documents, document, ct))));
            }

            return found.GroupBy(f => f.Site).ToDictionary(g => g.Key, g => g.OrderBy(f => f.Place).Select(f => f.Invoice).ToList());
        });
    }

    private static async Task<IReadOnlyList<TaxShare>> TaxesAsync(IDocuments documents, DocumentDto document, CancellationToken ct)
    {
        if (document.Phase == DocumentPhase.Cancelled)
        {
            return [];
        }

        var taxes = SharesOf(document);
        if (document.Phase != DocumentPhase.Issued)
        {
            return taxes;
        }

        var counters = (await documents.ChainAsync(document.Id, ct)).Counters.Where(c => c.Phase == DocumentPhase.Issued).Select(c => c.Id).ToList();
        return counters.Count == 0
            ? taxes
            : ProgressBilling.Sum([.. taxes, .. (await documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.CreditNote], Ids: counters), ct)).SelectMany(SharesOf)]);
    }

    /// <summary>The amounts of a document per tax case and rate.</summary>
    public static IReadOnlyList<TaxShare> SharesOf(DocumentDto document) => ProgressBilling.Sum(document.Totals.TaxLines.Select(t => new TaxShare(t.TaxCase, t.Percent, t.Net, t.Tax)));
}

/// <summary>An invoice of a site.</summary>
/// <param name="Document">The document as it stands now.</param>
/// <param name="Row">What the module knows about it; null for one that was made without the site.</param>
/// <param name="Taxes">Its amounts less its credit notes.</param>
internal sealed record InvoiceOfSite(DocumentDto Document, SiteInvoice? Row, IReadOnlyList<TaxShare> Taxes)
{
    /// <summary>Whether it is issued and not taken back.</summary>
    public bool Counts => Document.Phase == DocumentPhase.Issued;

    /// <summary>What the statement says about it.</summary>
    public BilledInvoice Billed => new(Document.Id, Taxes, Row?.RetentionPercent ?? 0m);

    public SiteInvoiceDto ToDto()
    {
        var billed = Billed;
        return new SiteInvoiceDto
        {
            DocumentId = Document.Id,
            Kind = Row?.Kind,
            Sequence = Row?.Sequence,
            Number = Document.Phase == DocumentPhase.Draft ? null : Document.Number,
            Date = Document.DocumentDate,
            Status = Document.Phase switch
            {
                DocumentPhase.Draft => SiteInvoiceStatus.Draft,
                DocumentPhase.Cancelled => SiteInvoiceStatus.Cancelled,
                _ => SiteInvoiceStatus.Issued,
            },
            Net = billed.Net,
            Tax = billed.Tax,
            Gross = billed.Gross,
            Retention = billed.Retention,

            // a day that was agreed later holds for the invoices before too; what is printed on them stays
            RetentionDueDate = Row?.Site?.RetentionDueDate ?? Row?.RetentionDueDate,
            Currency = Document.Currency,
        };
    }
}
