using MatBiz.Contracts;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain.Transfer;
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
    /// Everybody a batch went to, as a CSV file for a recall: contact, city, document, day, quantity. What came back with a cancelled delivery note is not in it. It needs the
    /// right to export and the right to read every kind of document in it, so that no list is short without saying so.
    /// </summary>
    /// <returns>The name of the file and its content; null when there is no such batch.</returns>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(string Name, byte[] Content)?> RecipientsCsvAsync(Guid batchAppId, CancellationToken ct = default)
    {
        _scope.Demand(TrackingRights.Read, KernelRights.TransferExport);
        if (await TraceBatchAsync(batchAppId, ct) is not { } trace)
        {
            return null;
        }

        var kinds = await Db.TrackingEntry.AsNoTracking().Where(t => t.Batch!.AppId == batchAppId && t.Quantity < 0m && t.DocumentType != null).Select(t => t.DocumentType!).Distinct().ToListAsync(ct);
        if (!kinds.TrueForAll(_scope.Sees))
        {
            throw new BizException("forbidden", "kernel.Error.Forbidden");
        }

        var went = trace.Issued.Where(s => s is { IsReturn: false, DocumentId: not null } && s.Quantity > s.Returned && s.DocumentType?.StartsWith("purchasing.", StringComparison.Ordinal) != true).ToList();
        var contacts = went.Select(s => s.ContactId).OfType<Guid>().Distinct().ToList() is { Count: > 0 } ids
            ? (await _scope.Contacts.FindManyAsync(ids, ct)).ToDictionary(c => c.AppId)
            : [];
        var language = _scope.Actor.Language;
        string T(string key) => Text.In(language, "tracking.Recipients." + key);
        var rows = went.Select(IReadOnlyList<string?> (s) =>
        {
            var contact = s.ContactId is { } id ? contacts.GetValueOrDefault(id) : null;
            return
            [
                contact?.Number, s.ContactName ?? contact?.Name, contact?.City, s.DocumentNumber, TrackingScope.Day(s.Date, language), TrackingScope.Number(s.Quantity - s.Returned, language), trace.Unit,
                trace.Number, trace.ItemNumber, trace.ItemName,
            ];
        }).ToList();
        var content = Csv.Write([T("ContactNumber"), T("Contact"), T("City"), T("Document"), T("Date"), T("Quantity"), T("Unit"), T("Batch"), T("ItemNumber"), T("Item")], rows);
        var name = string.Concat(trace.Number.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-'));
        return (T("File") + "-" + name + ".csv", content);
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
