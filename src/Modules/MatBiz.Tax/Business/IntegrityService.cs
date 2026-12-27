using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Documents.Archive;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// The check of what was issued (S-03): are the numbers without a gap and in order, is every document what it was at its issue, are its papers there and unchanged. It changes nothing; every run is kept.
/// </summary>
public sealed class IntegrityService
{
    /// <summary>The longest period one check goes over: a year and a day, so a year fits wherever it begins.</summary>
    private const int MostDays = 367;

    /// <summary>The most findings one call confirms.</summary>
    private const int MostConfirmed = 40;

    /// <summary>The kind of a confirmation in the audit log.</summary>
    public const string ConfirmationRecord = "tax.integrityConfirmation";

    /// <summary>What can be confirmed: numbers nobody can give any more and files that are gone. A changed document or file is not what was issued, and no reason makes it so.</summary>
    private static readonly string[] Confirmable = [PeriodPass.Gap, PeriodPass.Order, "no_pdf", "no_xml", "no_original", PeriodPass.NoScan];

    private readonly TaxScope _scope;

    internal IntegrityService(TaxScope scope) => _scope = scope;

    /// <summary>
    /// Checks the documents of a period and keeps the result. The files of partners are read for about twenty seconds; how many were only looked for says <see cref="IntegrityFindingDto.Unread"/>.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>range_invalid</c>.</exception>
    public Task<IntegrityDto> CheckAsync(DateOnly from, DateOnly to, CancellationToken ct = default) => CheckAsync(from, to, PeriodLockService.Patience, ct);

    internal async Task<IntegrityDto> CheckAsync(DateOnly from, DateOnly to, TimeSpan reading, CancellationToken ct)
    {
        DemandCheck();
        RequireRange(from, to);
        var pass = new PeriodPass(_scope, reading);
        await pass.CheckAsync(from, to, null, ct);
        return await DtoAsync(await KeepAsync(pass, from, to, ct), ct);
    }

    /// <summary>The runs, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<IntegrityDto>> RunsAsync(PageQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        DemandCheck();
        var page = query.Normalized();
        var total = await _scope.Db.IntegrityRun.CountAsync(ct);
        var rows = await _scope.Db.IntegrityRun.AsNoTracking().OrderByDescending(r => r.RanAt).ThenByDescending(r => r.Id).Skip(page.Skip).Take(page.PageSize).ToListAsync(ct);
        var items = new List<IntegrityDto>();
        foreach (var row in rows)
        {
            items.Add(await DtoAsync(row, ct));
        }

