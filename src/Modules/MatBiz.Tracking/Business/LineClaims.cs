using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Stock;
using MatBiz.Domain.Tracking;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Hosting;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>What the numbers of an item are spoken for, seen from one delivery note.</summary>
/// <param name="Claims">What other issued delivery notes name whose goods did not move yet.</param>
/// <param name="WithOrder">What left with the order of the note already and no other note of it names: it stands ready for this one (a note was cancelled after the order was completed).</param>
internal sealed record Taken(IReadOnlyList<TrackingClaim> Claims, IReadOnlyDictionary<string, decimal> WithOrder)
{
    public static Taken Nothing { get; } = new([], new Dictionary<string, decimal>(StringComparer.Ordinal));

    /// <summary>How much of a number other notes name.</summary>
    public decimal Of(string number) => Claims.Where(c => c.Number == number).Sum(c => c.Quantity);
}

/// <summary>
/// The numbers of issued delivery notes whose goods did not move yet: with the setting <c>stock.issueOn</c> on the order they lie there for days, and while orders book
/// nothing until somebody books them out by hand. Such a number is taken for every other document. A claim follows the delivery note, whatever the settings say: it is
/// written with the note, and it ends when the goods leave (whoever books them), when the note is cancelled or when the item is tracked in another way.
/// </summary>
internal sealed class LineClaims(TrackingScope scope)
{
    private TrackingDbContext Db => scope.Db;

    // ------------------------------------------------------------------------------------------------------------- writing

    /// <summary>
    /// Brings the claims of a delivery note in line with the note as it stands: an issued one names its numbers, any other none. An event that comes twice or late
    /// changes nothing. As the system.
    /// </summary>
    public Task FollowAsync(Guid document, CancellationToken ct) => FollowAsync(document, writes: true, ct);

