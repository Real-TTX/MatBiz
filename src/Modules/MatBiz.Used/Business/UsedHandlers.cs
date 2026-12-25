using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Events;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// Books sale and margin in the transaction of the issue: an invoice that is issued has them, and of two invoices for one single piece the second one stays a draft
/// without using a number.
/// </summary>
internal sealed class UsedIssueStep(UsedScope scope, MarginBook book) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Type.Id is not (InvoicingDocuments.Invoice or InvoicingDocuments.CreditNote))
        {
            return;
        }

        await using var db = await scope.JoinAsync(context.Connection, context.Transaction, ct);
        await MarginBook.HoldAsync(db, ct);
        await book.IssuingAsync(db, context.Document, ct);
    }
}

/// <summary>
/// The events of the module's outbox and of others: the documents once more (nothing changes when the issue booked them), the cash discounts of payments, and the
/// purchase price a sale waited for.
/// </summary>
internal sealed class MarginHandler(MarginBook book) : IEventHandler
{
    public Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return envelope.Type switch
        {
            PaymentsEvents.PaymentRecorded or PaymentsEvents.PaymentReversed => book.PaymentAsync(envelope.DataAs<ReceivedPaymentDto>(), envelope.OccurredUtc, ct),
            UsedEvents.VoucherIssued => book.FillAsync(null, ct),
            _ => book.DocumentAsync(envelope.DataAs<InvoiceEvent>().AppId, ct),
        };
    }
}

