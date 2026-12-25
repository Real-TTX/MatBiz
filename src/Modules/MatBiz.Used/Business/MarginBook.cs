using System.Text.Json;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Used;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Domain.Used;
using MatBiz.Kernel.Documents;
using MatBiz.Used.Data;
using MatBiz.Used.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Used.Business;

/// <summary>
/// The one place that writes sales of single pieces and margins. An invoice, its credit notes and the cash discounts of its payments are one family, and whatever of it
/// is reported, the whole family is gone through in the order in which it happened (<see cref="MarginFamily"/>) and only what is missing is added: what is booked at once
/// and what is caught up later give the same figures, and everything may be asked twice. An entry is the difference between what counts with it and what the entries before
/// it add up to (<see cref="MarginScheme.State"/>); nothing is worked out anew from what a piece costs today. Whoever writes here holds the lock of the company
/// (<see cref="HoldAsync"/>), so of two invoices for one piece exactly one is issued.
/// </summary>
internal sealed class MarginBook(UsedScope scope)
{
    /// <summary>Lets the running transaction alone change pieces and margins of the company until it ends.</summary>
    public static Task HoldAsync(UsedDbContext db, CancellationToken ct) => db.LockAllAsync<MarginRecord>(ct);

    // ------------------------------------------------------------------------------------------------------------- documents

