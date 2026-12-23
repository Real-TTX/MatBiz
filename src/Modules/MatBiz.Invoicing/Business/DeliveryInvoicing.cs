using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;

namespace MatBiz.Invoicing.Business;

/// <summary>A delivery note something can be billed of.</summary>
/// <param name="Id">The delivery note.</param>
/// <param name="Number">Its number.</param>
/// <param name="Date">Its date.</param>
public sealed record BillableDelivery(Guid Id, string? Number, DateOnly Date);

/// <summary>
/// "In Rechnung stellen" at a delivery note (W-02): an invoice draft with what was delivered, at the prices of the order; several delivery notes of the same
/// order go into one draft. What was billed once is not billed again, whether from the order or from its deliveries: the document core counts every line
/// against the delivery and against the order (drafts too), while it holds the whole chain.
/// </summary>
public sealed class DeliveryInvoicing(IBizHost host, IDocuments documents)
{
    /// <summary>The page of the choice (<c>?id=</c> the delivery note); a post to its handler <c>Start</c> makes the draft at once when there is nothing to choose.</summary>
    public const string Page = "/invoicing/Delivery";

    /// <summary>Nothing of the delivery notes is left to bill.</summary>
    public const string NothingToInvoice = "nothing_to_invoice";

    /// <summary>
    /// What an invoice can be made of beside the delivery note <paramref name="id"/>: itself first, then the other ones of its order, each issued and with
    /// something open. Empty when it has nothing open; only itself for whoever may not read orders.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>: no such delivery note.</exception>
    public async Task<IReadOnlyList<BillableDelivery>> ForAsync(Guid id, CancellationToken ct = default)
    {
        host.Actor.Demand(InvoicingModule.Write);
        var delivery = await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Delivery } found ? found : throw new BizException("not_found", "invoicing.Error.DeliveryNotFound");
        if (delivery.Phase != DocumentPhase.Issued || !await IsOpenAsync(id, ct))
        {
            return [];
        }

        var billable = new List<BillableDelivery> { new(id, delivery.Number, delivery.DocumentDate) };
        var order = (await documents.OriginsAsync([id], ct)).FirstOrDefault(o => o.TypeId == SalesDocuments.Order);
        if (order is null || !await ReadsAsync(SalesDocuments.Order, ct))
        {
            return billable;
        }

        foreach (var other in (await documents.ChainAsync(order.Id, ct)).Successors.Where(d => d.TypeId == SalesDocuments.Delivery && d.Phase == DocumentPhase.Issued && d.Id != id))
        {
            if (await IsOpenAsync(other.Id, ct))
            {
                billable.Add(new BillableDelivery(other.Id, other.Number, other.DocumentDate));
            }
        }

        return billable;
    }

    /// <summary>The draft of an invoice over everything still open of the delivery notes <paramref name="ids"/>.</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>nothing_to_invoice</c>: all of it is on invoices already, also on one made at
    /// this moment; <c>source_not_issued</c>; <c>sources_differ</c>: they are of different orders with different terms, or of one with a discount as an
    /// amount.</exception>
    public async Task<DocumentDto> CreateAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        host.Actor.Demand(InvoicingModule.Write);
        foreach (var id in ids)
        {
            _ = await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Delivery } ? true : throw new BizException("not_found", "invoicing.Error.DeliveryNotFound");
        }

        try
        {
            return await documents.CreateSuccessorAsync(new SuccessorInput(InvoicingDocuments.Invoice, ids), ct);
        }
        catch (BizException ex) when (ex.Code == "quantity_exceeds_open")
        {
            throw new BizException(NothingToInvoice, "invoicing.Error.NothingToInvoice");
        }
    }

    private async Task<bool> IsOpenAsync(Guid id, CancellationToken ct) =>
        (await documents.OpenQuantitiesAsync(id, InvoicingDocuments.Invoice, ct)).Any(q => q.Open != 0m);

    private async Task<bool> ReadsAsync(string type, CancellationToken ct) => (await documents.TypesAsync(ct)).Any(t => t.Id == type);
}

/// <summary>The button "In Rechnung stellen" at an issued delivery note, for whoever may write invoices, while something of it is not billed.</summary>
internal sealed class DeliveryInvoiceAction(IBizHost host, DeliveryInvoicing invoicing) : IRecordActions
{
    /// <summary>The key of the action.</summary>
    public const string Key = "invoicing.delivery";

    public string RecordType => SalesDocuments.Delivery;

    public async Task<IReadOnlyList<RecordActionDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        return host.Actor.Has(InvoicingModule.Write) && (await invoicing.ForAsync(record.Id, ct)).Count > 0
            ? [new RecordActionDto(Key, Text.In(host.Actor.Language, "invoicing.Action.FromDelivery"), InvoicingModule.InvoiceIcon, DeliveryInvoicing.Page + "?handler=Start&id=" + record.Id.ToString("D"), IsPost: true, Tone: RecordTone.Primary)]
            : [];
    }
}
