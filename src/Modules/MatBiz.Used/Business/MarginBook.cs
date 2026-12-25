using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Used;
using MatBiz.Kernel.Documents;
using MatBiz.Used.Data;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// The one place that writes sales of single pieces and margins. An invoice, its credit notes and the cash discounts of its payments are one family: each of them adds,
/// line by line, the difference between what counts with it and what the entries before it add up to (<see cref="MarginScheme.State"/>), so the order in which they
/// arrive does not matter and nothing is worked out anew from what a piece costs today. Everything may be asked twice: a line and its source have one entry.
/// Whoever writes here holds the lock of the company (<see cref="HoldAsync"/>), so of two invoices for one piece exactly one is issued.
/// </summary>
internal sealed class MarginBook(UsedScope scope)
{
    /// <summary>Lets the running transaction alone change pieces and margins of the company until it ends.</summary>
    public static Task HoldAsync(UsedDbContext db, CancellationToken ct) => db.LockAllAsync<MarginRecord>(ct);

    // ------------------------------------------------------------------------------------------------------------- documents

    /// <summary>
    /// Books an issued invoice or credit note. <paramref name="issuing"/>: it is being issued right now, so a piece that is sold already stops it; afterwards the
    /// sale has happened and is written as it is.
    /// </summary>
    public async Task DocumentAsync(UsedDbContext db, DocumentDto document, bool issuing, CancellationToken ct)
    {
        if (document.TypeId == InvoicingDocuments.Invoice && document.Kind == DocumentKind.Regular)
        {
            await SoldAsync(db, document, issuing, ct);
            await SaleAsync(db, document, ct);
        }
        else if (document.TypeId == InvoicingDocuments.CreditNote && document.CounterOfId is { } invoice)
        {
            await TakenBackAsync(db, document, ct);
            await CreditAsync(db, document, invoice, ct);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The single pieces on an invoice are sold with it.</summary>
    private async Task SoldAsync(UsedDbContext db, DocumentDto invoice, bool issuing, CancellationToken ct)
    {
        var lines = Items(invoice).Where(l => l.ItemId is not null && l.Quantity > 0m).ToList();
        var items = await PiecesAsync(db, lines, ct);
        var known = await db.PieceSale.Where(s => s.DocumentAppId == invoice.Id).Select(s => s.LineAppId).ToListAsync(ct);
        foreach (var line in lines)
        {
            if (known.Contains(line.Id) || !items.TryGetValue(line.ItemId!.Value, out var item) || !item.IsUnique || (!issuing && !(item.UniqueSince <= invoice.IssuedAt)))
            {
                continue;
            }

            if (issuing && item.Status == UsedItemStatus.Sold)
            {
                throw UsedError.Sold(line.Name);
            }

            db.Add(new PieceSale { ItemAppId = item.AppId, DocumentAppId = invoice.Id, LineAppId = line.Id });
            await FollowAsync(db, item, ct);
            db.Publish(UsedEvents.ItemSold, 1, new UsedItemSoldEvent
            {
                ItemAppId = item.AppId, ItemNumber = line.ItemNumber, Name = line.Name, InvoiceAppId = invoice.Id, InvoiceNumber = invoice.Number, Date = invoice.DocumentDate,
            });
        }
    }

    /// <summary>The single pieces a credit note takes back can be sold again, unless another invoice sold them since.</summary>
    private static async Task TakenBackAsync(UsedDbContext db, DocumentDto note, CancellationToken ct)
    {
        var lines = Items(note).Where(l => l.SourceLineId is not null && l.Quantity <= -1m).Select(l => l.SourceLineId!.Value).ToList();
        foreach (var sale in await db.PieceSale.Where(s => lines.Contains(s.LineAppId) && !s.TakenBack).ToListAsync(ct))
        {
            sale.TakenBack = true;
            if (await db.UsedItem.SingleOrDefaultAsync(i => i.AppId == sale.ItemAppId, ct) is { } item)
            {
                await FollowAsync(db, item, ct);
            }
        }
    }

    /// <summary>The margins of the lines of an invoice; a line whose margin cannot be worked out is noted as a gap.</summary>
    private async Task SaleAsync(UsedDbContext db, DocumentDto invoice, CancellationToken ct)
    {
        var lines = Items(invoice).Where(l => l.TaxCase == TaxCaseKeys.Margin).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        var known = await db.MarginRecord.Where(r => r.InvoiceAppId == invoice.Id && r.Kind == MarginRecordKind.Sale).Select(r => r.LineAppId).ToListAsync(ct);
        var gaps = await db.MarginGap.Where(g => g.DocumentAppId == invoice.Id).ToDictionaryAsync(g => g.LineAppId, ct);
        var items = await PiecesAsync(db, lines, ct);
        var prices = NetOf(invoice, TaxCaseKeys.Margin);
        var profile = await scope.Taxes.ForCompanyAsync(ct);
        var smallBusiness = await scope.IsSmallBusinessAsync(ct);
        var currency = await scope.CurrencyAsync(ct);
        foreach (var line in lines.Where(l => !known.Contains(l.Id)))
        {
            var gap = gaps.GetValueOrDefault(line.Id);
            var item = line.ItemId is { } id ? items.GetValueOrDefault(id) : null;

            // a price from after the sale is that of another purchase of the piece
            var piece = gap?.PurchasePrice ?? (item is { PurchasePrice: { } price } && !(item.PurchaseDate > invoice.DocumentDate) ? price : null);
            decimal? rate = smallBusiness ? 0m : line.RateClass is { } rateClass ? profile.Rate(rateClass, invoice.SupplyDate ?? invoice.DocumentDate)?.Percent : null;
            MarginGapReason? missing = invoice.Currency != currency ? MarginGapReason.Currency
                : piece is null ? line.ItemId is null ? MarginGapReason.Item : MarginGapReason.PurchasePrice
                : rate is null ? MarginGapReason.Rate
                : null;
            if (missing is { } reason)
            {
                if (gap is null)
                {
                    gap = new MarginGap { DocumentAppId = invoice.Id, LineAppId = line.Id };
                    db.Add(gap);
                }

                (gap.DocumentNumber, gap.DocumentDate, gap.SupplyDate) = (invoice.Number, invoice.DocumentDate, SupplyOf(invoice));
                (gap.ItemAppId, gap.ItemNumber, gap.Name) = (line.ItemId, line.ItemNumber, Short(line.Name));
                (gap.Quantity, gap.SalePrice, gap.Reason) = (line.Quantity, prices[line.Id], reason);
                continue;
            }

            if (gap is not null)
            {
                db.Remove(gap);
            }

            var sale = new MarginSale(line.Quantity, prices[line.Id], TaxMath.Round(piece!.Value * line.Quantity), rate!.Value);
            db.Add(Entry(
                new MarginRecord
                {
                    Kind = MarginRecordKind.Sale, SourceAppId = invoice.Id, InvoiceAppId = invoice.Id, LineAppId = line.Id, DocumentAppId = invoice.Id, DocumentType = invoice.TypeId,
                    DocumentNumber = invoice.Number, DocumentDate = invoice.DocumentDate, SupplyDate = SupplyOf(invoice), ItemAppId = line.ItemId, ItemNumber = line.ItemNumber,
                    Name = Short(line.Name), RatePercent = sale.RatePercent,
                },
                MarginScheme.State(sale, sale.Quantity)));
        }
    }

    /// <summary>A credit note (also the one of a cancellation) takes the entries of its invoice back, for as much as it takes back.</summary>
    private static async Task CreditAsync(UsedDbContext db, DocumentDto note, Guid invoice, CancellationToken ct)
    {
        var entries = await db.MarginRecord.Where(r => r.InvoiceAppId == invoice).ToListAsync(ct);
        foreach (var line in Items(note).Where(l => l.SourceLineId is not null))
        {
            Add(db, [.. entries.Where(e => e.LineAppId == line.SourceLineId)], note.Id, line.Quantity, 0m, first => new MarginRecord
            {
                Kind = MarginRecordKind.CreditNote, SourceAppId = note.Id, InvoiceAppId = invoice, LineAppId = first.LineAppId, DocumentAppId = note.Id, DocumentType = note.TypeId,
                DocumentNumber = note.Number, DocumentDate = note.DocumentDate, SupplyDate = SupplyOf(note),
            });
        }
    }

    // ------------------------------------------------------------------------------------------------------------- cash discounts

    /// <summary>
    /// A cash discount lowers what the customer pays, and so the margin, on the day of its payment (to be checked by a tax adviser); taking it back raises it again.
    /// The part of the discount that belongs to the margin scheme is spread over the lines that are still sold, by their price.
    /// </summary>
    public static async Task PaymentAsync(UsedDbContext db, ReceivedPaymentDto payment, CancellationToken ct)
    {
        var parts = payment.Allocations.Where(a => a.Kind == AllocationKind.CashDiscount)
            .Select(a => (a.DocumentAppId, Gross: a.Taxes.Where(t => t.TaxCase == TaxCaseKeys.Margin).Sum(t => t.Gross)))
            .Where(p => p.Gross != 0m).ToList();
        var ids = parts.Select(p => p.DocumentAppId).ToList();
        if (ids.Count == 0)
        {
            return;
        }

        // the discount may stand at a credit note of the invoice
        var invoices = await db.MarginRecord.Where(r => ids.Contains(r.DocumentAppId)).Select(r => new { r.DocumentAppId, r.InvoiceAppId }).Distinct().ToListAsync(ct);
        foreach (var group in parts.Join(invoices, p => p.DocumentAppId, i => i.DocumentAppId, (p, i) => (i.InvoiceAppId, p.Gross)).GroupBy(p => p.InvoiceAppId))
        {
            var entries = await db.MarginRecord.Where(r => r.InvoiceAppId == group.Key).ToListAsync(ct);
            var lines = entries.GroupBy(e => e.LineAppId).Select(g => g.OrderBy(e => e.Id).ToList()).Where(g => g[0].Kind == MarginRecordKind.Sale).OrderBy(g => g[0].Id).ToList();
            var gross = group.Sum(p => p.Gross);
            var shares = Shares(lines, payment, gross);
            for (var i = 0; i < lines.Count; i++)
            {
                Add(db, lines[i], payment.Id, 0m, shares[i], first => new MarginRecord
                {
                    Kind = MarginRecordKind.CashDiscount, SourceAppId = payment.Id, InvoiceAppId = group.Key, LineAppId = first.LineAppId, DocumentAppId = first.DocumentAppId,
                    DocumentType = first.DocumentType, DocumentNumber = first.DocumentNumber, DocumentDate = payment.Date, SupplyDate = payment.Date,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>What of <paramref name="gross"/> each line has: the same as the payment that is taken back had, else by what is discounted (taking back) or still sold.</summary>
    private static List<decimal> Shares(List<List<MarginRecord>> lines, ReceivedPaymentDto payment, decimal gross)
    {
        if (payment.ReversesId is { } reversed)
        {
            var before = lines.Select(l => -l.Where(e => e.SourceAppId == reversed).Sum(e => e.Discount)).ToList();
            if (before.Sum() == gross)
            {
                return before;
            }
        }

        var weights = lines.Select(l => gross < 0m ? l.Sum(e => e.Discount) : l.Sum(e => e.Quantity) / l[0].Quantity * l[0].SalePrice).ToList();
        if (weights.Sum() == 0m)
        {
            weights = [.. lines.Select(l => l[0].SalePrice)];
        }

        var total = weights.Sum();
        var shares = new List<decimal>();
        decimal passed = 0m, given = 0m;
        foreach (var weight in weights)
        {
            passed += weight;
            var upTo = total == 0m ? 0m : TaxMath.Round(gross * passed / total);
            shares.Add(upTo - given);
            given = upTo;
        }

        return shares;
    }

    // ------------------------------------------------------------------------------------------------------------- afterwards

    /// <summary>An event of the outbox: the document is booked if its issue did not do so (the module came on in between).</summary>
    public async Task DocumentAsync(Guid id, CancellationToken ct)
    {
        using var system = scope.AsSystem();
        if (await scope.Documents.GetAsync(id, ct) is { IssuedAt: not null } document)
        {
            await InTransactionAsync(db => DocumentAsync(db, document, issuing: false, ct), ct);
        }
    }

    /// <summary>An event of the outbox: the cash discounts of a payment.</summary>
    public Task PaymentAsync(ReceivedPaymentDto payment, CancellationToken ct) => InTransactionAsync(db => PaymentAsync(db, payment, ct), ct);

    /// <summary>
    /// What happened while the module was off, or before it was ever on: every invoice and credit note in the order of their issue, then the cash discounts. What is
    /// booked already changes nothing.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        using var system = scope.AsSystem();
        await FamiliesAsync(await scope.Documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote]), ct), ct);
    }

    /// <summary>
    /// Books the sales that waited for what <paramref name="item"/> cost (null: for anything), each with its credit notes and cash discounts. A sale whose price is still
    /// not known stays a gap.
    /// </summary>
    public async Task FillAsync(Guid? item, CancellationToken ct)
    {
        var waiting = await scope.Db.MarginGap.AsNoTracking().Where(g => item == null || g.ItemAppId == item).Select(g => g.DocumentAppId).Distinct().ToListAsync(ct);
        if (waiting.Count == 0)
        {
            return;
        }

        using var system = scope.AsSystem();
        var ids = new List<Guid>(waiting);
        foreach (var invoice in waiting)
        {
            ids.AddRange((await scope.Documents.ChainAsync(invoice, ct)).Counters.Select(c => c.Id));
        }

        await FamiliesAsync(await scope.Documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote], Ids: ids), ct), ct);
    }

