using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Tax;
using MatBiz.Domain.Transfer;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Texts;
using MatBiz.Tracking.Data;
using MatBiz.Tracking.Models;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Tracking.Business;

/// <summary>Where a batch or a serial number came from and to whom it went, worked out from the entries of the movements.</summary>
public sealed class TraceService
{
    private readonly TrackingScope _scope;

    internal TraceService(TrackingScope scope) => _scope = scope;

    private TrackingDbContext Db => _scope.Db;

    /// <summary>The way of a batch; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<TraceDto?> TraceBatchAsync(Guid batchAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await Db.Batch.AsNoTracking().FirstOrDefaultAsync(b => b.AppId == batchAppId, ct) is { } batch
            ? await TraceAsync(TrackingMode.Batch, batch.AppId, batch.Number, batch.ItemAppId, await EntriesAsync(e => e.Where(t => t.BatchId == batch.Id), ct), ct)
            : null;
    }

    /// <summary>The way of a serial number; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<TraceDto?> TraceSerialAsync(Guid serialAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read);
        return await Db.Serial.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == serialAppId, ct) is { } serial
            ? await TraceAsync(TrackingMode.Serial, serial.AppId, serial.Number, serial.ItemAppId, await EntriesAsync(e => e.Where(t => t.SerialId == serial.Id), ct), ct)
            : null;
    }

    /// <summary>
    /// Everybody a batch went to, as a CSV file for a recall: contact, city, document, day, quantity. What came back with a cancelled delivery note is not in it, nor what a
    /// supplier or a stocktake took. Deliveries that may be of the batch but whose numbers nobody confirmed yet are in it too and say so. It needs the right to export and
    /// the right to read every kind of document in it, so that no list is short without saying so; for a kind whose module is off, the right to read contacts.
    /// </summary>
    /// <returns>The name of the file and its content; null when there is no such batch.</returns>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(string Name, byte[] Content)?> RecipientsCsvAsync(Guid batchAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read, KernelRights.TransferExport);
        if (await Db.Batch.AsNoTracking().FirstOrDefaultAsync(b => b.AppId == batchAppId, ct) is not { } batch)
        {
            return null;
        }

        var went = await RecipientsAsync(batch, ct);
        if (!went.TrueForAll(r => _scope.SeesForRecall(r.DocumentType)))
        {
            throw new BizException("forbidden", "kernel.Error.Forbidden");
        }

        var item = (await _scope.ItemsAsync([batch.ItemAppId], ct)).GetValueOrDefault(batch.ItemAppId);
        var contacts = went.Select(r => r.ContactId).OfType<Guid>().Distinct().ToList() is { Count: > 0 } ids
            ? (await _scope.Contacts.FindManyAsync(ids, ct)).ToDictionary(c => c.AppId)
            : [];
        var language = _scope.Actor.Language;
        string T(string key) => Text.In(language, "tracking.Recipients." + key);
        var rows = went.Select(IReadOnlyList<string?> (r) =>
        {
            var contact = r.ContactId is { } id ? contacts.GetValueOrDefault(id) : null;
            return
            [
                contact?.Number, r.ContactName ?? contact?.Name, contact?.City, r.DocumentNumber, r.Date is { } day ? TrackingScope.Day(day, language) : null, TrackingScope.Number(r.Quantity, language),
                item?.UnitLabel, batch.Number, item?.Number, item?.Name, T(r.IsConfirmed ? "Confirmed" : "Unconfirmed"),
            ];
        }).ToList();
        var content = Csv.Write([T("ContactNumber"), T("Contact"), T("City"), T("Document"), T("Date"), T("Quantity"), T("Unit"), T("Batch"), T("ItemNumber"), T("Item"), T("Assignment")], rows);
        var name = string.Concat(batch.Number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-'));
        return (T("File") + "-" + name + ".csv", content);
    }

    /// <summary>Whether <see cref="RecipientsCsvAsync"/> has anybody to name and answers who asks.</summary>
    public async Task<bool> MayExportAsync(Guid batchAppId, CancellationToken ct = default) =>
        _scope.Actor.Has(TrackingRights.Read) && _scope.Actor.Has(KernelRights.TransferExport)
        && await Db.Batch.AsNoTracking().FirstOrDefaultAsync(b => b.AppId == batchAppId, ct) is { } batch
        && await RecipientsAsync(batch, ct) is { Count: > 0 } went && went.TrueForAll(r => _scope.SeesForRecall(r.DocumentType));

    /// <summary>Who has something of a batch, or may have.</summary>
    /// <param name="IsConfirmed">Whether the numbers of the movement are known; else it waits for them, or the goods were not booked out yet.</param>
    private sealed record Recipient(string DocumentType, string? DocumentNumber, Guid? ContactId, string? ContactName, DateOnly? Date, decimal Quantity, bool IsConfirmed)
    {
        /// <summary>The document or record the goods left with.</summary>
        public Guid? RecordId { get; init; }
    }

    private async Task<List<Recipient>> RecipientsAsync(Batch batch, CancellationToken ct)
    {
        // a customer is who gets goods with a document of ours, or with a record that is for a contact: neither the supplier who took back his own nor a stocktake or the production
        bool Goes(TrackingEntry entry) => entry is { Quantity: < 0m, ReversalOfId: null }
            && (_scope.Types.Find(entry.DocumentType) is { } type ? type.Definition.Direction != TaxDirection.Input : _scope.Records.IsForContact(entry.DocumentType));

        var entries = await EntriesAsync(e => e.Where(t => t.BatchId == batch.Id), ct);
        var back = entries.Where(e => e.ReversalOfId is not null).GroupBy(e => e.ReversalOfId!.Value).ToDictionary(g => g.Key, g => Math.Abs(g.Sum(e => e.Quantity)));
        var found = entries.Where(Goes).GroupBy(e => e.MovementAppId).Select(g => Of(g.First(), g.Sum(e => -e.Quantity - back.GetValueOrDefault(e.AppId)), true)).Where(r => r.Quantity > 0m).ToList();

        // what waits may be of this batch, but for what other numbers were named and could not be
        var waiting = (await Db.TrackingEntry.AsNoTracking()
                .Where(t => t.ItemAppId == batch.ItemAppId && t.ReplacedById == null && t.Quantity < 0m && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict))
                .OrderBy(t => t.Sequence).ToListAsync(ct))
            .Where(Goes).Select(t => (Entry: t, Quantity: t.Wanted is null || t.Wanted.Split('\n').Contains(batch.Number, StringComparer.Ordinal) ? -t.Quantity : t.Unnamed))
            .Where(t => t.Quantity > 0m).ToList();
        found.AddRange(waiting.Select(t => Of(t.Entry, t.Quantity, false)));

        // the customer has the goods, the stock not yet: they leave with the order, or with nothing at all
        var documents = waiting.Select(t => t.Entry.DocumentAppId).OfType<Guid>().ToHashSet();
        var claims = await Db.TrackingClaim.AsNoTracking().Where(c => c.ItemAppId == batch.ItemAppId && c.Number == batch.Number).OrderBy(c => c.Id).ToListAsync(ct);
        foreach (var note in claims.Where(c => !documents.Contains(c.DocumentAppId) && !(c.OrderAppId is { } order && documents.Contains(order))).GroupBy(c => c.DocumentAppId))
        {
            var document = await NoteAsync(note.Key, ct);
            found.Add(new Recipient(SalesDocuments.Delivery, note.First().DocumentNumber, document?.ContactId, document?.Contact?.Name, document?.DocumentDate, note.Sum(c => c.Quantity), false));
        }

        // unlike a document, a record of another module may get another contact after the goods left; while its module is off, the one of the day it left stands
        var now = new Dictionary<Guid, RecordContact>();
        foreach (var kind in found.Where(r => r.RecordId is not null && _scope.Records.IsForContact(r.DocumentType)).GroupBy(r => r.DocumentType))
        {
            foreach (var (id, contact) in await _scope.Records.ContactsAsync(kind.Key, [.. kind.Select(r => r.RecordId!.Value).Distinct()], ct))
            {
                now[id] = contact;
            }
        }

        return [.. found.Select(r => r.RecordId is { } record && now.TryGetValue(record, out var contact) ? r with { ContactId = contact.ContactId, ContactName = contact.Name } : r)];

        static Recipient Of(TrackingEntry entry, decimal quantity, bool isConfirmed) =>
            new(entry.DocumentType!, entry.DocumentNumber, entry.ContactAppId, entry.ContactName, entry.MovementDate, quantity, isConfirmed) { RecordId = entry.DocumentAppId };
    }

    /// <summary>The delivery note, whoever asks: whether it may be seen is decided for the file as a whole.</summary>
    private async Task<DocumentDto?> NoteAsync(Guid id, CancellationToken ct)
    {
        using var system = _scope.Host.RunAs(BizActor.System(_scope.Actor.CompanyId!.Value));
        try
        {
            return await _scope.Documents.GetAsync(id, ct);
        }
        catch (BizException)
        {
            return null;
        }
    }

    private Task<List<TrackingEntry>> EntriesAsync(Func<IQueryable<TrackingEntry>, IQueryable<TrackingEntry>> of, CancellationToken ct) =>
        of(Db.TrackingEntry.AsNoTracking().Where(t => t.State == TrackingEntryState.Assigned && t.ReplacedById == null)).OrderBy(t => t.Sequence).ThenBy(t => t.Id).ToListAsync(ct);

    private async Task<TraceDto> TraceAsync(TrackingMode mode, Guid id, string number, Guid itemAppId, List<TrackingEntry> entries, CancellationToken ct)
    {
        var item = (await _scope.ItemsAsync([itemAppId], ct)).GetValueOrDefault(itemAppId);
        var back = entries.Where(e => e.ReversalOfId is not null).GroupBy(e => e.ReversalOfId!.Value).ToDictionary(g => g.Key, g => Math.Abs(g.Sum(e => e.Quantity)));
        var hidden = false;
        TraceStepDto Step(IReadOnlyList<TrackingEntry> parts)
        {
            // named in parts, it is one movement still
            var entry = parts[0];
            var sees = _scope.Sees(entry.DocumentType);
            hidden |= !sees;
            return new TraceStepDto
            {
                Date = entry.MovementDate,
                Quantity = Math.Abs(parts.Sum(p => p.Quantity)),
                Kind = entry.Kind,
                LocationName = entry.LocationName,
                DocumentType = sees ? entry.DocumentType : null,
                DocumentId = sees ? entry.DocumentAppId : null,
                DocumentNumber = sees ? entry.DocumentNumber : null,
                ContactId = sees ? entry.ContactAppId : null,
                ContactName = sees ? entry.ContactName : null,
                Returned = parts.Sum(p => back.GetValueOrDefault(p.AppId)),
                IsReturn = entry.ReversalOfId is not null,
            };
        }

        var steps = entries.GroupBy(e => (e.MovementAppId, IsReturn: e.ReversalOfId is not null)).Select(g => (Entry: g.First(), Step: Step([.. g]))).ToList();
        return new TraceDto
        {
            Mode = mode,
            Id = id,
            Number = number,
            ItemId = itemAppId,
            ItemNumber = item?.Number,
            ItemName = item?.Name,
            Unit = item?.UnitLabel,
            Received = [.. steps.Where(s => s.Entry.Kind != StockMovementKind.Transfer && s.Entry.Quantity > 0m).Select(s => s.Step)],
            Issued = [.. steps.Where(s => s.Entry.Kind != StockMovementKind.Transfer && s.Entry.Quantity < 0m).Select(s => s.Step)],
            Moved = [.. steps.Where(s => s.Entry.Kind == StockMovementKind.Transfer && s.Entry.Quantity > 0m).Select(s => s.Step)],
            HasHidden = hidden,
            Open = await Db.TrackingEntry.CountAsync(
                t => t.ItemAppId == itemAppId && t.ReplacedById == null && (t.State == TrackingEntryState.Open || t.State == TrackingEntryState.Conflict) && (t.PairMovementAppId == null || t.Quantity < 0m), ct),
        };
    }
}