    private async Task FollowAsync(Guid document, bool writes, CancellationToken ct)
    {
        if (scope.Actor.CompanyId is not { } company)
        {
            return;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        Db.ChangeTracker.Clear();
        var items = await Db.TrackingClaim.AsNoTracking().Where(c => c.DocumentAppId == document).Select(c => c.ItemAppId).Distinct().ToListAsync(ct);
        if (writes && await FindAsync(document, ct) is (true, { } seen))
        {
            var named = seen.Lines.Select(l => l.ItemId).OfType<Guid>().Distinct().ToList();
            items = [.. items.Union(await Db.ItemTracking.AsNoTracking().Where(t => named.Contains(t.ItemAppId) && t.Mode != TrackingMode.None).Select(t => t.ItemAppId).ToListAsync(ct)).Order()];
        }

        foreach (var item in items)
        {
            Db.ChangeTracker.Clear();
            await using var transaction = await scope.HoldAsync(item, ct);

            // read once the item is held: whoever cancels the note after this tells of it
            var (known, delivery) = await FindAsync(document, ct);
            if (!known)
            {
                return;
            }

            var claims = await Db.TrackingClaim.Where(c => c.DocumentAppId == document && c.ItemAppId == item).ToListAsync(ct);
            if (delivery is not { TypeId: SalesDocuments.Delivery, Phase: DocumentPhase.Issued })
            {
                Db.TrackingClaim.RemoveRange(claims);
            }
            else if (writes && claims.Count == 0 && await scope.TrackedAsync(item, ct) is { } setup)
            {
                await ClaimAsync(delivery, item, setup.Mode, ct);
            }

            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }

    /// <summary>
    /// Ends the claims of notes that were cancelled while the module was off. It writes none: an item of a note that has no claim any more may have left in the meantime.
    /// </summary>
    public async Task FollowAllAsync(CancellationToken ct)
    {
        foreach (var document in await Db.TrackingClaim.AsNoTracking().Select(c => c.DocumentAppId).Distinct().ToListAsync(ct))
        {
            await FollowAsync(document, writes: false, ct);
        }
    }

    private async Task ClaimAsync(DocumentDto delivery, Guid item, TrackingMode mode, CancellationToken ct)
    {
        var order = await OrderOfAsync(delivery.Id, ct);
        var gone = await GoneAsync(item, [delivery.Id], ct);
        foreach (var (number, quantity) in await WithOrderAsync(item, delivery.Id, ct))
        {
            gone[number] = gone.GetValueOrDefault(number) + quantity;
        }

        foreach (var line in delivery.Lines.Where(l => l.ItemId == item && l.Quantity > 0m))
        {
            var numbers = TrackingLineExtension.Of(line, item);
            var named = mode == TrackingMode.Serial
                ? numbers.Serials.Distinct(StringComparer.Ordinal).Select(n => new BatchPart(n, 1m))
                : TrackingRules.Merge(numbers.Parts(line.Quantity).Where(p => p.Number.Length > 0));
            foreach (var part in named)
            {
                var left = gone.GetValueOrDefault(part.Number);
                var quantity = part.Quantity - left;
                gone[part.Number] = Math.Max(0m, -quantity);
                if (quantity <= 0m || part.Number.Length > TrackingRules.SerialLength
                    || (mode == TrackingMode.Serial && !await Db.Serial.AnyAsync(s => s.ItemAppId == item && s.Number == part.Number && s.Status == SerialStatus.InStock, ct)))
                {
                    continue;
                }

                Db.TrackingClaim.Add(new TrackingClaim
                {
                    DocumentAppId = delivery.Id,
                    DocumentNumber = delivery.Number,
                    OrderAppId = order,
                    LineAppId = line.Id,
                    ItemAppId = item,
                    Number = part.Number,
                    Quantity = quantity,
                });
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------- ending

    /// <summary>
    /// Ends what the goods that left were claimed for. What left with the note or its order ends its claims, the same number first; a serial number that is gone is
    /// nobody's any more; a batch booked out without a document (by hand, a stocktake) stands for the notes that wait for it, unless their goods leave another way
    /// (<see cref="LeavesOtherwiseAsync"/>).
    /// Whoever calls it holds the item and saves.
    /// </summary>
    public async Task ReleaseAsync(Guid item, IEnumerable<TrackingEntry> entries, CancellationToken ct)
    {
        var left = entries.Where(e => e is { State: TrackingEntryState.Assigned, Quantity: < 0m } && e.Kind != Contracts.Stock.StockMovementKind.Transfer).ToList();
        if (left.Count == 0)
        {
            return;
        }

        var claims = await Db.TrackingClaim.Where(c => c.ItemAppId == item).OrderBy(c => c.Id).ToListAsync(ct);
        foreach (var entry in claims.Count == 0 ? [] : left)
        {
            var number = entry.Serial?.Number ?? entry.Batch?.Number;
            var rest = -entry.Quantity;
            if (entry.DocumentAppId is { } document)
            {
                End(claims.Where(c => c.DocumentAppId == document || c.OrderAppId == document).OrderByDescending(c => c.Number == number));
            }

            if (entry.Serial is not null)
            {
                rest = decimal.MaxValue;
                End(claims.Where(c => c.Number == number));
            }
            else if (rest > 0m && scope.Types.Find(entry.DocumentType) is null)
            {
                foreach (var claim in claims.Where(c => c.Number == number).ToList())
                {
                    if (!await LeavesOtherwiseAsync(claim, ct))
                    {
                        End([claim]);
                    }
                }
            }

            void End(IEnumerable<TrackingClaim> those)
            {
                foreach (var claim in those.ToList())
                {
                    var part = Math.Min(rest, claim.Quantity);
                    if (part <= 0m)
                    {
                        continue;
                    }

                    (rest, claim.Quantity) = (rest - part, claim.Quantity - part);
                    if (claim.Quantity == 0m)
                    {
                        claims.Remove(claim);
                        Db.TrackingClaim.Remove(claim);
                    }
                }
            }
        }
    }

    /// <summary>The item is tracked in another way from now on, or not at all: what was named before means nothing any more.</summary>
    public async Task DropAsync(Guid item, CancellationToken ct) => Db.TrackingClaim.RemoveRange(await Db.TrackingClaim.Where(c => c.ItemAppId == item).ToListAsync(ct));

    /// <summary>
    /// Whether a booking by hand has nothing to do with the claim: the goods were booked out with the note or its order and only their numbers are missing, or the order
    /// still books them out when it is completed. As the system: whoever books, it is the same.
    /// </summary>
    private async Task<bool> LeavesOtherwiseAsync(TrackingClaim claim, CancellationToken ct)
    {
        var (item, note, order) = (claim.ItemAppId, claim.DocumentAppId, claim.OrderAppId);
        if (await Db.TrackingEntry.AnyAsync(
                t => t.ItemAppId == item && t.ReplacedById == null && t.Quantity < 0m && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict)
                     && t.DocumentAppId != null && (t.DocumentAppId == note || t.DocumentAppId == order), ct))
        {
            return true;
        }

        if (order is not { } of || !scope.Journal.LeavesWithOrder || scope.Actor.CompanyId is not { } company)
        {
            return false;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        var (known, document) = await FindAsync(of, ct);
        if (!known)
        {
            return true;
        }

        if (document is not { Phase: not DocumentPhase.Cancelled, State: not OrderStates.Completed })
        {
            return false;
        }

        // completed before and open again: what was booked out then is not booked once more
        List<Guid> documents = [of, .. await NotesOfAsync(of, ct)];
        var moved = -await Db.TrackingEntry.Where(t => t.ItemAppId == item && t.ReplacedById == null && t.DocumentAppId != null && documents.Contains(t.DocumentAppId.Value)).SumAsync(t => t.Quantity, ct);
        return moved < document.Lines.Where(l => l.ItemId == item && l.Quantity > 0m).Sum(l => l.Quantity);
    }

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What is spoken for of an item, seen from <paramref name="document"/> (null: from nowhere). As the system: a number is taken whoever asks.</summary>
    /// <param name="item">The item.</param>
    /// <param name="document">The delivery note that is written, or the document (or order) whose movement gets its numbers: its own claims do not count.</param>
    /// <param name="ct">The cancellation.</param>
    public async Task<Taken> ForAsync(Guid item, Guid? document, CancellationToken ct)
    {
        var claims = await Db.TrackingClaim.AsNoTracking().Where(c => c.ItemAppId == item && (document == null || (c.DocumentAppId != document && c.OrderAppId != document))).OrderBy(c => c.Id).ToListAsync(ct);
        return new Taken(claims, document is { } note ? await WithOrderAsync(item, note, ct) : Taken.Nothing.WithOrder);
    }

    /// <summary>What is spoken for when goods are booked out without a document: not what only such a booking takes out, for it may be just that.</summary>
    public async Task<Taken> ForBookingAsync(Guid item, CancellationToken ct)
    {
        var claims = new List<TrackingClaim>();
        foreach (var claim in (await ForAsync(item, null, ct)).Claims)
        {
            if (await LeavesOtherwiseAsync(claim, ct))
            {
                claims.Add(claim);
            }
        }

        return Taken.Nothing with { Claims = claims };
    }

    /// <summary>What left with the order of the note or with its other notes, less what those name and what was booked in again by hand since.</summary>
    private async Task<IReadOnlyDictionary<string, decimal>> WithOrderAsync(Guid item, Guid note, CancellationToken ct)
    {
        // most items never leave with an order: nothing else is read for them
        if (scope.Actor.CompanyId is not { } company
            || !await Db.TrackingEntry.AnyAsync(t => t.ItemAppId == item && t.DocumentType == SalesDocuments.Order && t.State == TrackingEntryState.Assigned && t.ReplacedById == null, ct))
        {
            return Taken.Nothing.WithOrder;
        }

        using var system = scope.Host.RunAs(BizActor.System(company));
        if (await OrderOfAsync(note, ct) is not { } order)
        {
            return Taken.Nothing.WithOrder;
        }

        var others = (await NotesOfAsync(order, ct)).Where(n => n != note).ToList();
        var gone = await GoneAsync(item, [order, .. others], ct, stillOut: true);
        foreach (var other in gone.Count == 0 ? [] : others)
        {
            if (await FindAsync(other, ct) is not (true, { } delivery))
            {
                continue;
            }

            foreach (var line in delivery.Lines.Where(l => l.ItemId == item && l.Quantity > 0m))
            {
                var numbers = TrackingLineExtension.Of(line, item);
                foreach (var part in numbers.Serials.Select(n => new BatchPart(n, 1m)).Concat(numbers.Parts(line.Quantity)))
                {
                    if (gone.TryGetValue(part.Number, out var there))
                    {
                        gone[part.Number] = there - part.Quantity;
                    }
                }
            }
        }

        return gone.Where(g => g.Value > 0m).ToDictionary(g => g.Key, g => g.Value, StringComparer.Ordinal);
    }

    /// <summary>What left with the documents, by number and without what came back with them.</summary>
    /// <param name="item">The item.</param>
    /// <param name="documents">The documents.</param>
    /// <param name="ct">The cancellation.</param>
    /// <param name="stillOut">Without what came back another way since as well: a serial number whichever way, of a batch what was booked in by hand.</param>
    private async Task<Dictionary<string, decimal>> GoneAsync(Guid item, IReadOnlyList<Guid> documents, CancellationToken ct, bool stillOut = false)
    {
        var entries = await Db.TrackingEntry.AsNoTracking()
            .Where(t => t.ItemAppId == item && t.State == TrackingEntryState.Assigned && t.ReplacedById == null
                        && ((t.DocumentAppId != null && documents.Contains(t.DocumentAppId.Value)) || (stillOut && t.Quantity > 0m && t.Kind != Contracts.Stock.StockMovementKind.Transfer)))
            .Select(t => new { Serial = t.Serial!.Number, Batch = t.Batch!.Number, t.Quantity, t.Sequence, t.DocumentType, t.DocumentAppId }).ToListAsync(ct);
        var gone = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var number in entries.GroupBy(e => e.Serial ?? e.Batch, StringComparer.Ordinal))
        {
            var with = number.Where(e => e.DocumentAppId is { } of && documents.Contains(of)).ToList();
            var last = with.Select(e => e.Sequence).DefaultIfEmpty().Max();
            var back = number.Except(with).Where(e => e.Sequence > last && (e.Serial is not null || scope.Types.Find(e.DocumentType) is null)).Sum(e => e.Quantity);
            if (-with.Sum(e => e.Quantity) - back is var quantity and > 0m)
            {
                gone[number.Key] = quantity;
            }
        }

        return gone;
    }

    /// <summary>The issued delivery notes of an order.</summary>
    private async Task<IReadOnlyList<Guid>> NotesOfAsync(Guid order, CancellationToken ct) =>
        [.. (await scope.Documents.ChainAsync(order, ct)).Successors.Where(d => d is { TypeId: SalesDocuments.Delivery, Phase: DocumentPhase.Issued }).Select(d => d.Id)];

    private async Task<Guid?> OrderOfAsync(Guid note, CancellationToken ct) =>
        (await scope.Documents.OriginsAsync([note], ct)).FirstOrDefault(o => o is { TypeId: SalesDocuments.Order, IsCountered: false })?.Id;

    /// <summary>The document; not known while its module is off, null when it is gone.</summary>
    private async Task<(bool Known, DocumentDto? Document)> FindAsync(Guid document, CancellationToken ct)
    {
        try
        {
            return (true, await scope.Documents.GetAsync(document, ct));
        }
        catch (BizException)
        {
            return (false, null);
        }
    }
}

/// <summary>A delivery note was issued or cancelled.</summary>
internal sealed class DeliveryClaimHandler(LineClaims claims) : IEventHandler
{
    public async Task HandleAsync(EventEnvelope envelope, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Data.ValueKind == JsonValueKind.Object && envelope.Data.Deserialize<Named>(BizJson.Options) is { DeliveryId: var delivery } && delivery != Guid.Empty)
        {
            await claims.FollowAsync(delivery, ct);
        }
    }

    /// <summary>What both events say.</summary>
    private sealed record Named(Guid DeliveryId);
}
