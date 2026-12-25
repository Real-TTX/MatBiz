using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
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
        await book.DocumentAsync(db, context.Document, issuing: true, ct);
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
            PaymentsEvents.PaymentRecorded or PaymentsEvents.PaymentReversed => book.PaymentAsync(envelope.DataAs<ReceivedPaymentDto>(), ct),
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

    /// <summary>What one piece of each item cost: the amounts of its lines after every discount, over their quantities.</summary>
    internal static Dictionary<Guid, decimal> Prices(DocumentDto voucher)
    {
        var nets = MarginBook.Items(voucher).Select(l => l.TaxCase).Distinct().SelectMany(c => MarginBook.NetOf(voucher, c)).ToDictionary();
        return MarginBook.Items(voucher).Where(l => l.ItemId is not null && l.Quantity > 0m).GroupBy(l => l.ItemId!.Value)
            .ToDictionary(g => g.Key, g => Rounding.Commercial(g.Sum(l => nets[l.Id]) / g.Sum(l => l.Quantity), 4));
    }

    private async Task IssueAsync(Data.UsedDbContext db, DocumentTransitionContext context, CancellationToken ct)
    {
        var voucher = context.Document;
        var prices = Prices(voucher);
        var goods = (await scope.Items.FindManyAsync([.. prices.Keys], ct)).Where(i => i.Kind == ItemKind.Goods).ToDictionary(i => i.AppId);
        var pieces = await db.UsedItem.Where(i => prices.Keys.Contains(i.AppId)).ToDictionaryAsync(i => i.AppId, ct);
        foreach (var (id, price) in prices.Where(p => goods.ContainsKey(p.Key)))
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

            db.Add(new VoucherLine
            {
                VoucherAppId = voucher.Id, ItemAppId = id, BeforePrice = piece.PurchasePrice, BeforeDate = piece.PurchaseDate, BeforeVoucherAppId = piece.VoucherAppId,
                BeforeVoucherNumber = piece.VoucherNumber,
            });
            foreach (var sale in await db.PieceSale.Where(s => s.ItemAppId == id && !s.TakenBack && s.ClosedByVoucherAppId == null).ToListAsync(ct))
            {
                sale.ClosedByVoucherAppId = voucher.Id;
            }

            (piece.PurchasePrice, piece.PurchaseDate, piece.VoucherAppId, piece.VoucherNumber) = (price, voucher.DocumentDate, voucher.Id, voucher.Number);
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
            if (piece.VoucherAppId == voucher.Id)
            {
                // its price stands in an entry of the margins: the invoice goes first
                if (piece.Status == UsedItemStatus.Sold || (!piece.IsUnique && await SoldSinceAsync(db, line, ct)))
                {
                    throw UsedError.Of(UsedError.PieceSold, "used.Error.VoucherSold", "Lines", MarginBook.Items(voucher).First(l => l.ItemId == piece.AppId).Name);
                }

                (piece.PurchasePrice, piece.PurchaseDate, piece.VoucherAppId, piece.VoucherNumber) = (line.BeforePrice, line.BeforeDate, line.BeforeVoucherAppId, line.BeforeVoucherNumber);
            }
            else if (await db.VoucherLine.SingleOrDefaultAsync(l => l.ItemAppId == line.ItemAppId && !l.Cancelled && l.BeforeVoucherAppId == voucher.Id, ct) is { } later)
            {
                // a later voucher gave the price of today: it no longer comes after this one
                (later.BeforePrice, later.BeforeDate, later.BeforeVoucherAppId, later.BeforeVoucherNumber) = (line.BeforePrice, line.BeforeDate, line.BeforeVoucherAppId, line.BeforeVoucherNumber);
            }

            foreach (var sale in await db.PieceSale.Where(s => s.ClosedByVoucherAppId == voucher.Id && s.ItemAppId == line.ItemAppId).ToListAsync(ct))
            {
                sale.ClosedByVoucherAppId = null;
            }

            await MarginBook.FollowAsync(db, piece, ct);
        }
    }

    private static async Task<bool> SoldSinceAsync(Data.UsedDbContext db, VoucherLine line, CancellationToken ct)
    {
        var sold = await db.MarginRecord.Where(r => r.ItemAppId == line.ItemAppId && r.Kind == MarginRecordKind.Sale && r.CreateDate >= line.CreateDate).Select(r => r.LineAppId).ToListAsync(ct);
        return await db.MarginRecord.Where(r => sold.Contains(r.LineAppId)).SumAsync(r => r.Quantity, ct) != 0m;
    }
}