/// <summary>
/// What follows from issuing or cancelling a purchase voucher, in its transaction: the pieces get price, day and voucher, or have them from before again. Buying a
/// piece the company sold makes it available again.
/// </summary>
internal sealed class VoucherHandler(UsedScope scope) : IDocumentTypeHandler
{
    public async Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        await using var db = await scope.JoinAsync(context.Connection, context.Transaction, ct);
        await MarginBook.HoldAsync(db, ct);
        if (context.Transition.Effect == DocumentEffect.Issue)
        {
            await IssueAsync(db, context, ct);
        }
        else
        {
            await CancelAsync(db, context.Document, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>What a voucher brings of an item.</summary>
    /// <param name="Quantity">How many pieces.</param>
    /// <param name="Amount">What they cost together, after every discount.</param>
    internal readonly record struct Bought(decimal Quantity, decimal Amount)
    {
        /// <summary>What one of them cost.</summary>
        public decimal Price => Rounding.Commercial(Amount / Quantity, 4);
    }

    /// <summary>What a voucher brings of each item.</summary>
    internal static Dictionary<Guid, Bought> Items(DocumentDto voucher)
    {
        var nets = MarginBook.Items(voucher).Select(l => l.TaxCase).Distinct().SelectMany(c => MarginBook.NetOf(voucher, c)).ToDictionary();
        return MarginBook.Items(voucher).Where(l => l.ItemId is not null && l.Quantity > 0m).GroupBy(l => l.ItemId!.Value)
            .ToDictionary(g => g.Key, g => new Bought(g.Sum(l => l.Quantity), g.Sum(l => nets[l.Id])));
    }

    /// <summary>
    /// Whether a voucher would bring another price for an item that is no single piece and is sold under the margin scheme. Nobody knows which of its pieces are sold next,
    /// so they all have one price; another purchase is an item of its own. The known price is the same one when it gives the amount of the voucher, to the cent.
    /// </summary>
    internal static bool IsOtherPrice(UsedItem? piece, Bought bought) =>
        HasOnePrice(piece) && TaxMath.Round(piece!.PurchasePrice!.Value * bought.Quantity) != bought.Amount;

    /// <summary>
    /// The one price of a piece for everything the company bought of an item and still has: the price of one of its vouchers that gives the amount of each, to the cent. Null when they brought
    /// different ones. What came in before a single piece was sold and bought again is gone. <paramref name="known"/> is the price the item has, right as long as it fits, and without any voucher.
    /// </summary>
    internal static async Task<(bool Fits, decimal? Price)> OnePriceAsync(Data.UsedDbContext db, Guid item, decimal? known, CancellationToken ct)
    {
        var lines = await db.VoucherLine.AsNoTracking().Where(l => l.ItemAppId == item && !l.Cancelled).OrderBy(l => l.Id).ToListAsync(ct);
        var closing = await db.PieceSale.Where(s => s.ItemAppId == item && s.ClosedByVoucherAppId != null).Select(s => s.ClosedByVoucherAppId).ToListAsync(ct);
        var bought = lines.Skip(Math.Max(0, lines.FindLastIndex(l => closing.Contains(l.VoucherAppId)))).Select(l => new Bought(l.Quantity, l.Amount)).ToList();
        if (bought.Count == 0)
        {
            return (true, known);
        }

        foreach (var price in bought.Select(b => (decimal?)b.Price).Prepend(known).OfType<decimal>())
        {
            if (bought.TrueForAll(b => TaxMath.Round(price * b.Quantity) == b.Amount))
            {
                return (true, price);
            }
        }

        return (false, null);
    }

    private static bool HasOnePrice(UsedItem? piece) => piece is { MarginScheme: true, IsUnique: false, PurchasePrice: not null };

    private async Task IssueAsync(Data.UsedDbContext db, DocumentTransitionContext context, CancellationToken ct)
    {
        var voucher = context.Document;
        var items = Items(voucher);
        var goods = (await scope.Items.FindManyAsync([.. items.Keys], ct)).Where(i => i.Kind == ItemKind.Goods).ToDictionary(i => i.AppId);
        var pieces = await db.UsedItem.Where(i => items.Keys.Contains(i.AppId)).ToDictionaryAsync(i => i.AppId, ct);
        foreach (var (id, bought) in items.Where(p => goods.ContainsKey(p.Key)))
        {
            if (!pieces.TryGetValue(id, out var piece))
            {
                // nobody described it yet: the voucher only knows what it cost, a person says the rest
                piece = new UsedItem { AppId = id };
                db.Add(piece);
            }
            else if (piece is { IsUnique: true, Status: UsedItemStatus.Available, VoucherAppId: not null })
            {
                throw UsedError.Of(UsedError.PieceInStock, "used.Error.PieceInStock", "Lines", goods[id].Name, piece.VoucherNumber ?? string.Empty);
            }
            else if (IsOtherPrice(piece, bought))
            {
                throw UsedError.Of(UsedError.OtherPrice, "used.Problem.OtherPrice", "Lines");
            }

            db.Add(new VoucherLine
            {
                VoucherAppId = voucher.Id, ItemAppId = id, Quantity = bought.Quantity, Amount = bought.Amount, BeforePrice = piece.PurchasePrice, BeforeDate = piece.PurchaseDate, BeforeVoucherAppId = piece.VoucherAppId,
                BeforeVoucherNumber = piece.VoucherNumber,
            });
            foreach (var sale in await db.PieceSale.Where(s => s.ItemAppId == id && !s.TakenBack && s.ClosedByVoucherAppId == null).ToListAsync(ct))
            {
                sale.ClosedByVoucherAppId = voucher.Id;
            }

            (piece.PurchasePrice, piece.PurchaseDate, piece.VoucherAppId, piece.VoucherNumber) =
                (HasOnePrice(piece) ? piece.PurchasePrice : bought.Price, voucher.DocumentDate, voucher.Id, voucher.Number);
            await MarginBook.FollowAsync(db, piece, ct);
        }

        context.Publish(UsedEvents.VoucherIssued, new UsedVoucherEvent { VoucherId = voucher.Id, Number = voucher.Number, Date = voucher.DocumentDate, ContactAppId = voucher.ContactId, Items = [.. goods.Keys] });
    }

    private static async Task CancelAsync(Data.UsedDbContext db, DocumentDto voucher, CancellationToken ct)
    {
        foreach (var line in await db.VoucherLine.Where(l => l.VoucherAppId == voucher.Id && !l.Cancelled).ToListAsync(ct))
        {
            line.Cancelled = true;
            var piece = await db.UsedItem.SingleAsync(i => i.AppId == line.ItemAppId, ct);

            // its price stands in an entry of the margins, also when the company bought the piece again since, or the piece is sold: the invoice goes first
            if ((piece.VoucherAppId == voucher.Id && piece.Status == UsedItemStatus.Sold) || await IsUsedAsync(db, voucher.Id, piece.AppId, ct))
            {
                throw UsedError.Of(UsedError.PieceSold, "used.Error.VoucherSold", "Lines", MarginBook.Items(voucher).First(l => l.ItemId == piece.AppId).Name);
            }

            Guid? next = null;
            if (piece.VoucherAppId == voucher.Id)
            {
                (piece.PurchasePrice, piece.PurchaseDate, piece.VoucherAppId, piece.VoucherNumber) = (line.BeforePrice, line.BeforeDate, line.BeforeVoucherAppId, line.BeforeVoucherNumber);
            }
            else if (await db.VoucherLine.SingleOrDefaultAsync(l => l.ItemAppId == line.ItemAppId && !l.Cancelled && l.BeforeVoucherAppId == voucher.Id, ct) is { } later)
            {
                // a later voucher gave the price of today: it no longer comes after this one
                (later.BeforePrice, later.BeforeDate, later.BeforeVoucherAppId, later.BeforeVoucherNumber) = (line.BeforePrice, line.BeforeDate, line.BeforeVoucherAppId, line.BeforeVoucherNumber);
                next = later.VoucherAppId;
            }

            // a sale from before this voucher is open again, unless a later voucher brought the piece in
            foreach (var sale in await db.PieceSale.Where(s => s.ClosedByVoucherAppId == voucher.Id && s.ItemAppId == line.ItemAppId).ToListAsync(ct))
            {
                sale.ClosedByVoucherAppId = next;
            }

            await MarginBook.FollowAsync(db, piece, ct);
        }
    }

    /// <summary>Whether a sale that is not taken back completely was booked with the price of the voucher.</summary>
    private static async Task<bool> IsUsedAsync(Data.UsedDbContext db, Guid voucher, Guid item, CancellationToken ct)
    {
        var lines = await db.MarginRecord.Where(r => r.VoucherAppId == voucher && r.ItemAppId == item).Select(r => r.LineAppId).ToListAsync(ct);
        return lines.Count > 0 && await db.MarginRecord.Where(r => lines.Contains(r.LineAppId)).GroupBy(r => r.LineAppId).AnyAsync(g => g.Sum(r => r.Quantity) != 0m, ct);
    }
}