    private async Task FamiliesAsync(IReadOnlyList<DocumentDto> documents, CancellationToken ct)
    {
        if (documents.Count == 0)
        {
            return;
        }

        var ids = documents.Select(d => d.Id).ToHashSet();
        var payments = scope.Receivables is { Available: true } receivables
            ? (await receivables.PaymentsAsync(DateOnly.MinValue, DateOnly.MaxValue, ct)).Where(p => p.Allocations.Any(a => a.Kind == AllocationKind.CashDiscount && ids.Contains(a.DocumentAppId))).ToList()
            : [];
        await InTransactionAsync(
            async db =>
            {
                foreach (var document in documents)
                {
                    await DocumentAsync(db, document, issuing: false, ct);
                }

                // a payment that takes another one back comes after it
                foreach (var payment in payments.OrderBy(p => p.ReversesId is not null).ThenBy(p => p.Date))
                {
                    await PaymentAsync(db, payment, ct);
                }
            },
            ct);
    }

    /// <summary>Runs <paramref name="work"/> on the module's own database, holding the lock.</summary>
    public async Task InTransactionAsync(Func<UsedDbContext, Task> work, CancellationToken ct)
    {
        var db = scope.Db;
        db.ChangeTracker.Clear();
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await HoldAsync(db, ct);
            await work(db);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>Sets the state of <paramref name="item"/> from its sales as they stand with what is about to be saved.</summary>
    public static async Task FollowAsync(UsedDbContext db, UsedItem item, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var sale = item.IsUnique
            ? await db.PieceSale.Where(s => s.ItemAppId == item.AppId && !s.TakenBack && s.ClosedByVoucherAppId == null).OrderByDescending(s => s.Id).FirstOrDefaultAsync(ct)
            : null;
        item.Status = sale is null ? UsedItemStatus.Available : UsedItemStatus.Sold;
        item.SoldDocumentAppId = sale?.DocumentAppId;
    }

    /// <summary>
    /// The net amount of each item line of <paramref name="document"/> with the tax case <paramref name="taxCase"/>, after every discount: the parts add up to the tax
    /// lines. Such a case states no tax, so it is also what the customer pays.
    /// </summary>
    public static Dictionary<Guid, decimal> NetOf(DocumentDto document, string? taxCase)
    {
        var amounts = new Dictionary<Guid, decimal>();
        foreach (var group in Items(document).Where(l => l.TaxCase == taxCase).GroupBy(l => l.TaxPercent))
        {
            var lines = group.ToList();
            var net = document.Totals.TaxLines.Where(t => t.TaxCase == taxCase && t.Percent == group.Key).Sum(t => t.Net);
            var parts = DocumentMath.SpreadNet(net, [.. lines.Select(l => l.Amount)], document.PriceMode, group.Key);
            for (var i = 0; i < lines.Count; i++)
            {
                amounts[lines[i].Id] = parts[i];
            }
        }

        return amounts;
    }

    public static IEnumerable<DocumentLineDto> Items(DocumentDto document) => document.Lines.Where(l => l.Kind == DocumentLineKind.Item);

    /// <summary>The day that puts a document into a period by its supply, as the readers of the core have it.</summary>
    public static DateOnly SupplyOf(DocumentDto document) => document.SupplyDateTo ?? document.SupplyDate ?? document.DocumentDate;

    private static async Task<Dictionary<Guid, UsedItem>> PiecesAsync(UsedDbContext db, IEnumerable<DocumentLineDto> lines, CancellationToken ct)
    {
        var ids = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        return await db.UsedItem.Where(i => ids.Contains(i.AppId)).ToDictionaryAsync(i => i.AppId, ct);
    }

    /// <summary>
    /// Adds what a source changes at a line: the difference between the state with it and what <paramref name="entries"/> add up to. Without the entry of the invoice
    /// nothing is added (its margin is not known yet; <see cref="FillAsync"/> books everything then).
    /// </summary>
    private static void Add(UsedDbContext db, List<MarginRecord> entries, Guid source, decimal quantity, decimal discount, Func<MarginRecord, MarginRecord> make)
    {
        if (entries.FirstOrDefault(e => e.Kind == MarginRecordKind.Sale) is not { } first || entries.Any(e => e.SourceAppId == source) || (quantity == 0m && discount == 0m))
        {
            return;
        }

        var sale = new MarginSale(first.Quantity, first.SalePrice, first.PurchasePrice, first.RatePercent);
        var now = MarginScheme.State(sale, entries.Sum(e => e.Quantity) + quantity, entries.Sum(e => e.Discount) + discount);
        var before = new MarginAmounts(
            entries.Sum(e => e.Quantity), entries.Sum(e => e.SalePrice), entries.Sum(e => e.PurchasePrice), entries.Sum(e => e.Margin), entries.Sum(e => e.MarginNet), entries.Sum(e => e.MarginVat));
        var entry = make(first);
        (entry.ItemAppId, entry.ItemNumber, entry.Name, entry.RatePercent, entry.Discount) = (first.ItemAppId, first.ItemNumber, first.Name, first.RatePercent, discount);
        db.Add(Entry(entry, now.Less(before)));
    }

    private static MarginRecord Entry(MarginRecord entry, MarginAmounts amounts)
    {
        (entry.Quantity, entry.SalePrice, entry.PurchasePrice) = (amounts.Quantity, amounts.SalePrice, amounts.PurchasePrice);
        (entry.Margin, entry.MarginNet, entry.MarginVat) = (amounts.Margin, amounts.MarginNet, amounts.MarginVat);
        return entry;
    }

    private static string Short(string name) => name.Length <= MarginRecord.NameLength ? name : name[..MarginRecord.NameLength];
}