        return new PageResult<IntegrityDto>(items, total, total, page.Page, page.PageSize);
    }

    /// <summary>One run; null for none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IntegrityDto?> RunAsync(Guid id, CancellationToken ct = default)
    {
        DemandCheck();
        return await _scope.Db.IntegrityRun.AsNoTracking().FirstOrDefaultAsync(r => r.AppId == id, ct) is { } row ? await DtoAsync(row, ct) : null;
    }

    /// <summary>What was confirmed for documents booked in a period, the oldest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>range_invalid</c>.</exception>
    public async Task<IReadOnlyList<IntegrityConfirmationDto>> ConfirmationsAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        DemandCheck();
        RequireRange(from, to);
        return [.. (await _scope.Db.IntegrityConfirmation.AsNoTracking().Where(c => c.Day >= from && c.Day <= to).OrderBy(c => c.Id).ToListAsync(ct)).Select(Dto)];
    }

    /// <summary>
    /// Confirms findings nobody can heal (S-03): missing numbers, numbers out of order, lost files. Each is looked up again and kept with exactly what it is about, person, time and reason, for good; the check
    /// goes on naming it, and it no longer holds back the closing. What is confirmed already is the answer to a second call.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>nothing_chosen</c>, <c>reason_missing</c> and <c>too_long</c> (field <c>Reason</c>), <c>finding_unknown</c> (it is not there, or it is another one by now), <c>not_confirmable</c> (the document
    /// or its file was changed).
    /// </exception>
    public async Task<IReadOnlyList<IntegrityConfirmationDto>> ConfirmAsync(IntegrityConfirmInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Lock);
        var items = (input.Items ?? []).Distinct().ToList();
        if (items.Count is 0 or > MostConfirmed)
        {
            throw new BizException("nothing_chosen", "tax.Integrity.Error.NothingChosen", MostConfirmed) { Field = nameof(IntegrityConfirmInput.Items) };
        }

        var reason = input.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            throw new BizException("reason_missing", "tax.Integrity.Error.Reason") { Field = nameof(IntegrityConfirmInput.Reason) };
        }

        if (reason.Length > IntegrityConfirmation.ReasonLength)
        {
            throw new BizException("too_long", "tax.Integrity.Error.ReasonLength", IntegrityConfirmation.ReasonLength) { Field = nameof(IntegrityConfirmInput.Reason) };
        }

        var (rows, added) = (new List<IntegrityConfirmation>(), new List<IntegrityConfirmation>());
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            // two who confirm the same at once: the second one finds the row of the first
            await _scope.Db.LockAllAsync<IntegrityConfirmation>(ct);
            var ids = items.Select(i => i.DocumentId).Distinct().ToList();
            var there = await _scope.Db.IntegrityConfirmation.AsNoTracking().Where(c => ids.Contains(c.DocumentAppId)).ToListAsync(ct);
            var numbers = new Dictionary<DateOnly, IReadOnlyList<NumberFinding>>();
            foreach (var item in items)
            {
                var found = await FindAsync(item, numbers, ct);
                if (there.FirstOrDefault(c => c.Code == found.Code && c.Detail == found.Detail && c.DocumentAppId == found.DocumentAppId && c.NumberRange == found.NumberRange && c.NumberPeriod == found.NumberPeriod
                    && c.File == found.File && c.FirstCounter == found.FirstCounter && c.LastCounter == found.LastCounter && (c.FirstCounter is not null || (c.First == found.First && c.Last == found.Last))) is { } known)
                {
                    rows.Add(known);
                    continue;
                }

                (found.AppId, found.Reason, found.ConfirmedAt) = (Guid.CreateVersion7(), reason, _scope.Now);
                (found.ConfirmedBy, found.ConfirmedByName) = (_scope.Actor.PersonId, _scope.Actor.PersonId is null ? null : _scope.Actor.DisplayName);
                _scope.Db.Add(found);
                rows.Add(found);
                added.Add(found);
            }

            await _scope.Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        foreach (var row in added)
        {
            await _scope.Services.GetRequiredService<IAuditLog>().WriteAsync(
                "confirmed", new RecordRef(ConfirmationRecord, row.AppId), _scope.T("tax.Integrity.Confirm.Audit", What(_scope, row), row.Reason), CancellationToken.None);
        }

        return [.. rows.Select(Dto)];
    }

    /// <summary>What a confirmation is about, in words: the numbers, or the document and its file.</summary>
    internal static string What(TaxScope scope, IntegrityConfirmation row) =>
        (row.Code == IntegrityCodes.Numbers ? PeriodPass.Range(row.First, row.Last) : row.DocumentNumber ?? scope.T("tax.Integrity.NoNumber")) + " \u00b7 " + scope.T("tax.Integrity.Detail." + row.Detail);

    /// <summary>The finding as it is now, not saved yet.</summary>
    private async Task<IntegrityConfirmation> FindAsync(IntegrityConfirmItem item, Dictionary<DateOnly, IReadOnlyList<NumberFinding>> numbers, CancellationToken ct)
    {
        if (!Confirmable.Contains(item.Detail, StringComparer.Ordinal))
        {
            throw new BizException("not_confirmable", "tax.Integrity.Error.NotConfirmable");
        }

        using (_scope.Host.RunAs(BizActor.System(_scope.RequireCompany())))
        {
            var archive = _scope.Services.GetRequiredService<IDocumentArchive>();
            var document = await archive.FindAsync(item.DocumentId, ArchiveParts.Papers | ArchiveParts.Attachments, ct) ?? throw Unknown();
            var row = new IntegrityConfirmation
            {
                Code = IntegrityCodes.Papers, Detail = item.Detail, DocumentAppId = document.Id, TypeId = document.TypeId, DocumentNumber = document.Number ?? document.PartnerNumber, Day = document.BookingDay, Count = 1,
            };
            if (item.Detail is PeriodPass.Gap or PeriodPass.Order)
            {
                // the check goes by the booking day; numbers from before the counter was stored are found by the date of their document
                NumberFinding? found = null;
                foreach (var day in new[] { document.BookingDay, document.DocumentDate }.Distinct())
                {
                    if (!numbers.TryGetValue(day, out var all))
                    {
                        numbers[day] = all = await archive.NumbersAsync(day, day, ct);
                    }

                    found ??= all.FirstOrDefault(n => n.DocumentId == item.DocumentId && PeriodPass.DetailOf(n) == item.Detail && n.First == item.First && n.Last == item.Last);
                }

                _ = found ?? throw Unknown();
                (row.Code, row.NumberRange, row.NumberPeriod, row.Count) = (IntegrityCodes.Numbers, found.Range, found.Period, found.Count);
                (row.First, row.Last, row.FirstCounter, row.LastCounter) = (found.First, found.Last, found.FirstCounter, found.LastCounter);
                return row;
            }

            var flaws = await new PeriodPass(_scope).PaperFlawsAsync(document, ct);
            if (!document.IsIntact || flaws.Any(f => f.Detail == PeriodPass.Changed))
            {
                throw new BizException("not_confirmable", "tax.Integrity.Error.NotConfirmable");
            }

            var flaw = flaws.FirstOrDefault(f => f.Detail == item.Detail && (f.Detail != PeriodPass.NoScan || f.File == item.First)) ?? throw Unknown();
            // the unique index knows no file: a document can lose several, and each one has its own reason
            (row.File, row.First) = (flaw.File, flaw.File ?? "");
            return row;
        }
    }

    private static BizException Unknown() => new("finding_unknown", "tax.Integrity.Error.FindingUnknown");

    private static IntegrityConfirmationDto Dto(IntegrityConfirmation row) => new()
    {
        Id = row.AppId, Code = row.Code, Detail = row.Detail, DocumentId = row.DocumentAppId, DocumentNumber = row.DocumentNumber, Day = row.Day, NumberRange = row.NumberRange, NumberPeriod = row.NumberPeriod,
        First = row.First.Length == 0 ? null : row.First, Last = row.Last.Length == 0 ? null : row.Last, Count = row.Count, File = row.File, Reason = row.Reason,
        ConfirmedAt = DateTime.SpecifyKind(row.ConfirmedAt, DateTimeKind.Utc), ConfirmedBy = row.ConfirmedByName,
    };

    /// <summary>The newest run of exactly this period; null for none.</summary>
    internal async Task<IntegrityDto?> LastAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await _scope.Db.IntegrityRun.AsNoTracking().Where(r => r.From == from && r.To == to).OrderByDescending(r => r.RanAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) is { } row
            ? await DtoAsync(row, ct)
            : null;

    /// <summary>Keeps what <paramref name="pass"/> found.</summary>
    internal async Task<IntegrityRun> KeepAsync(PeriodPass pass, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var row = RowOf(pass, from, to);
        _scope.Db.Add(row);
        await _scope.Db.SaveChangesAsync(ct);
        return row;
    }

    internal IntegrityRun RowOf(PeriodPass pass, DateOnly from, DateOnly to) => new()
    {
        AppId = Guid.CreateVersion7(), From = from, To = to, RanAt = _scope.Now, RanBy = _scope.Actor.PersonId, RanByName = _scope.Actor.PersonId is null ? null : _scope.Actor.DisplayName,
        Documents = pass.Documents, Passed = pass.Passed, Findings = JsonSerializer.Serialize(pass.Findings, BizJson.Options),
    };

    internal async Task<IntegrityDto> DtoAsync(IntegrityRun row, CancellationToken ct)
    {
        var points = new List<IntegrityFindingDto>();
        foreach (var finding in JsonSerializer.Deserialize<List<IntegrityFinding>>(row.Findings, BizJson.Options) ?? [])
        {
            points.Add(await PointAsync(finding, ct));
        }

        return new IntegrityDto
        {
            Id = row.AppId, From = row.From, To = row.To, RanAt = DateTime.SpecifyKind(row.RanAt, DateTimeKind.Utc), RanBy = row.RanByName, Documents = row.Documents, Passed = row.Passed, Points = points,
        };
    }

    private async Task<IntegrityFindingDto> PointAsync(IntegrityFinding finding, CancellationToken ct)
    {
        var culture = HomeClock.CultureOf(_scope.Language);
        var part = "tax.Integrity." + finding.Code + ".";
        var open = finding.Count - finding.Confirmed;
        var title = open switch
        {
            0 when finding.Unread > 0 => _scope.T(part + "unread", finding.Unread.ToString("N0", culture)),
            0 => _scope.T(part + (finding.Confirmed > 0 ? "confirmed" : "ok")),
            1 => _scope.T(part + "one"),
            _ => _scope.T(part + "many", open.ToString("N0", culture)),
        };
        var items = new List<IntegrityItemDto>();
        foreach (var item in finding.Items)
        {
            var href = item.DocumentId is { } id ? await _scope.HrefAsync(item.TypeId, id, ct) : null;
            var text = item.Number ?? (item.Day is { } day
                ? item.Partner is { } partner ? _scope.T("tax.Check.DraftOf", partner, day.ToString("d", culture)) : _scope.T("tax.Check.Draft", day.ToString("d", culture))
                : _scope.T("tax.Integrity.NoNumber"));
            items.Add(new IntegrityItemDto(item.Detail is null or PeriodPass.Gap ? text : text + " \u00b7 " + _scope.T("tax.Integrity.Detail." + item.Detail), href)
            {
                Reason = item.Reason, ConfirmedBy = item.ConfirmedBy, ConfirmedAt = item.ConfirmedAt is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null,
                Confirm = item is { Reason: null, IsChanged: false, DocumentId: { } document } && Confirmable.Contains(item.Detail, StringComparer.Ordinal) ? new IntegrityConfirmItem(document, item.Detail!, item.First, item.Last) : null,
            });
        }

        return new IntegrityFindingDto(finding.Code, open == 0, PeriodPass.Blocks(finding.Code), title, finding.Count, items) { Confirmed = finding.Confirmed, Unread = finding.Unread };
    }

    /// <summary>Who closes months and who audits them may check them; both see the documents a finding names.</summary>
    internal void DemandCheck()
    {
        _scope.Demand(TaxModule.Read);
        if (!_scope.Actor.Has(TaxModule.Audit))
        {
            _scope.Demand(TaxModule.Lock);
        }
    }

    internal static void RequireRange(DateOnly from, DateOnly to)
    {
        if (from.Year is < 2000 or > 2999 || to < from || to.DayNumber - from.DayNumber >= MostDays)
        {
            throw new BizException("range_invalid", "tax.Integrity.Error.Range") { Field = nameof(AuditExportInput.To) };
        }
    }
}