    /// <summary>
    /// Books an invoice or a credit note in the transaction of its issue. A piece that is sold already stops it. With a credit note the family is brought up to date, so a
    /// cash discount from before it is booked before it.
    /// </summary>
    public async Task IssuingAsync(UsedDbContext db, DocumentDto document, CancellationToken ct)
    {
        await BookPiecesAsync(db, document, issuing: true, ct);
        if (IsInvoice(document))
        {
            await FamilyAsync(db, new Family(document, [], []), issuing: true, ct);
        }
        else if (document.CounterOfId is { } invoice && (await db.MarginRecord.AnyAsync(r => r.InvoiceAppId == invoice, ct) || await db.MarginGap.AnyAsync(g => g.DocumentAppId == invoice, ct)))
        {
            using var system = scope.AsSystem();
            var known = await scope.Documents.IssuedAsync(new IssuedDocumentQuery(Types, Ids: await FamilyIdsAsync([invoice], ct)), ct);
            foreach (var family in await FamiliesAsync([.. known.Where(d => d.Id != document.Id), document], ct))
            {
                await FamilyAsync(db, family, issuing: false, ct);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>What a document does to the single pieces on it.</summary>
    private async Task BookPiecesAsync(UsedDbContext db, DocumentDto document, bool issuing, CancellationToken ct)
    {
        if (IsInvoice(document))
        {
            await SoldAsync(db, document, issuing, ct);
        }
        else if (document.TypeId == InvoicingDocuments.CreditNote && document.CounterOfId is not null)
        {
            await TakenBackAsync(db, document, ct);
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

    // ------------------------------------------------------------------------------------------------------------- margins

    /// <summary>
    /// Adds what is missing of a family: the sales of the invoice whose purchase price is known, then what its credit notes and cash discounts changed at them.
    /// </summary>
    private async Task FamilyAsync(UsedDbContext db, Family family, bool issuing, CancellationToken ct)
    {
        var invoice = family.Invoice;
        var lines = MarginLines(invoice).ToList();
        if (lines.Count == 0)
        {
            return;
        }

        var prices = NetOf(invoice, TaxCaseKeys.Margin);
        var booked = await db.MarginRecord.AsNoTracking().Where(r => r.InvoiceAppId == invoice.Id).OrderBy(r => r.Id).ToListAsync(ct);
        booked.AddRange(await SalesAsync(db, family, lines, prices, [.. booked.Where(r => r.Kind == MarginRecordKind.Sale).Select(r => r.LineAppId)], issuing, ct));
        var sales = booked.Where(r => r.Kind == MarginRecordKind.Sale).ToDictionary(r => r.LineAppId);
        var notes = family.Notes.ToDictionary(n => n.Id);
        var payments = family.Payments.ToDictionary(p => p.Id);
        var missing = MarginFamily.Missing(
            [.. lines.Select(l => new MarginFamilyLine(l.Id, l.Quantity, prices[l.Id], sales.TryGetValue(l.Id, out var s) ? new MarginSale(s.Quantity, s.SalePrice, s.PurchasePrice, s.RatePercent) : null))],
            Facts(family, booked),
            [.. booked.Select(r => new MarginEntry(r.SourceAppId, r.LineAppId, r.Discount, new MarginAmounts(r.Quantity, r.SalePrice, r.PurchasePrice, r.Margin, r.MarginNet, r.MarginVat)))]);
        foreach (var entry in missing)
        {
            var sale = sales[entry.Line];
            db.Add(Entry(notes.TryGetValue(entry.Source, out var note) ? Of(note, sale) : Of(payments[entry.Source], sale), sale, entry.Discount, entry.Amounts));
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The entries of the sales that have none yet; a line whose margin cannot be worked out is noted as a gap, unless nothing is left of it. <paramref name="issuing"/>:
    /// the invoice is being issued right now, so the price at the piece is that of the piece sold, whatever its day.
    /// </summary>
    private async Task<List<MarginRecord>> SalesAsync(
        UsedDbContext db, Family family, List<DocumentLineDto> lines, Dictionary<Guid, decimal> prices, HashSet<Guid> known, bool issuing, CancellationToken ct)
    {
        var sales = new List<MarginRecord>();
        if (lines.TrueForAll(l => known.Contains(l.Id)))
        {
            return sales;
        }

        var invoice = family.Invoice;
        var gaps = await db.MarginGap.Where(g => g.DocumentAppId == invoice.Id).ToDictionaryAsync(g => g.LineAppId, ct);
        var items = await PiecesAsync(db, lines, ct);
        var profile = await scope.Taxes.ForCompanyAsync(ct);

        // what the company was on the day of the invoice, as the invoice has it: it may have changed since
        var smallBusiness = invoice.Seller?.SmallBusiness ?? await scope.IsSmallBusinessAsync(ct);
        var currency = await scope.CurrencyAsync(ct);
        foreach (var line in lines.Where(l => !known.Contains(l.Id)))
        {
            var gap = gaps.GetValueOrDefault(line.Id);
            var item = line.ItemId is { } id ? items.GetValueOrDefault(id) : null;

            // afterwards a price from after the sale is that of another purchase of the piece
            var own = item is { PurchasePrice: not null } && (issuing || !(item.PurchaseDate > invoice.DocumentDate)) ? item : null;
            var piece = gap?.PurchasePrice ?? own?.PurchasePrice;
            decimal? rate = smallBusiness ? 0m : line.RateClass is { } rateClass ? profile.Rate(rateClass, invoice.SupplyDate ?? invoice.DocumentDate)?.Percent : null;
            MarginGapReason? missing = invoice.Currency != currency ? MarginGapReason.Currency
                : piece is null ? line.ItemId is null ? MarginGapReason.Item : MarginGapReason.PurchasePrice
                : rate is null ? MarginGapReason.Rate
                : null;
            if (missing is { } reason)
            {
                if (IsSettled(family, line, reason))
                {
                    if (gap is not null)
                    {
                        db.Remove(gap);
                    }

                    continue;
                }

                if (gap is null)
                {
                    gap = new MarginGap { DocumentAppId = invoice.Id, LineAppId = line.Id };
                    db.Add(gap);
                }

                (gap.DocumentNumber, gap.DocumentDate, gap.SupplyDate, gap.TaxDay) = (invoice.Number, invoice.DocumentDate, SupplyOf(invoice), SupplyOf(invoice));
                gap.Steps = JsonSerializer.Serialize(StepsOf(family, line));
                (gap.ItemAppId, gap.ItemNumber, gap.Name) = (line.ItemId, line.ItemNumber, Short(line.Name));
                (gap.Quantity, gap.SalePrice, gap.RatePercent, gap.Reason) = (line.Quantity, prices[line.Id], rate, reason);
                continue;
            }

            if (gap is not null)
            {
                db.Remove(gap);
            }

            var sale = new MarginSale(line.Quantity, prices[line.Id], TaxMath.Round(piece!.Value * line.Quantity), rate!.Value);
            var entry = new MarginRecord
            {
                Kind = MarginRecordKind.Sale, SourceAppId = invoice.Id, InvoiceAppId = invoice.Id, LineAppId = line.Id, DocumentAppId = invoice.Id, DocumentType = invoice.TypeId,
                DocumentNumber = invoice.Number, DocumentDate = invoice.DocumentDate, SupplyDate = SupplyOf(invoice), TaxDay = SupplyOf(invoice),
                ItemAppId = line.ItemId, ItemNumber = line.ItemNumber, Name = Short(line.Name), RatePercent = sale.RatePercent, VoucherAppId = gap?.PurchasePrice is null ? own?.VoucherAppId : null,
            };
            db.Add(Entry(entry, entry, 0m, MarginScheme.State(sale, sale.Quantity)));
            sales.Add(entry);
        }

        return sales;
    }

    /// <summary>
    /// Whether nothing is missing at a line without a margin, because its credit notes took all of it back. When they lie in a later month, by any of the days a period can go by, the
    /// margin is missing in the month of the invoice all the same and is taken back in theirs, so whoever can enter a price is still asked for it.
    /// </summary>
    private static bool IsSettled(Family family, DocumentLineDto line, MarginGapReason reason)
    {
        var notes = family.Notes.Where(n => Items(n).Any(l => l.SourceLineId == line.Id)).ToList();
        return notes.Count > 0
            && line.Quantity + notes.SelectMany(Items).Where(l => l.SourceLineId == line.Id).Sum(l => l.Quantity) == 0m
            && (!MarginService.CanClose(reason) || notes.TrueForAll(n => SameMonth(n.DocumentDate, family.Invoice.DocumentDate) && SameMonth(SupplyOf(n), SupplyOf(family.Invoice)) && SameMonth(TaxDayOf(n, SupplyOf(family.Invoice)), SupplyOf(family.Invoice))));

        static bool SameMonth(DateOnly a, DateOnly b) => (a.Year, a.Month) == (b.Year, b.Month);
    }

    /// <summary>What happened to a line without a margin after the sale, so that whoever asks for a period hears whether something of it is missing there.</summary>
    private static List<MarginGapStep> StepsOf(Family family, DocumentLineDto line)
    {
        var documents = family.Notes.Select(n => n.Id).Append(family.Invoice.Id).ToHashSet();
        return
        [
            .. family.Notes.Select(n => new MarginGapStep(TaxDayOf(n, SupplyOf(family.Invoice)), Items(n).Where(l => l.SourceLineId == line.Id).Sum(l => l.Quantity), 0m)).Where(s => s.Quantity != 0m),
            .. family.Payments.Select(p => new MarginGapStep(p.Date, 0m, DiscountOf(p, documents))).Where(s => s.Discount != 0m),
        ];
    }

    /// <summary>
    /// What happened to the invoice. A cash discount lowers what the customer pays, and so the margin, on the day of its payment (to be checked by a tax adviser); taking it
    /// back raises it again. It may stand at a credit note of the invoice.
    /// </summary>
    private static List<MarginFact> Facts(Family family, List<MarginRecord> booked)
    {
        var documents = family.Notes.Select(n => n.Id).Append(family.Invoice.Id).ToHashSet();
        var facts = family.Notes.Select(n => new MarginFact(n.Id, n.IssuedAt ?? DateTime.MaxValue)
        {
            Quantities = Items(n).Where(l => l.SourceLineId is not null).GroupBy(l => l.SourceLineId!.Value).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity)),
        }).ToList();
        facts.AddRange(family.Payments.Select(p => new MarginFact(p.Id, p.BookedAt ?? DateTime.MaxValue) { Discount = DiscountOf(p, documents), Reverses = p.ReversesId }).Where(f => f.Discount != 0m));

        // a booking the payments do not tell of (their module is off now) counts as it was booked
        var told = facts.Select(f => f.Source).ToHashSet();
        facts.AddRange(booked.Where(r => r.Kind == MarginRecordKind.CashDiscount && !told.Contains(r.SourceAppId)).GroupBy(r => r.SourceAppId)
            .Select(g => new MarginFact(g.Key, g.Min(r => r.CreateDate)) { Discount = g.Sum(r => r.Discount) }));
        return facts;
    }

    /// <summary>The part of the cash discount of a payment on <paramref name="documents"/> that belongs to the margin scheme.</summary>
    private static decimal DiscountOf(ReceivedPaymentDto payment, HashSet<Guid> documents) => payment.Allocations
        .Where(a => a.Kind == AllocationKind.CashDiscount && documents.Contains(a.DocumentAppId))
        .Sum(a => a.Taxes.Where(t => t.TaxCase == TaxCaseKeys.Margin).Sum(t => t.Gross));

    // ------------------------------------------------------------------------------------------------------------- afterwards

    /// <summary>An event of the outbox: the document is booked if its issue did not do so (the module came on in between).</summary>
    public async Task DocumentAsync(Guid id, CancellationToken ct)
    {
        using var system = scope.AsSystem();
        if (await scope.Documents.GetAsync(id, ct) is { IssuedAt: not null } document && (IsInvoice(document) ? document.Id : document.CounterOfId) is { } invoice)
        {
            await UpdateAsync([invoice], null, ct);
        }
    }

    /// <summary>An event of the outbox: the cash discounts of a payment, written at <paramref name="at"/> (UTC).</summary>
    public async Task PaymentAsync(ReceivedPaymentDto payment, DateTime at, CancellationToken ct)
    {
        var ids = payment.Allocations.Where(a => a.Kind == AllocationKind.CashDiscount && a.Taxes.Any(t => t.TaxCase == TaxCaseKeys.Margin && t.Gross != 0m)).Select(a => a.DocumentAppId).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        using var system = scope.AsSystem();
        var documents = await scope.Documents.IssuedAsync(new IssuedDocumentQuery(Types, Ids: ids), ct);
        await UpdateAsync([.. documents.Select(d => IsInvoice(d) ? d.Id : d.CounterOfId).OfType<Guid>().Distinct()], payment with { BookedAt = payment.BookedAt ?? at }, ct);
    }

    /// <summary>
    /// What happened while the module was off, or before it was ever on: every invoice with its credit notes and cash discounts. What is booked already changes nothing.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        using var system = scope.AsSystem();
        var documents = await scope.Documents.IssuedAsync(new IssuedDocumentQuery(Types), ct);
        await InTransactionAsync(async db => await UpdateAsync(db, documents, await FamiliesAsync(documents, ct), ct), ct);
    }

    /// <summary>
    /// Books the sales that waited for what <paramref name="item"/> cost (null: for anything), each with its credit notes and cash discounts. A sale whose price is still
    /// not known stays a gap.
    /// </summary>
    public async Task FillAsync(Guid? item, CancellationToken ct)
    {
        var waiting = await scope.Db.MarginGap.AsNoTracking().Where(g => item == null || g.ItemAppId == item).Select(g => g.DocumentAppId).Distinct().ToListAsync(ct);
        using var system = scope.AsSystem();
        await UpdateAsync(waiting, null, ct);
    }

    /// <summary>Brings the families of <paramref name="invoices"/> up to date. What they are is read while the lock is held, so nothing is booked from an older state.</summary>
    private async Task UpdateAsync(IReadOnlyCollection<Guid> invoices, ReceivedPaymentDto? payment, CancellationToken ct)
    {
        if (invoices.Count == 0)
        {
            return;
        }

        await InTransactionAsync(
            async db =>
            {
                var documents = await scope.Documents.IssuedAsync(new IssuedDocumentQuery(Types, Ids: await FamilyIdsAsync(invoices, ct)), ct);
                await UpdateAsync(db, documents, await FamiliesAsync(documents, ct, payment), ct);
            },
            ct);
    }

    private async Task UpdateAsync(UsedDbContext db, IReadOnlyList<DocumentDto> documents, List<Family> families, CancellationToken ct)
    {
        foreach (var document in documents)
        {
            await BookPiecesAsync(db, document, issuing: false, ct);
        }

        foreach (var family in families)
        {
            await FamilyAsync(db, family, issuing: false, ct);
        }
    }

    /// <summary>The invoices and their credit notes.</summary>
    private async Task<List<Guid>> FamilyIdsAsync(IReadOnlyCollection<Guid> invoices, CancellationToken ct)
    {
        var ids = new List<Guid>(invoices);
        foreach (var invoice in invoices)
        {
            ids.AddRange((await scope.Documents.ChainAsync(invoice, ct)).Counters.Select(c => c.Id));
        }

        return ids;
    }

    /// <summary>The families with lines under the margin scheme among <paramref name="documents"/>, with their payments.</summary>
    private async Task<List<Family>> FamiliesAsync(IReadOnlyList<DocumentDto> documents, CancellationToken ct, ReceivedPaymentDto? payment = null)
    {
        var invoices = documents.Where(d => IsInvoice(d) && MarginLines(d).Any()).ToList();
        var notes = documents.Where(d => !IsInvoice(d) && d.CounterOfId is not null).ToLookup(d => d.CounterOfId!.Value);
        var ids = invoices.SelectMany(i => notes[i.Id].Append(i)).Select(d => d.Id).ToList();
        List<ReceivedPaymentDto> payments = ids.Count > 0 && scope.Receivables is { Available: true } receivables ? [.. await receivables.PaymentsOfAsync(ids, ct)] : [];
        if (payment is not null && payments.TrueForAll(p => p.Id != payment.Id))
        {
            payments.Add(payment);
        }

        var byDocument = payments.SelectMany(p => p.Allocations.Where(a => a.Kind == AllocationKind.CashDiscount).Select(a => a.DocumentAppId).Distinct().Select(d => (Document: d, Payment: p)))
            .ToLookup(p => p.Document, p => p.Payment);
        return [.. invoices.Select(i => new Family(i, [.. notes[i.Id]], [.. notes[i.Id].Append(i).SelectMany(d => byDocument[d.Id]).DistinctBy(p => p.Id)]))];
    }

    /// <summary>An invoice with its issued credit notes and the payments with a cash discount on one of them.</summary>
    private sealed record Family(DocumentDto Invoice, IReadOnlyList<DocumentDto> Notes, IReadOnlyList<ReceivedPaymentDto> Payments);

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

    private static readonly string[] Types = [InvoicingDocuments.Invoice, InvoicingDocuments.CreditNote];

    private static bool IsInvoice(DocumentDto document) => document.TypeId == InvoicingDocuments.Invoice && document.Kind == DocumentKind.Regular;

    private static IEnumerable<DocumentLineDto> MarginLines(DocumentDto document) => Items(document).Where(l => l.TaxCase == TaxCaseKeys.Margin);

    public static IEnumerable<DocumentLineDto> Items(DocumentDto document) => document.Lines.Where(l => l.Kind == DocumentLineKind.Item);

    /// <summary>The day that puts a document into a period by its supply, as the readers of the core have it.</summary>
    public static DateOnly SupplyOf(DocumentDto document) => document.SupplyDateTo ?? document.SupplyDate ?? document.DocumentDate;

    /// <summary>The day the tax of a credit note counts; <paramref name="invoice"/> is that of its invoice.</summary>
    private static DateOnly TaxDayOf(DocumentDto note, DateOnly invoice) => TaxDay.OfSale(note.Kind, note.DocumentDate, note.SupplyDate, note.SupplyDateTo, invoice);

    private static async Task<Dictionary<Guid, UsedItem>> PiecesAsync(UsedDbContext db, IEnumerable<DocumentLineDto> lines, CancellationToken ct)
    {
        var ids = lines.Where(l => l.ItemId is not null).Select(l => l.ItemId!.Value).Distinct().ToList();
        return await db.UsedItem.Where(i => ids.Contains(i.AppId)).ToDictionaryAsync(i => i.AppId, ct);
    }

    private static MarginRecord Of(DocumentDto note, MarginRecord sale) => new()
    {
        Kind = MarginRecordKind.CreditNote, SourceAppId = note.Id, InvoiceAppId = sale.InvoiceAppId, LineAppId = sale.LineAppId, DocumentAppId = note.Id, DocumentType = note.TypeId,
        DocumentNumber = note.Number, DocumentDate = note.DocumentDate, SupplyDate = SupplyOf(note),
        TaxDay = TaxDayOf(note, sale.TaxDay),
    };

    private static MarginRecord Of(ReceivedPaymentDto payment, MarginRecord sale) => new()
    {
        Kind = MarginRecordKind.CashDiscount, SourceAppId = payment.Id, InvoiceAppId = sale.InvoiceAppId, LineAppId = sale.LineAppId, DocumentAppId = sale.DocumentAppId, DocumentType = sale.DocumentType,
        DocumentNumber = sale.DocumentNumber, DocumentDate = payment.Date, SupplyDate = payment.Date, TaxDay = payment.Date,
    };

    private static MarginRecord Entry(MarginRecord entry, MarginRecord sale, decimal discount, MarginAmounts amounts)
    {
        (entry.ItemAppId, entry.ItemNumber, entry.Name, entry.RatePercent, entry.Discount) = (sale.ItemAppId, sale.ItemNumber, sale.Name, sale.RatePercent, discount);
        (entry.Quantity, entry.SalePrice, entry.PurchasePrice) = (amounts.Quantity, amounts.SalePrice, amounts.PurchasePrice);
        (entry.Margin, entry.MarginNet, entry.MarginVat) = (amounts.Margin, amounts.MarginNet, amounts.MarginVat);
        return entry;
    }

    private static string Short(string name) => name.Length <= MarginRecord.NameLength ? name : name[..MarginRecord.NameLength];
}
