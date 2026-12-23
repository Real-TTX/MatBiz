using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Sales;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Sales;
using MatBiz.Sales.Business;
using MatBiz.Web.Hosting;
using MatBiz.Web.Records;
using MatUi.Razor;
using Microsoft.AspNetCore.Mvc;

namespace MatBiz.Web.Areas.Sales.Pages;

/// <summary>
/// The tab "Lieferungen" of an order (<c>/sales/OrderDeliveries?id=</c>, W-02): what is ordered, delivered and open of every line, its delivery notes and the
/// button "Lieferschein anlegen", while something is open. 404 for an order the one who acts does not see.
/// </summary>
[RequireRight(SalesModule.DeliveriesRead)]
public sealed class OrderDeliveriesModel(DeliveryService deliveries, IDocuments documents, IRecordLinks links, IRecordContributions contributions, IBizHost host) : UiPageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    public RecordHeadModel Head { get; private set; } = null!;

    /// <summary>The lines of the order.</summary>
    public IReadOnlyList<OpenQuantityDto> Lines { get; private set; } = [];

    /// <summary>The delivery notes of the order, the oldest first.</summary>
    public IReadOnlyList<DocumentChainItem> Deliveries { get; private set; } = [];

    /// <summary>The names of the states of a delivery note.</summary>
    public IReadOnlyDictionary<string, DocumentStateDto> States { get; private set; } = new Dictionary<string, DocumentStateDto>();

    /// <summary>Whether "Lieferschein anlegen" is offered: something is open, the order is not completed, the person may write.</summary>
    public bool CanCreate { get; private set; }

    public bool CanWrite { get; private set; }

    public string Language => BizLanguages.Normalize(host.Actor.Language);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct) => await LoadAsync(ct) ? Page() : NotFound();

    /// <summary>Makes a draft with everything that is open and opens it.</summary>
    public async Task<IActionResult> OnPostCreateAsync(CancellationToken ct)
    {
        try
        {
            var delivery = await deliveries.CreateFromOrderAsync(Id, ct: ct);
            Flash(Text.In(Language, "sales.Delivery.Made"));
            return Redirect("/sales/Deliveries/Edit?id=" + delivery.Id);
        }
        catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }
        catch (BizException ex)
        {
            AddError(null, Text.In(Language, ex.TextKey, [.. ex.Args]));
            return await LoadAsync(ct) ? Page() : NotFound();
        }
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (await RecordView.HeadAsync(links, contributions, new RecordRef(SalesDocuments.Order, Id), "sales.deliveries", ct) is not { } head
            || await documents.GetAsync(Id, ct) is not { TypeId: SalesDocuments.Order } order)
        {
            return false;
        }

        Head = head;
        Lines = await deliveries.OpenQuantitiesAsync(Id, ct);
        Deliveries = [.. (await documents.ChainAsync(Id, ct)).Successors.Where(d => d.TypeId == SalesDocuments.Delivery).OrderBy(d => d.DocumentDate).ThenBy(d => d.Number is null).ThenBy(d => d.Number, StringComparer.Ordinal)];
        var type = (await documents.TypesAsync(ct)).First(t => t.Id == SalesDocuments.Delivery);
        States = type.States.ToDictionary(s => s.Key);
        CanWrite = type.CanWrite;
        CanCreate = type.CanWrite && order.Phase == Domain.Documents.DocumentPhase.Issued && order.State != OrderStates.Completed && Lines.Any(l => l.Open != 0m);
        return true;
    }
}
