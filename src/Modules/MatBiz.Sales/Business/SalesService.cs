using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Sales;
using MatBiz.Domain;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Hosting;

namespace MatBiz.Sales.Business;

/// <summary>
/// The one way from a quote to an order, and what the start page says about quotes. Everything else (writing, deleting, the actions, the chain)
/// goes straight to <see cref="IDocuments"/> with the types of <see cref="SalesDocuments"/>.
/// </summary>
public sealed class SalesService(IBizHost host, IDocuments documents)
{
    /// <summary>Everything of the quote is on orders already.</summary>
    public const string NothingOpen = "nothing_open";

    /// <summary>The quote is a draft or was rejected.</summary>
    public const string QuoteNotSent = "quote_not_sent";

    private const string ExceedsOpen = "quantity_exceeds_open";

    /// <summary>
    /// The order from the quote <paramref name="quoteAppId"/>, open, with <paramref name="lines"/> or everything still open. An order means the
    /// customer said yes: a quote that is only sent is accepted first (which needs the right to write quotes). Asked twice at the same moment, one
    /// makes the order and the other one is refused.
    /// </summary>
    /// <param name="quoteAppId">The quote.</param>
    /// <param name="lines">Lines of the quote and how much of each; null or empty for everything open.</param>
    /// <param name="id">The id the order gets; null to let the core choose.</param>
    /// <param name="ct">Cancels the call.</param>
    /// <exception cref="BizException"><c>forbidden</c>; <c>not_found</c>: no such quote; <c>quote_not_sent</c>; <c>nothing_open</c>;
    /// <c>quantity_exceeds_open</c>: more than is open of a line; <c>invalid</c>: a line that is none of the quote, a quantity that is none, or an id
    /// that is taken.</exception>
    public async Task<DocumentDto> ToOrderAsync(Guid quoteAppId, IReadOnlyList<SuccessorLineInput>? lines = null, Guid? id = null, CancellationToken ct = default)
    {
        host.Actor.Demand(SalesModule.OrdersWrite);
        host.Actor.Demand(SalesModule.OrdersRead);
        var quote = await QuoteAsync(quoteAppId, ct);
        RequireSent(quote);

        // everything the core would refuse is looked at before the quote is accepted: a refusal leaves it as it was
        await documents.RequireFreeIdAsync(id, ct);
        var open = (await documents.OpenQuantitiesAsync(quoteAppId, SalesDocuments.Order, ct)).ToDictionary(q => q.LineId, q => q.Open);
        if (open.Values.All(q => q == 0m))
        {
            throw Nothing();
        }

        var quantities = quote.Lines.ToDictionary(l => l.Id, l => l.Quantity);
        var seen = new HashSet<Guid>();
        foreach (var line in lines ?? [])
        {
            // three places as the core keeps them; only a deduction (a negative line of the quote) may be named with its sign
            var quantity = Rounding.Commercial(line.Quantity, 3);
            if (!open.TryGetValue(line.LineId, out var rest) || quantity == 0m || (quantity < 0m && quantities[line.LineId] >= 0m) || !seen.Add(line.LineId))
            {
                throw new BizException("invalid", "sales.Error.LineUnknown") { Field = nameof(QuoteToOrderInput.Lines) };
            }

            if (Math.Abs(quantity) > Math.Abs(rest))
            {
                throw new BizException(ExceedsOpen, "sales.Error.ExceedsOpen") { Field = nameof(QuoteToOrderInput.Lines) };
            }
        }

        if (quote.State == QuoteStates.Sent)
        {
            await AcceptAsync(quote, ct);
        }

        try
        {
            return await documents.CreateSuccessorAsync(new SuccessorInput(SalesDocuments.Order, [quoteAppId], lines, id), ct);
        }
        catch (BizException ex) when (ex.Code == ExceedsOpen && lines is not { Count: > 0 })
        {
            // another click took it in the meantime
            throw Nothing();
        }
    }

    /// <summary>The quotes the customer has not answered yet: how many, and what they add up to in each currency.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<DocumentSummaryDto> OpenQuotesAsync(CancellationToken ct = default) =>
        documents.SummaryAsync(new DocumentQuery(SalesDocuments.Quote, State: QuoteStates.Sent), ct);

    /// <summary>Accepts the quote; somebody who accepted it a moment ago has done the same.</summary>
    private async Task AcceptAsync(DocumentDto quote, CancellationToken ct)
    {
        try
        {
            await documents.TransitionAsync(quote.Id, QuoteActions.Accept, quote.Revision, ct: ct);
        }
        catch (BizException ex) when (ex is BizConflictException || ex.Code == "action_not_allowed")
        {
            var now = await QuoteAsync(quote.Id, ct);
            RequireSent(now);
            if (now.State != QuoteStates.Accepted)
            {
                throw;
            }
        }
    }

    private async Task<DocumentDto> QuoteAsync(Guid id, CancellationToken ct) =>
        await documents.GetAsync(id, ct) is { TypeId: SalesDocuments.Quote } quote ? quote : throw new BizException("not_found", "sales.Error.QuoteNotFound");

    private static void RequireSent(DocumentDto quote)
    {
        if (quote.State is not (QuoteStates.Sent or QuoteStates.Accepted))
        {
            throw new BizException(QuoteNotSent, "sales.Error.QuoteNotSent");
        }
    }

    private static BizException Nothing() => new(NothingOpen, "sales.Error.NothingOpen");
}
