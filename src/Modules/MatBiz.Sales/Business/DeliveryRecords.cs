using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;

namespace MatBiz.Sales.Business;

/// <summary>The paper of a delivery note (W-02): the customer signs that the goods arrived.</summary>
internal sealed class DeliveryPaper : IPrintCustomizer
{
    public string TypeId => SalesDocuments.Delivery;

    public PrintDocument Customize(DocumentDto document, PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(print);
        var language = BizLanguages.Normalize(document.Language);
        return print with
        {
            // whoever packs and whoever unpacks looks for the item, not for a service
            LinesTitle = Text.In(language, "sales.Paper.Item"),
            ShowItemNumbers = true,
            SignatureTitle = Text.In(language, "sales.Paper.Received"),
            SignatureFields = [Text.In(language, "sales.Paper.Date"), Text.In(language, "sales.Paper.Signature")],
        };
    }
}

/// <summary>The delivery notes for the search, for links and for reference fields.</summary>
internal sealed class DeliverySource(IBizHost host, IDocuments documents)
    : SalesDocumentSource(host, documents, SalesDocuments.Delivery, SalesModule.DeliveriesRead, "sales.Record.DeliveryTitle", SalesModule.DeliveryIcon);

/// <summary>The files at a delivery note (the signed paper).</summary>
internal sealed class DeliveryAttachments(IBizHost host, IDocuments documents)
    : SalesAttachments(host, documents, SalesDocuments.Delivery, SalesModule.DeliveriesRead, SalesModule.DeliveriesWrite);

/// <summary>
/// The tab "Lieferungen" at an order (W-02), with the number of its delivery notes, for whoever may read them. An order that is still open has none and
/// gets none.
/// </summary>
internal sealed class OrderDeliveriesTab(IBizHost host, IDocuments documents) : IRecordTabs
{
    /// <summary>The key of the tab.</summary>
    public const string Key = "sales.deliveries";

    /// <summary>The page of the tab (<c>?id=</c> the order).</summary>
    public const string Page = "/sales/OrderDeliveries";

    public string RecordType => SalesDocuments.Order;

    public async Task<IReadOnlyList<RecordTabDto>> ForAsync(RecordRef record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);
        var actor = host.Actor;
        if (!actor.Has(SalesModule.DeliveriesRead) || !actor.Has(SalesModule.OrdersRead)
            || await documents.GetAsync(record.Id, ct) is not { TypeId: SalesDocuments.Order } order || order.IssuedAt is null)
        {
            return [];
        }

        var count = (await documents.ChainAsync(record.Id, ct)).Successors.Count(d => d.TypeId == SalesDocuments.Delivery && d.Phase != DocumentPhase.Cancelled);
        return [new RecordTabDto(Key, Text.In(actor.Language, "sales.Tab.Deliveries"), SalesModule.DeliveryIcon, Page + "?id=" + record.Id.ToString("D"), count == 0 ? null : count)];
    }
}
