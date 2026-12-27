using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Stock;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tracking.Business;

/// <summary>
/// Follows the journal of the stock, item by item and in its order (<see cref="IStockJournal"/>), and writes down which numbers each movement moved. An event only wakes
/// it: what came twice, late or while the module was off changes nothing, for the place it read to is kept in the transaction of the entries. The stock booked already, so
/// nothing is refused here: what no number is known for, or a number that cannot be, waits as an entry of its own, and the entries of a movement always give its quantity.
/// </summary>
internal sealed partial class JournalFollower(TrackingScope scope, LineClaims claims, ILogger<JournalFollower> logger)
{
    /// <summary>The movements of one transaction.</summary>
    private const int Batchful = 200;

    private readonly TrackingLedger _ledger = new(scope);

    private readonly Dictionary<Guid, DocumentDto?> _documents = [];

    private IReadOnlyDictionary<Guid, string>? _places;

    private TrackingDbContext Db => scope.Db;

    /// <summary>
    /// Follows every tracked item: after the module was off, and now and then in case an event got lost. An item that cannot be read stops none of the others: it is
    /// tried again the next time.
    /// </summary>
    public async Task CatchUpAllAsync(CancellationToken ct)
    {
        foreach (var item in await Db.ItemTracking.AsNoTracking().Where(t => t.Mode != TrackingMode.None).OrderBy(t => t.Id).Select(t => t.ItemAppId).ToListAsync(ct))
        {
            try
            {
                await CatchUpAsync(item, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                NotFollowed(ex, item);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "The journal of the item {Item} could not be followed.")]
    private partial void NotFollowed(Exception ex, Guid item);

    /// <summary>Follows the journal of an item to its end. As the system: which numbers a movement moved does not depend on who asks.</summary>
    /// <returns>The movements it wrote down.</returns>
    public async Task<int> CatchUpAsync(Guid item, CancellationToken ct)
    {
        if (scope.Actor.CompanyId is not { } company || !scope.Journal.Available)
        {
            return 0;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        _documents.Clear();
        _places = null;
        var done = 0;
        while (true)
        {
            Db.ChangeTracker.Clear();
            await using var transaction = await scope.HoldAsync(item, ct);
            var setup = await scope.SetupAsync(item, ct);
            if (setup is null || setup.Mode == TrackingMode.None || await Db.TrackingPosition.FirstOrDefaultAsync(p => p.ItemAppId == item, ct) is not { } position)
            {
                return done;
            }

            var read = await scope.Journal.AfterAsync(item, position.Sequence, Batchful, ct);
            var entries = read.ToList();

            // the two halves of a transfer are read together
            if (read.Count == Batchful && entries[^1] is { Kind: StockMovementKind.Transfer, Quantity: < 0m })
            {
                entries.RemoveAt(entries.Count - 1);
            }

            if (entries.Count == 0)
            {
                return done;
            }

            for (var at = 0; at < entries.Count; at++)
            {
                var movement = entries[at].MovementId;
                if (at + 1 < entries.Count && AreHalves(entries[at], entries[at + 1]))
                {
                    await TransferAsync(entries[at], entries[at + 1], setup, ct);
                    at++;
                }
                else
                {
                    await FollowAsync(entries[at], setup, ct);
                }

                await claims.ReleaseAsync(item, Db.TrackingEntry.Local.Where(t => t.MovementAppId == movement), ct);
                await Db.SaveChangesAsync(ct);
            }

            if (setup.Mode == TrackingMode.Serial)
            {
                await SettlePartsAsync(item, ct);
            }

            position.Sequence = entries[^1].Sequence;
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            done += entries.Count;
            if (read.Count < Batchful)
            {
                return done;
            }
        }
    }

    /// <summary>
    /// A part of a piece has no serial number (a count of 1.5, a transfer of a half) and would wait for ever. Once such movements cancel each other out where they were
    /// booked, nothing is left to name and they are settled; when only all that waits together does, all of it.
    /// </summary>
    private async Task SettlePartsAsync(Guid item, CancellationToken ct)
    {
        var waiting = await Db.TrackingEntry.Where(t => t.ItemAppId == item && t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict))
            .OrderBy(t => t.Id).ToListAsync(ct);
        var parts = waiting.Where(t => decimal.Truncate(t.Quantity) != t.Quantity).ToList();
        if (parts.Count == 0)
        {
            return;
        }

        var settled = Balanced(parts) ? parts : Balanced(waiting) ? waiting : [];
        foreach (var entry in settled)
        {
            var offset = TrackingLedger.Like(entry, entry.Quantity, TrackingEntryState.Offset);
            entry.ReplacedById = offset.AppId;
            Db.TrackingEntry.Add(offset);
        }

        await Db.SaveChangesAsync(ct);

        static bool Balanced(IReadOnlyList<TrackingEntry> entries) => entries.GroupBy(e => e.LocationAppId).All(g => g.Sum(e => e.Quantity) == 0m);
    }

    private static bool AreHalves(StockJournalEntry one, StockJournalEntry other) =>
        one.Kind == StockMovementKind.Transfer && other.Kind == StockMovementKind.Transfer && one.Quantity < 0m && one.Quantity == -other.Quantity
        && one.ReferenceId == other.LocationId && other.ReferenceId == one.LocationId;

    // ------------------------------------------------------------------------------------------------------------- one movement

    private async Task FollowAsync(StockJournalEntry movement, ItemTracking setup, CancellationToken ct)
    {
        var facts = await FactsAsync(movement, ct);
        var refusals = new List<Refusal>();
        var (left, waits) = await TakeBackAsync(movement, facts, setup.Mode, refusals, ct);
        var unnamed = 0m;
        if (left != 0m)
        {
            var numbers = await NumbersAsync(movement, facts, setup.Mode, ct);
            var moved = setup.Mode == TrackingMode.Serial
                ? await _ledger.SerialsAsync(facts, left, numbers.Serials, ct)
                : await _ledger.BatchesAsync(facts, left, numbers.Parts(movement.Quantity).Where(p => p.Number.Length > 0), null, ct);
            refusals.AddRange(moved.Refusals);
            waits += left - moved.Quantity;
            unnamed = Math.Max(0m, Math.Abs(left) - (setup.Mode == TrackingMode.Serial ? numbers.Serials.Count : numbers.Parts(movement.Quantity).Where(p => p.Number.Length > 0).Sum(p => p.Quantity)));
        }

        Wait(facts, waits, refusals, unnamed);
    }

    /// <summary>What nobody named, or cannot be, waits as one entry.</summary>
    private void Wait(TrackingEntry facts, decimal quantity, List<Refusal> refusals, decimal unnamed = 0m)
    {
        if (quantity == 0m)
        {
            return;
        }

        var entry = TrackingLedger.Like(facts, quantity, refusals.Count == 0 ? TrackingEntryState.Open : TrackingEntryState.Conflict);
        if (refusals.Count > 0)
        {
            entry.Wanted = string.Join('\n', refusals.Select(r => r.Number).Distinct(StringComparer.Ordinal));
            entry.Unnamed = unnamed;
            entry.ReasonKey = refusals[0].Key;
            entry.ReasonArgs = string.Join('\n', refusals[0].Args);
        }

        Db.TrackingEntry.Add(entry);
    }

    private async Task<TrackingEntry> FactsAsync(StockJournalEntry movement, CancellationToken ct)
    {
        _places ??= await scope.PlacesAsync(ct);
        var isPlace = movement.Kind == StockMovementKind.Transfer;
        var document = isPlace ? null : await DocumentAsync(movement.DocumentType, movement.DocumentId, ct);

        // a record of another module that is for a contact names it itself
        var contact = !isPlace && document is null && movement.DocumentId is { } record
            ? (await scope.Records.ContactsAsync(movement.DocumentType, [record], ct)).GetValueOrDefault(record)
            : null;
        return new TrackingEntry
        {
            MovementAppId = movement.MovementId,
            Sequence = movement.Sequence,
            ItemAppId = movement.ItemId,
            LocationAppId = movement.LocationId,
            LocationName = _places.GetValueOrDefault(movement.LocationId),
            Kind = movement.Kind,
            Quantity = movement.Quantity,
            DocumentType = isPlace ? null : movement.DocumentType,
            DocumentAppId = isPlace ? null : movement.DocumentId,
            DocumentNumber = isPlace ? null : Short(document?.Number ?? movement.ReferenceLabel, TrackingEntry.LabelLength),
            ContactAppId = document?.ContactId ?? contact?.ContactId,
            ContactName = Short(document?.Contact?.Name ?? contact?.Name, TrackingEntry.NameLength),
            Booking = movement.Booking,
            MovementDate = movement.MovementDate,
            BookedAt = scope.Now,
        };
    }

    private static string? Short(string? text, int max) => text is null || text.Length <= max ? text : text[..max];

    private async Task<DocumentDto?> DocumentAsync(string? type, Guid? id, CancellationToken ct)
    {
        if (id is not { } document || scope.Types.Find(type) is null)
        {
            return null;
        }

        if (!_documents.TryGetValue(document, out var known))
        {
            // it may be gone, or its module off by now: the movement stays, without its numbers
            try
            {
                known = await scope.Documents.GetAsync(document, ct);
            }
            catch (BizException)
            {
                known = null;
            }

            _documents[document] = known;
        }

        return known;
    }

    // ------------------------------------------------------------------------------------------------------------- what a movement takes back

    /// <summary>
    /// A document whose goods move once more the other way (a cancelled delivery note, a goods receipt taken back) takes back what its first booking moved: the same
    /// numbers. What still waited then is settled with it. Numbers of the other kind (the item was tracked in another way then) are nobody's any more: what comes back waits.
    /// </summary>
    /// <returns>What is left for the numbers of the document, and what waits because a number is not there any more.</returns>
    private async Task<(decimal Left, decimal Waits)> TakeBackAsync(StockJournalEntry movement, TrackingEntry facts, TrackingMode mode, List<Refusal> refusals, CancellationToken ct)
    {
        if (movement is not { Booking: not null, DocumentId: not null, Kind: StockMovementKind.Receipt or StockMovementKind.Issue })
        {
            return (movement.Quantity, 0m);
        }

        // a record that books several times (a production order in parts, E-08) says which of them it takes back
        var reverses = movement.Reverses;
        var before = await Db.TrackingEntry.Include(t => t.Batch).Include(t => t.Serial)
            .Where(t => reverses == null || t.Booking == reverses)
            .Where(t => t.ItemAppId == movement.ItemId && t.DocumentAppId == movement.DocumentId && t.DocumentType == movement.DocumentType && t.Booking != movement.Booking
                        && t.ReplacedById == null && t.ReversalOfId == null && t.State != TrackingEntryState.Offset
                        && (t.State != TrackingEntryState.Assigned || (mode == TrackingMode.Serial ? t.SerialId != null : t.BatchId != null)))
            .OrderBy(t => t.Sequence).ThenBy(t => t.Id).ToListAsync(ct);
        if (before.Count == 0)
        {
            return (movement.Quantity, 0m);
        }

        var ids = before.Select(t => t.AppId).ToList();
        var back = await Db.TrackingEntry.AsNoTracking().Where(t => t.ReversalOfId != null && ids.Contains(t.ReversalOfId.Value) && t.ReplacedById == null)
            .GroupBy(t => t.ReversalOfId!.Value).Select(g => new { g.Key, Sum = g.Sum(t => t.Quantity) }).ToDictionaryAsync(g => g.Key, g => g.Sum, ct);
        var open = before.Select(t => (Entry: t, Remains: t.Quantity + back.GetValueOrDefault(t.AppId))).Where(t => t.Remains != 0m).ToList();
        var waits = 0m;

        // what one booking brought both ways at a location is taken back in one sum: all of it goes back then, what comes in first
        var here = open.Where(t => t.Entry.LocationAppId == movement.LocationId).ToList();
        if (here.Exists(t => Math.Sign(t.Remains) == Math.Sign(movement.Quantity)) && here.Sum(t => t.Remains) == -movement.Quantity)
        {
            foreach (var (entry, rest) in here.OrderBy(t => t.Remains > 0m))
            {
                waits += await ReverseAsync(entry, rest, facts, refusals, ct);
            }

            return (0m, waits);
        }

        var moved = open.GroupBy(t => t.Entry.MovementAppId).ToDictionary(g => g.Key, g => g.Sum(t => t.Remains));
        var left = movement.Quantity;
        foreach (var (entry, rest) in open.Where(t => Math.Sign(t.Remains) != Math.Sign(movement.Quantity))
                     .OrderByDescending(t => t.Entry.LocationAppId == movement.LocationId).ThenByDescending(t => moved[t.Entry.MovementAppId] == -movement.Quantity))
        {
            if (left == 0m)
            {
                break;
            }

            // what waits at another location waits there still: the numbers of both are asked for
            var part = Math.Sign(rest) * Math.Min(Math.Abs(rest), Math.Abs(left));
            if ((entry.State != TrackingEntryState.Assigned && entry.LocationAppId != movement.LocationId) || (entry.SerialId is not null && part != rest))
            {
                continue;
            }

            waits += await ReverseAsync(entry, part, facts, refusals, ct);
            left += part;
        }

        // the document's own numbers are those of its first booking: what is left of a movement that takes back has none
        return left == movement.Quantity ? (left, waits) : (0m, waits + left);
    }

    /// <summary>Takes back <paramref name="part"/> of an entry (with its sign).</summary>
    /// <returns>What could not be taken back and waits.</returns>
    private async Task<decimal> ReverseAsync(TrackingEntry entry, decimal part, TrackingEntry facts, List<Refusal> refusals, CancellationToken ct)
    {
        if (entry.State != TrackingEntryState.Assigned)
        {
            await SettleAsync(entry, part, facts, ct);
            return 0m;
        }

        var moved = new Moved();
        if (entry.Batch is { } batch)
        {
            await _ledger.BatchAsync(facts, -part, batch, moved, ct);
        }
        else if (entry.Serial is { } serial && await _ledger.SerialAsync(facts, part < 0m, serial.Number, moved, ct) is not null)
        {
            var back = TrackingLedger.Like(facts, -part, TrackingEntryState.Assigned);
            back.Serial = serial;
            Db.TrackingEntry.Add(back);
            moved.Entries.Add(back);
        }

        foreach (var made in moved.Entries)
        {
            made.ReversalOfId = entry.AppId;
            made.LineAppId = entry.LineAppId;
        }

        refusals.AddRange(moved.Refusals);
        return -part - moved.Quantity;
    }

    /// <summary>What never had a number and goes back needs none any more: both are settled, the rest waits on.</summary>
    private async Task SettleAsync(TrackingEntry entry, decimal part, TrackingEntry facts, CancellationToken ct)
    {
        var settled = TrackingLedger.Like(entry, part, TrackingEntryState.Offset);
        entry.ReplacedById = settled.AppId;
        await Db.SaveChangesAsync(ct);
        Db.TrackingEntry.Add(settled);
        if (entry.Quantity - part is var rest and not 0m)
        {
            var waiting = TrackingLedger.Like(entry, rest, entry.State);
            (waiting.Wanted, waiting.Unnamed, waiting.ReasonKey, waiting.ReasonArgs) = (entry.Wanted, Math.Min(entry.Unnamed, Math.Abs(rest)), entry.ReasonKey, entry.ReasonArgs);
            Db.TrackingEntry.Add(waiting);
        }

        var back = TrackingLedger.Like(facts, -part, TrackingEntryState.Offset);
        back.ReversalOfId = settled.AppId;
        Db.TrackingEntry.Add(back);
    }

    // ------------------------------------------------------------------------------------------------------------- the numbers of a movement

    /// <summary>The numbers of a movement: those of the booking itself, else those of the line of the document it stands for; none when nobody named any.</summary>
    private async Task<TrackingNumbers> NumbersAsync(StockJournalEntry movement, TrackingEntry facts, TrackingMode mode, CancellationToken ct)
    {
        if (movement.Extensions.TryGetValue(TrackingNames.Numbers, out var own) && TrackingNumbers.Read(own) is { IsEmpty: false } typed)
        {
            return typed;
        }

        if (await DocumentAsync(movement.DocumentType, movement.DocumentId, ct) is not { } document)
        {
            return TrackingNumbers.None;
        }

        if (document.TypeId == SalesDocuments.Order)
        {
            return await OfDeliveriesAsync(document, movement, mode, ct);
        }

        // each line is one movement; the numbers of a line are those of the goods going its way, never of what comes back
        var taken = await Db.TrackingEntry.AsNoTracking()
            .Where(t => t.DocumentAppId == document.Id && t.Booking == movement.Booking && t.MovementAppId != movement.MovementId && t.LineAppId != null).Select(t => t.LineAppId!.Value).ToListAsync(ct);
        var lines = LinesOf(document, movement).Where(l => !taken.Contains(l.Id)).ToList();
        var line = lines.FirstOrDefault(l => StockRules.Round(Math.Abs(l.Quantity)) == Math.Abs(movement.Quantity)) ?? lines.FirstOrDefault();
        facts.LineAppId = line?.Id;
        return TrackingLineExtension.Of(line, movement.ItemId);
    }

    /// <summary>The goods of an order went out with the order itself: its delivery notes name the numbers. What left with the order or one of the notes before is not taken again.</summary>
    private async Task<TrackingNumbers> OfDeliveriesAsync(DocumentDto order, StockJournalEntry movement, TrackingMode mode, CancellationToken ct)
    {
        var numbers = new List<TrackingNumbers>();
        List<Guid> documents = [order.Id];
        foreach (var successor in (await scope.Documents.ChainAsync(order.Id, ct)).Successors.Where(d => d is { TypeId: SalesDocuments.Delivery, Phase: DocumentPhase.Issued }).OrderBy(d => d.Number, StringComparer.Ordinal))
        {
            documents.Add(successor.Id);
            if (await DocumentAsync(successor.TypeId, successor.Id, ct) is { } delivery)
            {
                numbers.AddRange(LinesOf(delivery, movement).Select(l => TrackingLineExtension.Of(l, movement.ItemId) is var line ? line with { Batches = [.. line.Parts(l.Quantity).Select(p => new BatchRow(p.Number, p.Quantity, p.BestBefore))] } : line));
            }
        }

        if (numbers.Count == 0)
        {
            return TrackingNumbers.None;
        }

        var used = await Db.TrackingEntry.AsNoTracking()
            .Where(t => t.DocumentAppId != null && documents.Contains(t.DocumentAppId.Value) && t.ItemAppId == movement.ItemId && t.State == TrackingEntryState.Assigned && t.ReplacedById == null)
            .Select(t => new { Serial = t.Serial!.Number, Batch = t.Batch!.Number, t.Quantity }).ToListAsync(ct);
        if (mode == TrackingMode.Serial)
        {
            var gone = used.Where(u => u.Serial != null).GroupBy(u => u.Serial, StringComparer.Ordinal).Where(g => g.Sum(u => u.Quantity) < 0m).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
            return new TrackingNumbers(movement.ItemId, [.. numbers.SelectMany(n => n.Serials).Where(n => !gone.Contains(n))], []);
        }

        var took = used.Where(u => u.Batch != null).GroupBy(u => u.Batch, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(u => u.Quantity), StringComparer.Ordinal);
        return new TrackingNumbers(movement.ItemId, [],
        [
            .. TrackingRules.Merge(numbers.SelectMany(n => n.Batches).Where(b => b.Number is { Length: > 0 }).Select(b => new BatchPart(b.Number!, b.Quantity ?? 0m)))
                .Select(p => new BatchRow(p.Number, p.Quantity + took.GetValueOrDefault(p.Number), null)).Where(b => b.Quantity > 0m),
        ]);
    }

    /// <summary>The lines of the item whose goods go the way of the movement.</summary>
    private IEnumerable<DocumentLineDto> LinesOf(DocumentDto document, StockJournalEntry movement)
    {
        var direction = scope.Types.Find(document.TypeId)?.Definition.Direction == TaxDirection.Input ? 1 : -1;
        return document.Lines.Where(l => l.ItemId == movement.ItemId && Math.Sign(l.Quantity) * direction == Math.Sign(movement.Quantity));
    }

    // ------------------------------------------------------------------------------------------------------------- transfers

    /// <summary>
    /// A transfer carries its numbers along where there is no doubt which: those of the booking, everything that lies there, or the one batch that does. Else somebody says
    /// it, once for both halves.
    /// </summary>
    private async Task TransferAsync(StockJournalEntry goes, StockJournalEntry comes, ItemTracking setup, CancellationToken ct)
    {
        var from = await FactsAsync(goes, ct);
        var to = await FactsAsync(comes, ct);
        (from.PairMovementAppId, to.PairMovementAppId) = (to.MovementAppId, from.MovementAppId);
        var numbers = await CarriedAsync(goes, setup.Mode, ct);
        var refusals = new List<Refusal>();
        var moved = setup.Mode == TrackingMode.Serial
            ? await _ledger.SerialsAsync(from, goes.Quantity, numbers.Serials, ct)
            : await _ledger.BatchesAsync(from, goes.Quantity, numbers.Parts(goes.Quantity).Where(p => p.Number.Length > 0), null, ct);
        refusals.AddRange(moved.Refusals);
        await Db.SaveChangesAsync(ct);
        await ArriveAsync(moved, to, ct);
        Wait(from, goes.Quantity - moved.Quantity, refusals);
        Wait(to, comes.Quantity + moved.Quantity, []);
    }

    /// <summary>Lets what left with one half of a transfer come in with the other.</summary>
    internal async Task<IReadOnlyList<TrackingEntry>> ArriveAsync(Moved left, TrackingEntry to, CancellationToken ct)
    {
        var all = new List<TrackingEntry>();
        foreach (var entry in left.Entries)
        {
            var arrived = entry.Serial is { } serial
                ? await _ledger.SerialsAsync(to, 1m, [serial.Number], ct)
                : await _ledger.BatchesAsync(to, -entry.Quantity, [new BatchPart(entry.Batch!.Number, -entry.Quantity)], null, ct);
            if (arrived.Quantity != -entry.Quantity)
            {
                throw new InvalidOperationException($"What left with the movement {entry.MovementAppId} did not arrive.");
            }

            all.AddRange(arrived.Entries);
        }

        return all;
    }

    private async Task<TrackingNumbers> CarriedAsync(StockJournalEntry goes, TrackingMode mode, CancellationToken ct)
    {
        if (goes.Extensions.TryGetValue(TrackingNames.Numbers, out var own) && TrackingNumbers.Read(own) is { IsEmpty: false } typed)
        {
            return typed;
        }

        if (await Db.TrackingEntry.AnyAsync(
                t => t.ItemAppId == goes.ItemId && t.LocationAppId == goes.LocationId && t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict), ct))
        {
            return TrackingNumbers.None;
        }

        var quantity = -goes.Quantity;
        if (mode == TrackingMode.Serial)
        {
            var there = await Db.Serial.AsNoTracking().Where(s => s.ItemAppId == goes.ItemId && s.Status == SerialStatus.InStock && s.LocationAppId == goes.LocationId)
                .OrderBy(s => s.Id).Select(s => s.Number).Take(TrackingRules.MaxSerials + 1).ToListAsync(ct);
            return there.Count == quantity ? new TrackingNumbers(goes.ItemId, there, []) : TrackingNumbers.None;
        }

        var levels = await Db.BatchLevel.AsNoTracking().Where(l => l.Batch.ItemAppId == goes.ItemId && l.LocationAppId == goes.LocationId && l.Quantity > 0m)
            .Select(l => new { l.Batch.Number, l.Quantity }).ToListAsync(ct);
        return levels.Sum(l => l.Quantity) == quantity ? new TrackingNumbers(goes.ItemId, [], [.. levels.Select(l => new BatchRow(l.Number, l.Quantity, null))])
            : levels is [var only] && only.Quantity > quantity ? new TrackingNumbers(goes.ItemId, [], [new BatchRow(only.Number, quantity, null)])
            : TrackingNumbers.None;
    }
}

/// <summary>Wakes the follower for the item that moved. Delivered at least once and not always in order: both change nothing.</summary>
internal sealed class MovementHandler(JournalFollower follower) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<StockMovementEvent>(BizJson.Options) is { } moved)
        {
            await follower.CatchUpAsync(moved.ItemAppId, ct);
        }
    }
}
