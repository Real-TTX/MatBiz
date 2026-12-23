using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Sales;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Sales.Business;

/// <summary>Which delivery notes <see cref="DeliveryService.ListAsync"/> gives.</summary>
/// <param name="Search">Words in number, customer, subject or reference.</param>
/// <param name="State">Only this state (<see cref="DeliveryStates"/>).</param>
/// <param name="ContactId">Only of this contact.</param>
/// <param name="From">Only dated on or after.</param>
/// <param name="To">Only dated on or before.</param>
/// <param name="OpenFor">Only issued ones with something open for this document type (an invoice); the right to read that type is needed.</param>
/// <param name="Page">The page.</param>
public sealed record DeliveryQuery(
    string? Search = null,
    string? State = null,
    Guid? ContactId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? OpenFor = null,
    PageQuery? Page = null);

/// <summary>
/// The delivery notes (W-02): made from an order in one or more parts, issued once, taken back by cancelling. They are documents of the core
/// (<see cref="SalesDocuments.Delivery"/>); this service is the one way from an order to them and gives them without the parts a delivery note does not
/// have (prices, tax, terms).
/// </summary>
public sealed class DeliveryService(IBizHost host, IDocuments documents, IDocumentOutput output)
{
    /// <summary>Everything of the order is on delivery notes already.</summary>
    public const string NothingOpen = "nothing_open";

    /// <summary>The order is done: nothing more is delivered from it.</summary>
    public const string OrderCompleted = "order_completed";

    private const string ExceedsOpen = "quantity_exceeds_open";

