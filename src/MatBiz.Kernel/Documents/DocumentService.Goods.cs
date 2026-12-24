using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Kernel.Documents;

/// <summary>
/// What a document needs that moves goods and shows no prices (W-02): the settings of its type, what stays that of the document before, the prices that
/// never leave the core, the state of the document before, and the search for documents with something open.
/// </summary>
internal sealed partial class DocumentService
{
    /// <summary>The type with what the company set for it.</summary>
    private DocumentTypeDefinition Settled(DocumentTypeDefinition type) => DocumentTypeSettings.Settle(type, host, services);

    /// <summary>Those of <paramref name="typeIds"/> that show no prices.</summary>
    private List<string> Unpriced(IEnumerable<string> typeIds) => [.. typeIds.Where(id => types.Find(id)?.Definition.ShowPrices == false)];

    /// <summary>
    /// What a person cannot change of a document whose type shows no prices, for they do not see it: currency, price mode, tax, discounts and terms, and the
    /// price of every line. A line that is new has none. On a type that is only made from another document the buyer and what a line stands for (item,
    /// number, unit) stay too, else the bill, the stock and the open quantity would speak of something else than the order.
    /// </summary>
    private static DocumentInput AsStored(Document document, DocumentInput input, DocumentTypeDefinition type)
    {
        var stored = document.Lines.ToDictionary(l => l.AppId);
        if (type.OnlyFromSource)
        {
            // the second use of an id is a line of its own, and there is none here
            var seen = new HashSet<Guid>();
            foreach (var line in input.Lines ?? [])
            {
                var known = line.Id is { } id && seen.Add(id) && stored.TryGetValue(id, out var here) ? here : null;
                Check(known is null ? line.Kind == DocumentLineKind.Text : known.Kind == line.Kind, nameof(DocumentInput.Lines), "doc.Error.OnlyFromSource");
            }

            input = input with
            {
                ContactId = document.ContactAppId,
                Contact = Read<DocumentPartyDto>(document.Contact),
                BillingAddress = Read<DocumentAddressDto>(document.BillingAddress),
                BuyerReference = document.BuyerReference,
                Lines =
                [
                    .. (input.Lines ?? []).Select(l => l.Id is { } id && stored.TryGetValue(id, out var line)
                        ? l with { ItemId = line.ItemAppId, ItemNumber = line.ItemNumber, Unit = line.Unit }
                        : l),
                ],
            };
        }

        return type.ShowPrices ? input : input with
        {
            Currency = document.Id == 0 ? null : document.Currency,
            PriceMode = document.PriceMode,
            TaxCase = document.TaxCase,
            ExemptionReason = document.ExemptionReason,
            DiscountPercent = document.DiscountPercent,
            DiscountAmount = document.DiscountAmount,
            DiscountLabel = document.DiscountLabel,
            PaymentTermDays = document.PaymentTermDays,
            CashDiscountPercent = document.CashDiscountPercent,
            CashDiscountDays = document.CashDiscountDays,
            Lines =
            [
                .. (input.Lines ?? []).Select(l => l.Id is { } id && stored.TryGetValue(id, out var line)
                    ? l with { UnitPrice = line.UnitPrice, DiscountPercent = line.DiscountPercent, TaxCase = line.TaxCaseOwn ? line.TaxCase : null, RateClass = line.RateClass }
                    : l with { UnitPrice = 0m, DiscountPercent = 0m, TaxCase = null, RateClass = null }),
            ],
        };
    }

