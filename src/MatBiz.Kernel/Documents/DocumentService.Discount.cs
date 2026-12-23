using MatBiz.Contracts.Documents;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Settings;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents;

/// <summary>What a bill takes from its buyer and from its order (V-09): the format of the e-invoice, and a look at the discount of the order.</summary>
internal sealed partial class DocumentService
{
    /// <summary>
    /// The notices about the discount of a bill made from one document whose discount is an amount (an order over 200.00 less), never a block, for a
    /// person may give more on purpose: <see cref="Codes.DiscountExceedsSource"/> when the issued bills of that document, less what their counter
    /// documents took back, and this one have more of the discount than the document has; <see cref="Codes.DiscountLeft"/> when this one takes the
    /// last pieces and some of the discount is left. A draft whose quantity was typed over keeps its amount, so nobody would see it otherwise. Pieces
    /// and money are those of the issued bills and of this one: another draft is judged at its own turn. Each bill may be off by a cent. Who may not
    /// read the document before learns nothing of its amounts.
    /// </summary>
    private async Task DiscountNoticesAsync(Document document, DocumentTypeDefinition type, List<DocumentProblemDto> problems, CancellationToken ct)
    {
        var own = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineAppId is not null).ToList();
        if (document.Kind != DocumentKind.Regular || !type.HasDueDate || !type.ShowPrices || own.Count == 0)
        {
            return;
        }

        var from = own.Select(l => l.SourceLineAppId!.Value).Distinct().ToList();
        var sources = await db.Set<Document>().AsNoTracking().Include(d => d.Lines)
            .Where(d => d.DiscountAmount != null && d.Lines.Any(l => from.Contains(l.AppId)))
            .Take(2)
            .ToListAsync(ct);
        if (sources is not [{ DiscountAmount: { } discount } source] || source.PriceMode != document.PriceMode || source.Currency != document.Currency
            || !types.On(Actor.CompanyId).Any(t => t.Definition.Id == source.TypeId && Actor.Has(t.Definition.ReadPermission)))
        {
            return;
        }

        var items = source.Lines.Where(l => l.Kind == DocumentLineKind.Item).ToList();
        var ledger = await LedgerAsync(items.Select(l => l.AppId), type.Id, document.AppId, ct);
        var (granted, bills) = await GrantedAsync(discount, items, ledger, issuedOnly: true, ct);
        granted += document.DiscountAmount ?? document.DiscountTotal;
        var whole = discount + await db.Set<Document>().AsNoTracking().Where(c => c.CounterOfAppId == source.AppId && c.Phase == DocumentPhase.Issued).SumAsync(c => c.DiscountAmount ?? 0m, ct);
        var over = Math.Sign(discount) * (granted - whole);
        var tolerance = 0.01m * (bills + 1);
        var format = DocFmt.For(Output.PrintDocumentBuilder.CultureOf(Actor.Language));
        if (over > tolerance)
        {
            Notice(problems, Codes.DiscountExceedsSource, nameof(DocumentInput.DiscountAmount), format.Money(granted, document.Currency), format.Money(whole, document.Currency));
        }
        else if (-over > tolerance && items.All(l =>
            ledger.Taken(l.AppId) + own.Where(o => o.SourceLineAppId == l.AppId).Sum(o => o.Quantity) == l.Quantity + ledger.Countered(l.AppId) - ledger.CounterDrafted(l.AppId)))
        {
            Notice(problems, Codes.DiscountLeft, nameof(DocumentInput.DiscountAmount), format.Money(Math.Abs(whole - granted), document.Currency));
        }
    }

    /// <summary>
    /// The discount on the documents <paramref name="ledger"/> knows as made from <paramref name="items"/> (all item lines of one document whose
    /// discount is <paramref name="discount"/>), less what their issued counter documents took back, and how many documents that are.
    /// </summary>
    private async Task<(decimal Granted, int Documents)> GrantedAsync(decimal discount, List<DocumentLine> items, DocumentLedger ledger, bool issuedOnly, CancellationToken ct)
    {
        var parts = items.SelectMany(l => ledger.Targets(l.AppId).Select(t => (t.Document, Value: DocumentMath.LineAmount(t.Quantity, l.UnitPrice, l.DiscountPercent)))).ToLookup(t => t.Document, t => t.Value);
        var ids = parts.Select(p => p.Key).ToList();
        var before = await db.Set<Document>().AsNoTracking().Where(d => ids.Contains(d.AppId) && (!issuedOnly || d.Phase == DocumentPhase.Issued))
            .Select(d => new
            {
                d.AppId,
                Discount = d.DiscountAmount ?? d.DiscountTotal,
                Countered = db.Set<Document>().Where(c => c.CounterOfAppId == d.AppId && c.Phase == DocumentPhase.Issued).Sum(c => c.DiscountAmount ?? c.DiscountTotal),
                Lines = db.Set<DocumentLine>().Count(l => l.DocumentId == d.Id && l.Kind == DocumentLineKind.Item && l.SourceLineAppId != null),
            })
            .ToListAsync(ct);

        // a document that has lines of other documents too (merged before that was refused) counts by the value of its lines from here
        var granted = 0m;
        ShareOf(() =>
        {
            var total = items.Sum(l => l.Amount);
            return granted = before.Sum(d => parts[d.AppId].Count() == d.Lines ? d.Discount + d.Countered : DiscountShare.ByValue(discount, parts[d.AppId].Sum(), total));
        });
        return (granted, before.Count);
    }

    /// <summary>
    /// The format a document takes from its buyer (<see cref="DocumentTypeDefinition.EInvoiceByContact"/>): with a Leitweg-ID the XRechnung, a business
    /// the format of the company (<see cref="EInvoiceFormats.DefaultFormatSetting"/>), a private person or nobody none.
    /// </summary>
    private EInvoiceFormat EInvoiceDefault(DocumentPartyDto? buyer, string? reference) =>
        EInvoiceDefaults.Of(buyer, reference, services.GetRequiredService<IKernelSettings>());
}

/// <summary>The one rule which e-invoice a buyer gets when nobody chose one (V-09), for the core and for the editor.</summary>
internal static class EInvoiceDefaults
{
    /// <summary>The format for <paramref name="buyer"/>; <paramref name="reference"/> is the Leitweg-ID of the document, else the buyer's own counts.</summary>
    public static EInvoiceFormat Of(DocumentPartyDto? buyer, string? reference, IKernelSettings settings) =>
        !string.IsNullOrWhiteSpace(reference) || !string.IsNullOrWhiteSpace(buyer?.BuyerReference) ? EInvoiceFormat.XRechnung
        : buyer is { IsBusiness: true } && Enum.TryParse<EInvoiceFormat>(settings.Get(EInvoiceFormats.DefaultFormatSetting), true, out var format) ? format
        : EInvoiceFormat.None;
}
