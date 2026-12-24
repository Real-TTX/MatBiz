using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Stock;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Texts;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// The goods receipts (W-03): documents of the core (<see cref="PurchasingDocuments.Receipt"/>) made from an order in one or more parts, booked once, taken
/// back with a reason. Whoever may only book goods in (<see cref="PurchasingRights.Receive"/>) works with orders through this service: it reads them in
/// their place and gives no price.
/// </summary>
public sealed class ReceiptService
{
    /// <summary>Everything of the order is here, or on a draft of a goods receipt.</summary>
    public const string NothingOpen = "nothing_open";

    /// <summary>The order is a draft, cancelled or complete: no goods are expected.</summary>
    public const string NotOrdered = "order_not_open";

    private const string ExceedsOpen = "quantity_exceeds_open";

    private static readonly string[] Expecting = [PurchaseOrderStates.Ordered, PurchaseOrderStates.PartiallyReceived];

    private readonly PurchasingContext _context;

    internal ReceiptService(PurchasingContext context) => _context = context;

    /// <summary>Whether the one who acts books goods in.</summary>
    public bool CanReceive => _context.Actor.Has(PurchasingRights.Receive);

    /// <summary>The orders whose goods are expected, the one expected first before; those without a day last.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ExpectedOrderDto>> ExpectedAsync(CancellationToken ct = default)
    {
        DemandReader();
        IReadOnlyList<DocumentOpenLine> lines;
        using (_context.ReadOrders())
        {
            lines = await _context.Documents.OpenLinesAsync(new OpenLinesQuery(PurchasingDocuments.Order, PurchasingDocuments.Receipt, Expecting), ct);
        }

        var today = await _context.TodayAsync(ct);
        return
        [
            .. lines.GroupBy(l => l.DocumentId).Select(g =>
            {
                var order = g.First();
                var expected = PurchaseReader.Day(order.Fields, PurchasingDocuments.ExpectedDate);
                return new ExpectedOrderDto
                {
                    OrderId = order.DocumentId,
                    Number = order.Number,
                    SupplierId = order.ContactId,
                    SupplierName = order.ContactName,
                    OrderDate = order.DocumentDate,
                    State = order.State,
                    StateLabel = LabelOf(order.State),
                    ExpectedDate = expected,
                    IsLate = expected < today,
                    Lines =
                    [
                        .. g.Select(l => new OpenLineDto
                        {
                            OrderLineId = l.LineId,
                            Position = l.Position,
                            ItemId = l.ItemId,
                            ItemNumber = l.ItemNumber,
                            SupplierSku = PurchaseReader.TextOf(l.LineFields, PurchasingDocuments.SupplierSku),
                            Name = l.Name,
                            Unit = l.Unit,
                            Ordered = l.Quantity,
                            Received = l.Taken,
                            Drafted = l.Drafted,
                            Open = l.Open,
                        }),
                    ],
                };
            }).OrderBy(o => o.ExpectedDate ?? DateOnly.MaxValue).ThenBy(o => o.Number, StringComparer.Ordinal),
        ];
    }

    /// <summary>What is ordered, received and open of an order; null for no such order. A cancelled one has nothing open.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ExpectedOrderDto?> OpenAsync(Guid orderId, CancellationToken ct = default)
    {
        DemandReader();
        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(orderId, ct) is not { TypeId: PurchasingDocuments.Order } order)
        {
            return null;
        }

