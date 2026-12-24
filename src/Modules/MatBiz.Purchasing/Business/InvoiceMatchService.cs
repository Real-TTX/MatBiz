using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Purchasing;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Purchasing;
using MatBiz.Purchasing.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Purchasing.Business;

/// <summary>
/// Which lines of orders the lines of a supplier invoice are for (W-04). MatBiz proposes them with every change of the draft; what a person says stays.
/// </summary>
public sealed class InvoiceMatchService
{
    /// <summary>The most lines of orders offered to choose from; more than that nobody reads.</summary>
    private const int MostCandidates = 500;

    private readonly PurchasingContext _context;
    private readonly InvoiceMatching _matching;
    private readonly SupplierInvoiceHandler _handler;

    internal InvoiceMatchService(PurchasingContext context, InvoiceMatching matching, SupplierInvoiceHandler handler)
    {
        _context = context;
        _matching = matching;
        _handler = handler;
    }

    /// <summary>The lines with what they are for and how they compare; null for no such document.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<InvoiceMatchDto?> GetAsync(Guid id, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesRead);
        return await _context.Documents.GetAsync(id, ct) is { } document && SupplierInvoiceTypes.Is(document.TypeId) ? await ViewAsync(document, ct) : null;
    }

    /// <summary>Says for lines of a draft which line of an order they are for, or that they are for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>document_issued</c>, <c>line_unknown</c>: no item line of the invoice,
    /// <c>order_line_unknown</c>: no line of a placed order of the supplier.</exception>
    public async Task<InvoiceMatchDto> SetAsync(Guid id, InvoiceMatchInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _context.Demand(PurchasingRights.InvoicesWrite);
        return await ChangeAsync(id, input.Revision, async (document, db, token) =>
        {
            var items = InvoiceMatching.Items(document).Select(l => l.Id).ToHashSet();
            var wanted = input.Lines.GroupBy(l => l.LineId).ToDictionary(g => g.Key, g => g.Last().OrderLineId);
            if (wanted.Keys.Any(l => !items.Contains(l)))
            {
                throw new BizException("line_unknown", "purchasing.Error.LineUnknown") { Field = nameof(InvoiceLineMatchInput.LineId) };
            }

            var orders = document.ContactId is { } supplier ? (await _matching.OrderLinesAsync(supplier, token)).ToDictionary(l => l.LineId, l => l.DocumentId) : [];
            var rows = await db.InvoiceLineMatch.Where(m => m.InvoiceAppId == document.Id).ToDictionaryAsync(m => m.InvoiceLineId, token);
            foreach (var (line, orderLine) in wanted)
            {
                if (orderLine is { } named && !orders.ContainsKey(named))
                {
                    throw new BizException("order_line_unknown", "purchasing.Error.OrderLineUnknown") { Field = nameof(InvoiceLineMatchInput.OrderLineId) };
                }

                if (!rows.TryGetValue(line, out var row))
                {
                    row = new InvoiceLineMatch { InvoiceAppId = document.Id, InvoiceLineId = line };
                    db.Add(row);
                }

                (row.OrderId, row.OrderLineId, row.Chosen) = (orderLine is { } known ? orders[known] : null, orderLine, true);
            }
        }, ct);
    }

    /// <summary>Forgets what persons said and proposes everything anew.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>conflict</c>, <c>document_issued</c>.</exception>
    public async Task<InvoiceMatchDto> ProposeAsync(Guid id, long? revision = null, CancellationToken ct = default)
    {
        _context.Demand(PurchasingRights.InvoicesWrite);
        return await ChangeAsync(
            id,
            revision,
            async (document, db, token) => db.RemoveRange(await db.InvoiceLineMatch.Where(m => m.InvoiceAppId == document.Id).ToListAsync(token)),
            ct);
    }

    private async Task<InvoiceMatchDto> ChangeAsync(Guid id, long? revision, Func<DocumentDto, Data.PurchasingDbContext, CancellationToken, Task> change, CancellationToken ct)
    {
        if (await _context.Documents.GetAsync(id, ct) is not { Kind: DocumentKind.Regular } found || !SupplierInvoiceTypes.Is(found.TypeId))
        {
            throw IncomingInvoiceService.NotFound();
        }

        var saved = await _context.Documents.FollowDraftAsync(
            id,
            revision,
            async (draft, token) =>
            {
                await using var db = await _context.JoinAsync(draft.Connection, draft.Transaction, token);
                await change(draft.Document, db, token);
                await db.SaveChangesAsync(token);
                await _handler.MatchAsync(draft, db, token);
                draft.Touch();
            },
            ct);
        return await ViewAsync(saved, ct);
    }

    private async Task<InvoiceMatchDto> ViewAsync(DocumentDto document, CancellationToken ct)
    {
        var rows = await _context.Db.InvoiceLineMatch.AsNoTracking().Where(m => m.InvoiceAppId == document.Id).ToListAsync(ct);
        var matches = rows.Where(r => r is { OrderId: not null, OrderLineId: not null }).ToDictionary(r => r.InvoiceLineId, r => new OrderLineRef(r.OrderId!.Value, r.OrderLineId!.Value));
        var compared = await _matching.CompareAsync(document, _context.Db, matches, ct);
        var isDraft = document.Phase == DocumentPhase.Draft;
        var canChange = isDraft && document.Kind == DocumentKind.Regular && _context.Actor.Has(PurchasingRights.InvoicesWrite);

        // an approved one shows what was found then, not what others billed since
        var results = isDraft ? [] : rows.Where(r => r.Result is not null).ToDictionary(r => r.InvoiceLineId, r => r.Result!.Value);
        var texts = isDraft
            ? []
            : (await _context.Db.InvoiceCheck.AsNoTracking()
                .Where(c => c.InvoiceAppId == document.Id && c.LineId != null && c.Code.StartsWith(InvoiceCheckCodes.Match))
                .OrderBy(c => c.Position)
                .Select(c => new { c.LineId, c.Detail })
                .ToListAsync(ct)).GroupBy(c => c.LineId!.Value).ToDictionary(g => g.Key, g => string.Join(' ', g.Select(c => c.Detail)));
        return new InvoiceMatchDto
        {
            InvoiceId = document.Id,
            Revision = document.Revision,
            Lines =
            [
                .. compared.Select((c, i) =>
                {
                    var result = isDraft ? c.Result : results.GetValueOrDefault(c.Line.Id, InvoiceMatchResult.Ok);
                    var shown = c with { Result = result };
                    return new InvoiceLineMatchDto
                    {
                        LineId = c.Line.Id,

                        // the item lines are counted, as the view and the checks do
                        Position = i + 1,
                        ItemNumber = c.Line.ItemNumber ?? PurchaseReader.TextOf(c.Line.Fields, PurchasingDocuments.SupplierSku),
                        Name = c.Line.Name,
                        Quantity = c.Line.Quantity,
                        Unit = c.Line.Unit,
                        UnitPrice = c.UnitPrice,
                        OrderLineId = c.Order?.LineId,
                        OrderId = c.Order?.DocumentId,
                        OrderNumber = c.Order?.Number,
                        Ordered = c.Order?.Quantity ?? 0m,
                        Received = c.Order?.Taken ?? 0m,
                        BilledBefore = c.Billed,
                        OrderPrice = c.OrderPrice,
                        Result = result,
                        Text = texts.GetValueOrDefault(c.Line.Id) ?? (_matching.PriceBesideOf(shown) is { } price ? $"{_matching.TextOf(shown)} {price}" : _matching.TextOf(shown)),
                        IsDeviation = isDraft ? c.IsDeviation : texts.ContainsKey(c.Line.Id),
                    };
                }),
            ],
            Candidates = canChange && document.ContactId is { } supplier ? await CandidatesAsync(supplier, document, matches, ct) : [],
            HasDeviation = isDraft ? compared.Any(c => c.IsDeviation) : texts.Count > 0,
            CanChange = canChange,
        };
    }

    private async Task<IReadOnlyList<MatchCandidateDto>> CandidatesAsync(Guid supplier, DocumentDto document, Dictionary<Guid, OrderLineRef> matches, CancellationToken ct)
    {
        var lines = await _matching.OrderLinesAsync(supplier, ct);
        var billed = await InvoiceMatching.BilledAsync(_context.Db, [.. lines.Select(l => l.LineId)], document.Id, ct);
        var matched = matches.Values.Select(m => m.OrderLineId).ToHashSet();
        var back = document.TypeId == PurchasingDocuments.CreditNote;
        var places = lines.GroupBy(l => l.DocumentId).SelectMany(o => o.Select((l, i) => (l.LineId, Place: i + 1))).ToDictionary(l => l.LineId, l => l.Place);
        return
        [
            .. lines.Where(l => matched.Contains(l.LineId)
                    || (back ? billed.GetValueOrDefault(l.LineId) > 0m : Math.Max(l.Taken, l.Phase == DocumentPhase.Cancelled ? 0m : l.Quantity) > billed.GetValueOrDefault(l.LineId)))
                .Take(MostCandidates)
                .Select(l => new MatchCandidateDto(
                    l.LineId, l.DocumentId, l.Number, places[l.LineId], l.ItemId, l.ItemNumber, l.Name, l.Unit, l.Quantity, l.Taken, billed.GetValueOrDefault(l.LineId))),
        ];
    }
}