    /// <summary>A page of the delivery notes, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<DocumentPage> ListAsync(DeliveryQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        return documents.ListAsync(
            new DocumentQuery(SalesDocuments.Delivery, query.Search, query.State, ContactId: query.ContactId, From: query.From, To: query.To, Page: query.Page) { OpenFor = query.OpenFor }, ct);
    }

    /// <summary>The delivery note; null for no such one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<DeliveryDto?> GetAsync(Guid id, CancellationToken ct = default) =>
        await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Delivery } delivery ? await ViewAsync(delivery, ct) : null;

    /// <summary>
    /// A draft of a delivery note from the order <paramref name="orderId"/>, with <paramref name="lines"/> or everything that is still open. Asked twice
    /// at the same moment, the second one gets what the first one left.
    /// </summary>
    /// <param name="orderId">The order.</param>
    /// <param name="lines">Lines of the order and how much of each; null or empty for everything open.</param>
    /// <param name="id">The id the delivery note gets; null to let the core choose.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>: no such order; <c>source_not_issued</c>: it is not confirmed or cancelled;
    /// <c>order_completed</c>; <c>nothing_open</c>; <c>quantity_exceeds_open</c>: more than is open of a line, unless
    /// <see cref="SalesModule.DeliveryAllowOver"/> is on; <c>invalid</c>: a line that is none of the order, or an id that is taken.</exception>
    public async Task<DeliveryDto> CreateFromOrderAsync(Guid orderId, IReadOnlyList<SuccessorLineInput>? lines = null, Guid? id = null, CancellationToken ct = default)
    {
        host.Actor.Demand(SalesModule.DeliveriesWrite);
        if ((await OrderAsync(orderId, ct)).State == OrderStates.Completed)
        {
            throw new BizException(OrderCompleted, "sales.Error.OrderCompleted");
        }

        try
        {
            return await ViewAsync(await documents.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Delivery, [orderId], lines, id), ct), ct);
        }
        catch (BizException ex) when (ex.Code == ExceedsOpen && lines is not { Count: > 0 })
        {
            throw new BizException(NothingOpen, "sales.Error.NothingToDeliver");
        }
    }

    /// <summary>Changes a draft: its head and, when given, its lines (<see cref="DeliveryInput"/>).</summary>
    /// <param name="id">The delivery note.</param>
    /// <param name="input">What it shall be.</param>
    /// <param name="revision">The revision the caller saw; null takes the one of <paramref name="input"/>.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>document_issued</c>; <c>conflict</c>; <c>invalid</c>: an item line of its own.</exception>
    public async Task<DeliveryDto> UpdateAsync(Guid id, DeliveryInput input, long? revision = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var stored = await DeliveryAsync(id, ct);
        var before = DocumentInputs.From(stored);
        var changed = before with
        {
            DocumentDate = input.DocumentDate ?? before.DocumentDate,
            SupplyDate = input.DeliveryDate,
            SupplyDateTo = null,
            ShippingAddress = input.ShippingAddress ?? before.ShippingAddress,
            Reference = input.Reference,
            Subject = input.Subject,
            IntroText = input.IntroText,
            ClosingText = input.ClosingText,
            Language = input.Language ?? before.Language,
            Fields = FieldsOf(before.Fields, input),
            Lines = input.Lines is { } lines ? [.. lines.Select(l => LineOf(l, before.Lines ?? []))] : before.Lines,
        };
        return await ViewAsync(await documents.UpdateAsync(id, changed, revision ?? input.Revision, ct), ct);
    }

    /// <summary>Deletes a draft: its quantities are open on the order again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>document_issued</c>; <c>conflict</c>.</exception>
    public async Task DeleteDraftAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _ = await DeliveryAsync(id, ct);
        await documents.DeleteDraftAsync(id, revision, ct);
    }

    /// <summary>Issues a draft: number and content are fixed, the order moves on, and the stock hears of it (<see cref="SalesEvents.DeliveryIssued"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>action_not_allowed</c>; <c>conflict</c>; <c>document_problems</c>.</exception>
    public async Task<DeliveryDto> IssueAsync(Guid id, long? revision = null, CancellationToken ct = default) => await TakeAsync(id, DeliveryActions.Issue, revision, null, ct);

    /// <summary>Takes an issued delivery note back: its quantities are open on the order again (<see cref="SalesEvents.DeliveryCancelled"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>action_not_allowed</c>; <c>conflict</c>; <c>required</c>: no reason;
    /// <c>has_successors</c>: an invoice was issued from it.</exception>
    public async Task<DeliveryDto> CancelAsync(Guid id, string? reason, long? revision = null, CancellationToken ct = default) => await TakeAsync(id, DeliveryActions.Cancel, revision, reason, ct);

    /// <summary>What is ordered, delivered and open of every item line of the order.</summary>
    /// <exception cref="BizException"><c>forbidden</c> (the rights to read orders and delivery notes are needed); <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<OpenQuantityDto>> OpenQuantitiesAsync(Guid orderId, CancellationToken ct = default)
    {
        var order = await OrderAsync(orderId, ct);
        var open = (await documents.OpenQuantitiesAsync(orderId, SalesDocuments.Delivery, ct)).ToDictionary(q => q.LineId);
        return
        [
            .. order.Lines.Where(l => open.ContainsKey(l.Id)).Select(l => new OpenQuantityDto
            {
                OrderLineId = l.Id,
                Position = l.Position,
                ItemId = l.ItemId,
                ItemNumber = l.ItemNumber,
                Name = l.Name,
                Unit = l.Unit,
                Ordered = l.Quantity,
                Delivered = open[l.Id].Taken,
                Drafted = open[l.Id].Drafted,
                Open = open[l.Id].Open,
            }),
        ];
    }

    /// <summary>The paper: a draft drawn fresh, an issued one as it was stored.</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>.</exception>
    public async Task<DocumentFile> PdfAsync(Guid id, CancellationToken ct = default)
    {
        _ = await DeliveryAsync(id, ct);
        return await output.PdfAsync(id, ct);
    }

    private async Task<DeliveryDto> TakeAsync(Guid id, string action, long? revision, string? reason, CancellationToken ct)
    {
        _ = await DeliveryAsync(id, ct);
        return await ViewAsync(await documents.TransitionAsync(id, action, revision, reason, ct), ct);
    }

    private async Task<DocumentDto> DeliveryAsync(Guid id, CancellationToken ct) =>
        await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Delivery } delivery ? delivery : throw new BizException("not_found", "sales.Error.DeliveryNotFound");

    private async Task<DocumentDto> OrderAsync(Guid id, CancellationToken ct) =>
        await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Order } order ? order : throw new BizException("not_found", "sales.Error.OrderNotFound");

    private async Task<DeliveryDto> ViewAsync(DocumentDto delivery, CancellationToken ct)
    {
        // which order it is of says the paper to the customer; here only whoever may read orders learns it
        var order = host.Actor.Has(SalesModule.OrdersRead) ? (await documents.OriginsAsync([delivery.Id], ct)).FirstOrDefault(o => o.TypeId == SalesDocuments.Order) : null;
        return new DeliveryDto
        {
            Id = delivery.Id,
            Number = delivery.Number,
            State = delivery.State,
            StateLabel = delivery.StateLabel,
            StateReason = delivery.StateReason,
            Phase = delivery.Phase,
            DocumentDate = delivery.DocumentDate,
            DeliveryDate = delivery.SupplyDate,
            OrderId = order?.Id,
            OrderNumber = order?.Number,
            ContactId = delivery.ContactId,
            ContactNumber = delivery.Contact?.Number,
            ContactName = delivery.Contact?.Name,
            ShippingAddress = delivery.ShippingAddress,
            ShippingMethod = TextOf(delivery, SalesDocuments.ShippingMethod),
            TrackingNumber = TextOf(delivery, SalesDocuments.TrackingNumber),
            Packages = NumberOf(delivery, SalesDocuments.Packages),
            Weight = NumberOf(delivery, SalesDocuments.Weight),
            Reference = delivery.Reference,
            Subject = delivery.Subject,
            IntroText = delivery.IntroText,
            ClosingText = delivery.ClosingText,
            Language = delivery.Language,
            Lines =
            [
                .. delivery.Lines.Select(l => new DeliveryLineDto
                {
                    Id = l.Id,
                    Position = l.Position,
                    Kind = l.Kind,
                    OrderLineId = order is null ? null : l.SourceLineId,
                    ItemId = l.ItemId,
                    ItemNumber = l.ItemNumber,
                    Name = l.Name,
                    Description = l.Description,
                    Quantity = l.Quantity,
                    Unit = l.Unit,
                }),
            ],
            Problems = delivery.Problems,
            Actions = delivery.Actions,
            IssuedAt = delivery.IssuedAt,
            Revision = delivery.Revision,
            Created = delivery.Created,
            Updated = delivery.Updated,
        };
    }

    /// <summary>A line as a client sends it: a stored one with what it changes, else a line of text (an item line of its own is refused by the core).</summary>
    private static DocumentLineInput LineOf(DeliveryLineInput line, IReadOnlyList<DocumentLineInput> stored)
    {
        if (stored.FirstOrDefault(l => l.Id is not null && l.Id == line.Id) is not { } known)
        {
            return new DocumentLineInput
            {
                Id = line.Id,
                Kind = line.Quantity is null ? DocumentLineKind.Text : DocumentLineKind.Item,
                Name = line.Name ?? string.Empty,
                Description = line.Description,
                Quantity = line.Quantity ?? 0m,
            };
        }

        return known with { Quantity = line.Quantity ?? known.Quantity, Name = line.Name ?? known.Name, Description = line.Description ?? known.Description };
    }

    private static Dictionary<string, JsonElement> FieldsOf(IReadOnlyDictionary<string, JsonElement>? before, DeliveryInput input)
    {
        var fields = new Dictionary<string, JsonElement>(before ?? new Dictionary<string, JsonElement>(), StringComparer.Ordinal);
        Set(SalesDocuments.ShippingMethod, input.ShippingMethod);
        Set(SalesDocuments.TrackingNumber, input.TrackingNumber);
        Set(SalesDocuments.Packages, input.Packages);
        Set(SalesDocuments.Weight, input.Weight);
        return fields;

        void Set<T>(string key, T? value)
        {
            if (value is null || value is string { Length: 0 })
            {
                fields.Remove(key);
            }
            else
            {
                fields[key] = JsonSerializer.SerializeToElement(value);
            }
        }
    }

    internal static string? TextOf(DocumentDto document, string key) =>
        document.Fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static decimal? NumberOf(DocumentDto document, string key) =>
        document.Fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) ? number : null;
}