    /// <summary>
    /// The discount as an amount on a draft nobody sees prices on: the share of the pieces it has now, not of those it was made with. The person who
    /// changes a quantity cannot see it, let alone mend it, and the bill takes it from here.
    /// </summary>
    private async Task ShareDiscountAsync(Document document, DocumentTypeDefinition type, CancellationToken ct)
    {
        var own = document.Lines.Where(l => l.Kind == DocumentLineKind.Item && l.SourceLineAppId is not null).ToList();
        var from = own.Select(l => l.SourceLineAppId!.Value).Distinct().ToList();
        var sources = from.Count == 0 ? [] : await db.Set<Document>().AsNoTracking().Include(d => d.Lines)
            .Where(d => d.DiscountAmount != null && d.Lines.Any(l => from.Contains(l.AppId)))
            .Take(2)
            .ToListAsync(ct);
        if (sources is not [var source])
        {
            return;
        }

        var ledger = await LedgerAsync(source.Lines.Where(l => l.Kind == DocumentLineKind.Item).Select(l => l.AppId), type.Id, document.AppId, ct);
        document.DiscountAmount = await SuccessorDiscountAsync(source, type, own.GroupBy(l => l.SourceLineAppId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity)), ledger, ct);
        document.DiscountLabel = document.DiscountAmount is null ? null : source.DiscountLabel;
    }

    /// <summary>A document without anything that says what it costs.</summary>
    private static DocumentDto WithoutPrices(DocumentDto document) => document with
    {
        TaxCase = null,
        ExemptionReason = null,
        DiscountPercent = null,
        DiscountAmount = null,
        DiscountLabel = null,
        PaymentTermDays = 0,
        CashDiscountPercent = 0m,
        CashDiscountDays = 0,
        Stated = null,
        Totals = new DocumentTotalsDto(0m, 0m, 0m, 0m, 0m, [], null),
        Notes = [],
        Lines =
        [
            .. document.Lines.Select(l => l with
            {
                UnitPrice = 0m,
                DiscountPercent = 0m,
                TaxCase = null,
                OwnTaxCase = null,
                RateClass = null,
                TaxPercent = 0m,
                TaxCategory = null,
                Amount = 0m,
                StatedAmount = null,
            }),
        ],
    };

    /// <summary>
    /// The document at hand as its paper shows it to the one who acts, when a setting of the type puts prices there; null when it does not, or when they may
    /// not see them.
    /// </summary>
    async Task<DocumentDto?> IDocumentOrigins.PaperAsync(Guid appId, CancellationToken ct)
    {
        var document = await LoadAsync(appId, tracking: false, ct) ?? throw NotFound();
        var type = Read(document.TypeId);
        if (type.ShowPrices || !type.PaperPrices || !type.ReadsPaperPrices(Actor))
        {
            return null;
        }

        await ComputeAsync(document, type, Contracts.Extensions.LineStage.Draft, [], ct);
        return Priced(document, type, []);
    }

    /// <summary>
    /// A document before <paramref name="document"/>, whose rows the transaction holds, as it stands once the transition is saved: what other issued
    /// documents of the type took, and what this one takes when it is issued now.
    /// </summary>
    private async Task<DocumentSourceState> SourceStateAsync(Document document, DocumentTypeDefinition type, Guid sourceId, CancellationToken ct)
    {
        var source = await LoadAsync(sourceId, tracking: true, ct) ?? throw NotFound();
        var items = source.Lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.Position).ToList();
        var ledger = await LedgerAsync(items.Select(l => l.AppId), type.Id, document.AppId, ct);
        var own = document.Phase == DocumentPhase.Issued && document.Kind == DocumentKind.Regular
            ? document.Lines.Where(l => l.SourceLineAppId is not null).ToLookup(l => l.SourceLineAppId!.Value, l => l.Quantity)
            : null;
        return new DocumentSourceState(
            source.AppId,
            source.TypeId,
            source.Number,
            source.State,
            source.Phase,
            [.. items.Select(l => new DocumentSourceLine(l.AppId, l.Quantity, ledger.Taken(l.AppId) + (own?[l.AppId].Sum() ?? 0m)))]);
    }

    /// <summary>Gives a document before the one at hand another state of its phase; the transaction holds its row.</summary>
    private async Task MoveSourceAsync(Guid sourceId, string state, CancellationToken ct) =>
        MoveWithin(await LoadAsync(sourceId, tracking: true, ct) ?? throw NotFound(), state, changed: false);

    /// <summary>
    /// Moves another counter document of <paramref name="original"/>, whose row the transaction holds. Whoever holds that counter document went by the original
    /// before, so nobody waits for this one.
    /// </summary>
    private async Task MoveCounterAsync(Guid original, Guid counterId, string state, CancellationToken ct)
    {
        await LockAsync([counterId], ct);
        var counter = await LoadAsync(counterId, tracking: true, ct) ?? throw NotFound();
        MoveWithin(counter.CounterOfAppId == original ? counter : throw new ArgumentException($"{counterId} does not take back {original}.", nameof(counterId)), state, changed: true);
    }

    private void MoveWithin(Document document, string state, bool changed)
    {
        var type = types.Find(document.TypeId)?.Definition ?? throw NotFound();
        if (type.Flow.State(state)?.Phase != document.Phase)
        {
            throw new ArgumentException($"The document type '{type.Id}' has no state '{state}' of the phase {document.Phase}.", nameof(state));
        }

        Move(document, state, changed);
    }

    /// <summary>
    /// The issued documents with a line of which something is left for documents of <paramref name="target"/>, as <see cref="DocumentLedger.Open"/> counts it
    /// for a chain of up to three documents (order, delivery note, invoice): the line and the line before it both have something left, drafts count but
    /// for those of a cancelled document, and what an issued counter document took back is free again. Deductions do not count.
    /// </summary>
    private IQueryable<Document> OpenFor(IQueryable<Document> matching, string target)
    {
        var lines = db.Set<DocumentLine>().AsNoTracking().Where(l => l.Kind == DocumentLineKind.Item);
        var taking = lines.Where(l => l.SourceLineAppId != null && l.Document!.TypeId == target && l.Document.Kind == DocumentKind.Regular && l.Document.Phase != DocumentPhase.Cancelled)
            .Select(l => new
            {
                Source = l.SourceLineAppId,
                Quantity = l.Quantity + lines.Where(c => c.SourceLineAppId == l.AppId && c.Document!.Kind != DocumentKind.Regular && c.Document.Phase == DocumentPhase.Issued).Sum(c => c.Quantity),
            });
        return matching.Where(d => d.Phase == DocumentPhase.Issued && d.Kind == DocumentKind.Regular && lines.Any(l =>
            l.DocumentId == d.Id
            && l.Quantity > taking.Where(t => t.Source == l.AppId).Sum(t => t.Quantity)
                + lines.Where(m => m.SourceLineAppId == l.AppId && m.Document!.TypeId != target && m.Document.Phase != DocumentPhase.Cancelled).SelectMany(m => taking.Where(t => t.Source == m.AppId)).Sum(t => t.Quantity)
            && (l.SourceLineAppId == null || lines.Any(s =>
                s.AppId == l.SourceLineAppId
                && s.Quantity > taking.Where(t => t.Source == s.AppId).Sum(t => t.Quantity)
                    + lines.Where(m => m.SourceLineAppId == s.AppId && m.Document!.TypeId != target && m.Document.Phase != DocumentPhase.Cancelled).SelectMany(m => taking.Where(t => t.Source == m.AppId)).Sum(t => t.Quantity)))));
    }
}

/// <summary>What a company set for a document type (<see cref="DocumentTypeDefinition.NumberAtSetting"/> …), read through the settings of its module.</summary>
internal static class DocumentTypeSettings
{
    /// <summary>The definition with the values of the company of the one who acts; a type without settings stays as it is.</summary>
    public static DocumentTypeDefinition Settle(DocumentTypeDefinition type, IBizHost host, IServiceProvider services)
    {
        if (type is { NumberAtSetting: null, AllowOverSetting: null, PaperPricesSetting: null })
        {
            return type;
        }

        var values = new Values(host, services.GetRequiredService<SettingsStore>(), type.ModuleId);
        return type with
        {
            NumberAt = type.NumberAtSetting is { } numberAt && Enum.TryParse<NumberAt>(values.Get(numberAt), ignoreCase: true, out var at) ? at : type.NumberAt,
            AllowOver = type.AllowOver || (type.AllowOverSetting is { } over && values.GetBool(over)),
            PaperPrices = type.PaperPricesSetting is { } prices && values.GetBool(prices),
        };
    }

    private sealed class Values(IBizHost host, SettingsStore store, string moduleId) : SettingValues(host, store, moduleId);
}
