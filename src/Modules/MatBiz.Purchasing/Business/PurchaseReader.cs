using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// <see cref="IPurchaseReader"/> while the module is on (the kernel resolves it per call, <c>Provides</c> in the manifest). What is on its way comes from
/// the orders of the core and what their goods receipts took.
/// </summary>
internal sealed class PurchaseReader(PurchasingContext context, ConditionService conditions) : IPurchaseReader
{
    private static readonly string[] Expecting = [PurchaseOrderStates.Draft, PurchaseOrderStates.Ordered, PurchaseOrderStates.PartiallyReceived];

    public bool Available => true;

    public async Task<IReadOnlyList<OnOrderDto>> OnOrderAsync(IReadOnlyCollection<Guid>? itemIds = null, CancellationToken ct = default)
    {
        if (context.Actor.CompanyId is null)
        {
            return [];
        }

        var names = context.Actor.Has(PurchasingRights.Read);
        IReadOnlyList<DocumentOpenLine> lines;
        using (context.ReadOrders())
        {
            lines = await context.Documents.OpenLinesAsync(new OpenLinesQuery(PurchasingDocuments.Order, PurchasingDocuments.Receipt, Expecting, itemIds), ct);
        }

        return
        [
            .. lines.Where(l => l.ItemId is not null).GroupBy(l => l.ItemId!.Value).Select(item =>
            {
                var ordered = item.Where(l => l.Phase == DocumentPhase.Issued).Select(l => (Line: l, Missing: Missing(l))).Where(l => l.Missing > 0m).ToList();
                return new OnOrderDto
                {
                    ItemId = item.Key,
                    Ordered = ordered.Sum(l => l.Missing),
                    Drafted = item.Where(l => l.Phase == DocumentPhase.Draft).Sum(l => Math.Max(0m, l.Quantity)),
                    Orders = names
                        ?
                        [
                            .. ordered.GroupBy(l => l.Line.DocumentId)
                                .Select(g => new OnOrderSourceDto(g.Key, g.First().Line.Number, g.Sum(l => l.Missing), Day(g.First().Line.Fields, PurchasingDocuments.ExpectedDate)))
                                .OrderBy(o => o.ExpectedDate ?? DateOnly.MaxValue).ThenBy(o => o.Number, StringComparer.Ordinal),
                        ]
                        : [],
                };
            }).Where(o => o.Ordered > 0m || o.Drafted > 0m),
        ];
    }

    public async Task<SupplierConditionDto?> PreferredSourceAsync(Guid itemId, CancellationToken ct = default) =>
        context.Actor.CompanyId is not null && context.Actor.Has(PurchasingRights.Read) ? (await conditions.SourcesAsync(itemId, ct)).FirstOrDefault(c => c.IsPreferred) : null;

    public async Task<ReorderProposalDto?> ProposalAsync(CancellationToken ct = default) =>
        context.Actor.CompanyId is not null && context.Actor.Has(PurchasingRights.Read) && context.Stock.Available ? await new ReorderService(context, conditions, this).ProposeAsync(ct) : null;

    public async Task<SupplierProfileDto?> SupplierAsync(Guid supplierId, CancellationToken ct = default) =>
        context.Actor.CompanyId is not null && context.Actor.Has(PurchasingRights.Read) ? await conditions.StoredProfileAsync(supplierId, ct) : null;

    /// <summary>What has not come yet of a line of a placed order: a draft of a goods receipt has not come either.</summary>
    internal static decimal Missing(DocumentOpenLine line) => Math.Max(0m, line.Quantity - line.Taken);

    /// <summary>A day in the fields of a document; null for none.</summary>
    internal static DateOnly? Day(IReadOnlyDictionary<string, JsonElement> fields, string key) =>
        fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String
        && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : null;

    /// <summary>A text in the fields of a document or a line; null for none.</summary>
    internal static string? TextOf(IReadOnlyDictionary<string, JsonElement> fields, string key) =>
        fields.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
}

/// <summary>An item or a contact was deleted (K-07), as the system of the company: its conditions go too, else an item could have a preferred supplier nobody sees.</summary>
internal sealed class GoneHandler(ConditionService conditions) : IEventHandler
{
    /// <summary>What the deletions of both modules say.</summary>
    private sealed record Gone(Guid AppId);

    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<Gone>(BizJson.Options) is { } gone && gone.AppId != Guid.Empty)
        {
            var isItem = envelope.Type == PurchasingModule.ItemDeletedEvent;
            await conditions.ForgetAsync(isItem ? null : gone.AppId, isItem ? gone.AppId : null, ct);
        }
    }
}