        var open = (await _context.Documents.OpenQuantitiesAsync(orderId, PurchasingDocuments.Receipt, ct)).ToDictionary(q => q.LineId);
        var expected = PurchaseReader.Day(order.Fields, PurchasingDocuments.ExpectedDate);
        var expects = Expecting.Contains(order.State);
        return new ExpectedOrderDto
        {
            OrderId = order.Id,
            Number = order.Number,
            SupplierId = order.ContactId,
            SupplierName = order.Contact?.Name,
            OrderDate = order.DocumentDate,
            State = order.State,
            StateLabel = LabelOf(order.State),
            ExpectedDate = expected,
            IsLate = expects && expected < await _context.TodayAsync(ct),
            Lines =
            [
                .. order.Lines.Where(l => open.ContainsKey(l.Id)).Select(l => new OpenLineDto
                {
                    OrderLineId = l.Id,
                    Position = l.Position,
                    ItemId = l.ItemId,
                    ItemNumber = l.ItemNumber,
                    SupplierSku = PurchaseReader.TextOf(l.Fields, PurchasingDocuments.SupplierSku),
                    Name = l.Name,
                    Unit = l.Unit,
                    Ordered = l.Quantity,
                    Received = open[l.Id].Taken,
                    Drafted = open[l.Id].Drafted,
                    Open = expects ? open[l.Id].Open : 0m,
                }),
            ],
        };
    }

    /// <summary>The goods receipts of an order, the oldest first; empty for no such order.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<ReceiptDto>> ListAsync(Guid orderId, CancellationToken ct = default)
    {
        DemandReader();
        var acts = CanReceive;
        using var read = _context.ReadOrders();
        if (await _context.Documents.GetAsync(orderId, ct) is not { TypeId: PurchasingDocuments.Order })
        {
            return [];
        }

        var found = new List<ReceiptDto>();
        foreach (var receipt in (await _context.Documents.ChainAsync(orderId, ct)).Successors.Where(d => d.TypeId == PurchasingDocuments.Receipt))
        {
            if (await _context.Documents.GetAsync(receipt.Id, ct) is { } document)
            {
                found.Add(await ViewAsync(document, ct, acts));
            }
        }

        return [.. found.OrderBy(r => r.Created)];
    }

    /// <summary>The goods receipt; null for no such one.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<ReceiptDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        DemandReader();
        var acts = CanReceive;
        using var read = _context.ReadOrders();
        return await FindAsync(id, ct) is { } receipt ? await ViewAsync(receipt, ct, acts) : null;
    }

    /// <summary>
    /// A draft with <see cref="ReceiptInput.Lines"/> or everything that is still open. Asked twice at the same moment, the second one gets what the first
    /// one left.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>order_not_open</c>; <c>nothing_open</c>; <c>quantity_exceeds_open</c>: more than
    /// is open of a line, unless <see cref="PurchasingModule.AllowOverDelivery"/> is on; <c>invalid</c>.</exception>
    public async Task<ReceiptDto> CreateDraftAsync(Guid orderId, ReceiptInput? input = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.Receive);
        using var read = _context.ReadOrders();
        return await ViewAsync(await DraftAsync(orderId, input ?? new ReceiptInput(), ct), ct);
    }

    /// <summary>
    /// Books in what came of an order, in one call: the order moves on and the stock hears of it (<see cref="PurchasingEvents.GoodsReceived"/>). Sent twice
    /// with the same <see cref="ReceiptInput.Id"/>, it is booked once.
    /// </summary>
    /// <exception cref="BizException">As <see cref="CreateDraftAsync"/>; <c>document_problems</c>: something has to be put right first. Then nothing is left behind.</exception>
    public async Task<ReceiptDto> ReceiveAsync(Guid orderId, ReceiptInput? input = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.Receive);
        input ??= new ReceiptInput();
        using var read = _context.ReadOrders();
        if (input.Id is { } known && await FindAsync(known, ct) is { } before)
        {
            if (await OrderOfAsync(known, ct) is not { } order || order.Id != orderId)
            {
                throw new BizException("not_found", "purchasing.Error.ReceiptNotFound");
            }

            // the answer of the first call got lost, or it was cut off before the booking
            return await ViewAsync(before.Phase == DocumentPhase.Draft ? await BookAsync(before, ct) : before, ct);
        }

        await RequireBookableAsync(input, ct);
        var draft = await DraftAsync(orderId, input, ct);
        try
        {
            return await ViewAsync(await BookAsync(draft, ct), ct);
        }
        catch (BizException)
        {
            // nobody asked for a draft: its quantities would be missing for the next attempt
            try
            {
                await _context.Documents.DeleteDraftAsync(draft.Id, null, CancellationToken.None);
            }
            catch (BizException)
            {
                // somebody booked or deleted it meanwhile
            }

            throw;
        }
    }

    /// <summary>Takes a booked goods receipt back: its quantities are open on the order again, and the stock takes the goods out (<see cref="PurchasingEvents.GoodsReversed"/>).</summary>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>; <c>action_not_allowed</c>; <c>conflict</c>; <c>required</c>: no reason.</exception>
    public async Task<ReceiptDto> ReverseAsync(Guid id, string? reason, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.Receive);
        using var read = _context.ReadOrders();
        _ = await FindAsync(id, ct) ?? throw new BizException("not_found", "purchasing.Error.ReceiptNotFound");
        return await ViewAsync(await _context.Documents.TransitionAsync(id, ReceiptActions.Reverse, revision, reason, ct), ct);
    }

    /// <summary>
    /// The currency of an order whose goods go into the stock without a value, because MatBiz knows no rate for it; null for one in the currency of the
    /// company and without the module stock. The currency is no price: whoever books goods in learns why they have no value.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<string?> CurrencyWithoutCostAsync(Guid orderId, CancellationToken ct = default)
    {
        DemandReader();
        using var read = _context.ReadOrders();
        return _context.Stock.Available && await _context.Documents.GetAsync(orderId, ct) is { TypeId: PurchasingDocuments.Order } order
            && !string.Equals(order.Currency, await _context.CurrencyAsync(ct), StringComparison.OrdinalIgnoreCase)
                ? order.Currency
                : null;
    }

    /// <summary>The locations goods can go to; empty without the module stock.</summary>
    public async Task<IReadOnlyList<LocationDto>> LocationsAsync(CancellationToken ct = default) =>
        _context.Stock is { Available: true } stock ? [.. (await stock.LocationsAsync(ct)).Where(l => l.IsActive)] : [];

    private void DemandReader()
    {
        if (!_context.Actor.Has(PurchasingRights.Read))
        {
            _context.Actor.Demand(PurchasingRights.Receive);
        }

        _ = _context.Company;
    }

    private async Task<DocumentDto?> FindAsync(Guid id, CancellationToken ct) =>
        await _context.Documents.GetAsync(id, ct) is { TypeId: PurchasingDocuments.Receipt } receipt ? receipt : null;

    private async Task<DocumentOrigin?> OrderOfAsync(Guid receiptId, CancellationToken ct) =>
        (await _context.Documents.OriginsAsync([receiptId], ct)).FirstOrDefault(o => o.TypeId == PurchasingDocuments.Order);

    private Task<DocumentDto> BookAsync(DocumentDto draft, CancellationToken ct) =>
        _context.Documents.TransitionAsync(draft.Id, ReceiptActions.Book, draft.Revision, ct: ct);

    private async Task<DocumentDto> DraftAsync(Guid orderId, ReceiptInput input, CancellationToken ct)
    {
        var order = await _context.Documents.GetAsync(orderId, ct) is { TypeId: PurchasingDocuments.Order } found
            ? found
            : throw new BizException("not_found", "purchasing.Error.OrderNotFound");
        var over = order.State == PurchaseOrderStates.Received && _context.Settings.GetBool(PurchasingModule.AllowOverDelivery) && input.Lines is { Count: > 0 };
        if (!Expecting.Contains(order.State) && !over)
        {
            throw order.State == PurchaseOrderStates.Received
                ? new BizException(NothingOpen, "purchasing.Error.NothingOpen")
                : new BizException(NotOrdered, "purchasing.Error.NotOrdered");
        }

        if (input.Lines?.FirstOrDefault(l => l.Quantity < 0m) is not null)
        {
            throw PurchasingError.Of("invalid", "purchasing.Problem.Negative", nameof(ReceiptInput.Lines));
        }

        List<SuccessorLineInput>? lines = input.Lines is { Count: > 0 } given ? [.. given.Where(l => l.Quantity > 0m).Select(l => new SuccessorLineInput(l.OrderLineId, l.Quantity))] : null;
        if (lines is { Count: 0 })
        {
            throw PurchasingError.Of("invalid", "purchasing.Problem.NothingReceived", nameof(ReceiptInput.Lines));
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(input.DeliveryNote))
        {
            fields[PurchasingDocuments.DeliveryNote] = JsonSerializer.SerializeToElement(input.DeliveryNote.Trim());
        }

        if (input.LocationId is { } location)
        {
            fields[PurchasingDocuments.Location] = JsonSerializer.SerializeToElement(location.ToString("D"));
        }

        try
        {
            // saved once with all of it: a call that is cut off leaves no draft that would be booked with another day or place
            return await _context.Documents.CreateSuccessorAsync(new SuccessorInput(PurchasingDocuments.Receipt, [orderId], lines, input.Id, input.ReceiptDate, fields), ct);
        }
        catch (BizException ex) when (ex.Code == ExceedsOpen && lines is null)
        {
            throw new BizException(NothingOpen, "purchasing.Error.NothingOpen");
        }
    }

    /// <summary>
    /// What would refuse the booking is said before there is a draft: a draft that is thrown away keeps the id the client chose, and the same call, put
    /// right, could not use it again. The rules are those of <see cref="PurchasingValidator"/>.
    /// </summary>
    private async Task RequireBookableAsync(ReceiptInput input, CancellationToken ct)
    {
        if (input.ReceiptDate is { } day && day > await _context.TodayAsync(ct))
        {
            throw PurchasingError.Of(PurchasingValidator.DateInFuture, "purchasing.Problem.FutureDate", nameof(ReceiptInput.ReceiptDate));
        }

        if (input.LocationId is { } location && _context.Stock.Available && (await LocationsAsync(ct)).All(l => l.Id != location))
        {
            throw PurchasingError.Of(PurchasingValidator.LocationUnknown, "purchasing.Problem.LocationUnknown", nameof(ReceiptInput.LocationId));
        }

        if (input.DeliveryNote?.Trim().Length > PurchasingValidator.FieldLength)
        {
            throw PurchasingError.Of(PurchasingValidator.FieldTooLong, "purchasing.Problem.TextTooLong", nameof(ReceiptInput.DeliveryNote), PurchasingValidator.FieldLength);
        }
    }

    private string LabelOf(string state) => Text.In(_context.Actor.Language, PurchasingModule.StateKey(PurchasingDocuments.Order, state));

    /// <summary>The goods receipt without prices; <paramref name="acts"/>: whether the one who asked may book (the caller reads in a stronger place).</summary>
    private async Task<ReceiptDto> ViewAsync(DocumentDto receipt, CancellationToken ct, bool acts = true)
    {
        var order = await OrderOfAsync(receipt.Id, ct);
        var location = PurchasingHandler.LocationOf(receipt);
        return new ReceiptDto
        {
            Id = receipt.Id,
            Number = receipt.Number,
            State = receipt.State,
            StateLabel = receipt.StateLabel,
            StateReason = receipt.StateReason,
            Phase = receipt.Phase,
            ReceiptDate = receipt.SupplyDate,
            OrderId = order?.Id,
            OrderNumber = order?.Number,
            SupplierId = receipt.ContactId,
            SupplierNumber = receipt.Contact?.Number,
            SupplierName = receipt.Contact?.Name,
            DeliveryNote = PurchaseReader.TextOf(receipt.Fields, PurchasingDocuments.DeliveryNote),
            LocationId = location,
            LocationName = location is { } id && _context.Stock is { Available: true } stock ? (await stock.LocationsAsync(ct)).FirstOrDefault(l => l.Id == id)?.Name : null,
            Lines =
            [
                .. receipt.Lines.Select(l => new ReceiptLineDto
                {
                    Id = l.Id,
                    Position = l.Position,
                    Kind = l.Kind,
                    OrderLineId = l.SourceLineId,
                    ItemId = l.ItemId,
                    ItemNumber = l.ItemNumber,
                    Name = l.Name,
                    Quantity = l.Quantity,
                    Unit = l.Unit,
                }),
            ],
            Problems = receipt.Problems,
            Actions = acts ? receipt.Actions : [],
            BookedAt = receipt.IssuedAt,
            Revision = receipt.Revision,
            Created = receipt.Created,
            Updated = receipt.Updated,
        };
    }
}
