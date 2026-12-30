using System.Diagnostics;
using System.Globalization;
using MatBiz.Contracts;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Tax;
using MatBiz.Contracts.Todos;
using MatBiz.Domain.Tax.Reporting;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents.Archive;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Todos;
using MatBiz.Tax.Data;
using MatBiz.Tax.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tax.Business;

/// <summary>
/// Closing months for good (S-03). They are closed one after the other, only when they are over and the check finds nothing; a closed month takes no document, no payment and no booking of stock any more, and
/// there is no way to open it: what was wrong is put right by a counter document in an open month.
/// </summary>
public sealed class PeriodLockService
{
    /// <summary>The kind of the record in the audit log.</summary>
    public const string RecordType = "tax.periodLock";

    /// <summary>How long one call of <see cref="VerifyAsync(PeriodLockInput?, CancellationToken)"/> reads: after the month it is at then, it answers and says where to go on.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>How far back the first closing may begin before the page asks whether the year is right.</summary>
    private const int UsualMonths = 24;

    private readonly TaxScope _scope;
    private readonly IntegrityService _integrity;

    internal PeriodLockService(TaxScope scope, IntegrityService integrity)
    {
        _scope = scope;
        _integrity = integrity;
    }

    /// <summary>The closed months of a year, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<PeriodLockDto>> ListAsync(int year, CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        return [.. (await _scope.Db.PeriodLock.AsNoTracking().Where(l => l.Year == year).OrderByDescending(l => l.Month).ToListAsync(ct)).Select(Dto)];
    }

    /// <summary>The years with closed months, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<int>> YearsAsync(CancellationToken ct = default)
    {
        _scope.Demand(TaxModule.Read);
        return await _scope.Db.PeriodLock.AsNoTracking().Select(l => l.Year).Distinct().OrderByDescending(y => y).ToListAsync(ct);
    }

    /// <summary>The month that is closed next: the one after the last closed one, else the one of the first document; null while nothing was issued. With its last check.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<NextPeriodDto?> NextAsync(CancellationToken ct = default)
    {
        _integrity.DemandCheck();
        if (await NextMonthAsync(ct) is not { } month)
        {
            return null;
        }

        var last = month.AddMonths(1).AddDays(-1);
        var check = await _integrity.LastAsync(month, last, ct);
        var today = await _scope.TodayAsync(ct);
        return new NextPeriodDto
        {
            Year = month.Year, Month = month.Month, IsOver = today > last, Check = check,
            IsOutdated = check is not null && check.Documents != await CountAsync(month, last, ct),
            Start = month < new DateOnly(today.Year, today.Month, 1).AddMonths(-UsualMonths) && !await _scope.Db.PeriodLock.AnyAsync(ct) && await FirstAsync(ct) is { } first
                ? new PeriodStartDto(first.Number ?? _scope.T("tax.Integrity.NoNumber"), first.Day, await _scope.HrefAsync(first.TypeId, first.Id, ct))
                : null,
        };
    }

    /// <summary>
    /// Closes a month: checks it, keeps count, sums and digest. A month that is closed already is the answer, so a second click changes nothing. The run of the check is kept in any case.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>month_invalid</c>, <c>not_next</c> (another month comes first), <c>period_not_over</c>, <c>check_open</c> (the check found something), <c>busy</c> (somebody books in the month now).
    /// </exception>
    public async Task<PeriodLockDto> LockAsync(PeriodLockInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(TaxModule.Read);
        _scope.Demand(TaxModule.Lock);
        if (input.Month is < 1 or > 12 || input.Year is < 2000 or > 2999)
        {
            throw new BizException("month_invalid", "tax.Error.PeriodUnknown") { Field = nameof(PeriodLockInput.Month) };
        }

        var month = new DateOnly(input.Year, input.Month, 1);
        var last = month.AddMonths(1).AddDays(-1);
        var name = TaxScope.PeriodName(new TaxPeriod(input.Year, TaxPeriodKind.Month, input.Month), _scope.Language);
        PeriodPass pass;
        PeriodLock? row = null;
        await using (var transaction = await _scope.Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.Db.LockAllAsync<PeriodLock>(ct);
            if (await _scope.Db.PeriodLock.AsNoTracking().FirstOrDefaultAsync(l => l.Year == input.Year && l.Month == input.Month, ct) is { } there)
            {
                return Dto(there);
            }

            if (await NextMonthAsync(ct) is not { } next || next != month)
            {
                throw new BizException("not_next", "tax.Lock.Error.NotNext", name);
            }

            if (await _scope.TodayAsync(ct) <= last)
            {
                throw new BizException("period_not_over", "tax.Error.PeriodNotOver", name);
            }

            // from here on nobody issues or books in the month: whoever began before is done, whoever comes waits and then hears that it is closed
            await PeriodGuard.CloseAsync(_scope.Db, month, ct);
            var previous = await _scope.Db.PeriodLock.AsNoTracking().OrderByDescending(l => l.Year).ThenByDescending(l => l.Month).Select(l => l.Digest).FirstOrDefaultAsync(ct) ?? string.Empty;
            using var digest = new PeriodDigest((await _scope.CompanyAsync(ct)).Id, input.Year, input.Month, previous);
            pass = new PeriodPass(_scope, Patience);
            await pass.CheckAsync(month, last, digest, ct);
            if (pass.Passed)
            {
                row = new PeriodLock
                {
                    AppId = Guid.CreateVersion7(), Year = input.Year, Month = input.Month, Documents = pass.Documents, Net = pass.Net, Tax = pass.Tax, Gross = pass.Gross, Currency = pass.Currency,
                    OtherCurrency = pass.OtherCurrency, Digest = digest.Finish(pass.Currency, pass.Net, pass.Tax, pass.Gross, pass.OtherCurrency), PreviousDigest = previous, LockedAt = _scope.Now,
                    LockedBy = _scope.Actor.PersonId, LockedByName = _scope.Actor.PersonId is null ? null : _scope.Actor.DisplayName,
                };
                _scope.Db.Add(row);
                _scope.Db.Add(_integrity.RowOf(pass, month, last));
                _scope.Db.Publish(TaxEvents.PeriodLocked, 1, new PeriodLockedEvent(row.AppId, row.Year, row.Month, row.Documents, row.Digest));
                await _scope.Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
        }

        if (row is null)
        {
            await _integrity.KeepAsync(pass, month, last, ct);
            throw new BizException("check_open", "tax.Lock.Error.CheckOpen", name);
        }

        await _scope.Services.GetRequiredService<IAuditLog>().WriteAsync(
            "locked", new RecordRef(RecordType, row.AppId), _scope.T("tax.Lock.Audit", name, row.Documents.ToString(CultureInfo.InvariantCulture), row.Digest), CancellationToken.None);
        return Dto(row);
    }

    /// <summary>
    /// Works out the digests of the closed months again, the oldest first, and names the first one that no longer fits; beside it every one with a missing or changed file. With many documents one call
    /// does not read them all: it answers with the month to go on with.
    /// </summary>
    /// <param name="from">The month to go on with (<see cref="LockVerificationDto.NextMonth"/> of the answer before); null for the first one.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<LockVerificationDto> VerifyAsync(PeriodLockInput? from = null, CancellationToken ct = default) => VerifyAsync(from, null, [], Patience, ct);

    /// <summary>
    /// The same for one who goes on: what the calls before found stays in the answer, so the last one does not sound as if there had been nothing. The month that no longer fits is worked out once more;
    /// the months with files are taken as they were found, for reading all of them again would make every call longer than the one before.
    /// </summary>
    /// <param name="from">The month to go on with.</param>
    /// <param name="digest">The month an answer before named as the first that no longer fits; null for none.</param>
    /// <param name="files">The months with a missing or changed file the answers before named. Only closed ones before <paramref name="from"/> count.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public Task<LockVerificationDto> VerifyAsync(PeriodLockInput? from, PeriodLockInput? digest, IReadOnlyCollection<LockFilesDto> files, CancellationToken ct = default) =>
        VerifyAsync(from, digest, files, Patience, ct);

    internal async Task<LockVerificationDto> VerifyAsync(PeriodLockInput? from, PeriodLockInput? digest, IReadOnlyCollection<LockFilesDto> files, TimeSpan patience, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(files);
        _integrity.DemandCheck();
        var rows = await _scope.Db.PeriodLock.AsNoTracking().OrderBy(l => l.Year).ThenBy(l => l.Month).ToListAsync(ct);
        var company = (await _scope.CompanyAsync(ct)).Id;
        var result = new LockVerificationDto { Passed = true, Months = rows.Count };
        var clock = Stopwatch.StartNew();
        var start = from is null ? 0 : Math.Max(0, rows.FindIndex(r => (r.Year, r.Month) == (from.Year, from.Month)));
        var missing = new SortedDictionary<(int Year, int Month), int>();
        foreach (var known in files.Where(f => f.Count > 0 && rows.Take(start).Any(r => (r.Year, r.Month) == (f.Year, f.Month))))
        {
            missing[(known.Year, known.Month)] = known.Count;
        }

        foreach (var i in Enumerable.Range(0, start).Where(i => digest is not null && (rows[i].Year, rows[i].Month) == (digest.Year, digest.Month)).Concat(Enumerable.Range(start, rows.Count - start)))
        {
            // a month before the first one of this call was held against its own digest by the call before
            var (row, previous) = (rows[i], i == 0 ? string.Empty : rows[i - 1].Digest);
            var month = new DateOnly(row.Year, row.Month, 1);
            using var worked = new PeriodDigest(company, row.Year, row.Month, previous);
            var pass = new PeriodPass(_scope);
            await pass.DigestAsync(month, month.AddMonths(1).AddDays(-1), row.Currency, worked, ct);
            if (result.Passed && (worked.Finish(row.Currency, pass.Net, pass.Tax, pass.Gross, pass.OtherCurrency) != row.Digest || row.PreviousDigest != previous
                || row.Documents != pass.Documents || row.Net != pass.Net || row.Tax != pass.Tax || row.Gross != pass.Gross))
            {
                result = result with { Passed = false, Year = row.Year, Month = row.Month, Documents = row.Documents, Found = pass.Documents };
            }

            missing.Remove((row.Year, row.Month));
            if (pass.MissingFiles > 0)
            {
                missing[(row.Year, row.Month)] = pass.MissingFiles;
            }

            if (i >= start && clock.Elapsed >= patience && i + 1 < rows.Count)
            {
                result = result with { NextYear = rows[i + 1].Year, NextMonth = rows[i + 1].Month };
                break;
            }
        }

        var found = missing.Select(m => new LockFilesDto(m.Key.Year, m.Key.Month, m.Value)).ToList();
        return found.Count == 0 ? result : result with { FilesPassed = false, FilesYear = found[0].Year, FilesMonth = found[0].Month, FilesCount = found[0].Count, FilesMonths = found };
    }

    /// <summary>The first day of the month that is closed next; null while nothing was issued.</summary>
    internal async Task<DateOnly?> NextMonthAsync(CancellationToken ct)
    {
        if (await _scope.Db.PeriodLock.AsNoTracking().OrderByDescending(l => l.Year).ThenByDescending(l => l.Month).Select(l => new { l.Year, l.Month }).FirstOrDefaultAsync(ct) is { } last)
        {
            return new DateOnly(last.Year, last.Month, 1).AddMonths(1);
        }

        return await FirstAsync(ct) is { } first ? new DateOnly(first.Day.Year, first.Day.Month, 1) : null;
    }

    private async Task<ArchivedFirst?> FirstAsync(CancellationToken ct)
    {
        using (_scope.Host.RunAs(BizActor.System(_scope.RequireCompany())))
        {
            return await _scope.Services.GetRequiredService<IDocumentArchive>().FirstAsync(ct);
        }
    }

    private async Task<int> CountAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        using (_scope.Host.RunAs(BizActor.System(_scope.RequireCompany())))
        {
            return await _scope.Services.GetRequiredService<IDocumentArchive>().CountAsync(from, to, ct);
        }
    }

    internal static PeriodLockDto Dto(PeriodLock row) => new()
    {
        Id = row.AppId, Year = row.Year, Month = row.Month, Documents = row.Documents, Net = row.Net, Tax = row.Tax, Gross = row.Gross, Currency = row.Currency, OtherCurrency = row.OtherCurrency,
        Digest = row.Digest, PreviousDigest = row.PreviousDigest, LockedAt = DateTime.SpecifyKind(row.LockedAt, DateTimeKind.Utc), LockedBy = row.LockedByName,
    };
}

/// <summary><see cref="IPeriodLocks"/> while the module is on: everything up to the end of the last closed month is closed. It checks no right, for a booking is refused whoever books.</summary>
internal sealed class PeriodLocks(TaxDbContext db) : IPeriodLocks
{
    public async Task<DateOnly?> LockedUntilAsync(CancellationToken ct = default) =>
        await db.PeriodLock.AsNoTracking().OrderByDescending(l => l.Year).ThenByDescending(l => l.Month).Select(l => new { l.Year, l.Month }).FirstOrDefaultAsync(ct) is { } last
            ? new DateOnly(last.Year, last.Month, 1).AddMonths(1).AddDays(-1)
            : null;

    public async Task<bool> IsLockedAsync(DateOnly date, CancellationToken ct = default) => await LockedUntilAsync(ct) is { } until && date <= until;
}

/// <summary>"Zu erledigen": the next month waits for its closing longer than the company wants. One point at a time: the months are closed in their order.</summary>
internal sealed class PeriodLockTodoSource(TaxScope scope, PeriodLockService locks) : ITodoSource
{
    /// <summary>The kind of the points.</summary>
    public const string Kind = "tax.lock.due";

    /// <summary>The key of the point of a month.</summary>
    public static string KeyOf(DateOnly month) => Kind + ":" + month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public string Module => MatBiz.Contracts.Modules.ModuleIds.Tax;

    public async Task RefreshAsync(ITodoSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var live = new List<string>();
        var due = scope.LockAfterDays is var days and > 0 && await locks.NextMonthAsync(ct) is { } month ? month : (DateOnly?)null;
        if (due is { } next && await scope.TodayAsync(ct) is var today && today > next.AddMonths(1).AddDays(scope.LockAfterDays - 1))
        {
            live.Add(KeyOf(next));
            await sink.RaiseAsync(
                new TodoSignal(KeyOf(next), Module, Kind, "tax.Todo.Lock")
                {
                    // read in every language: a number, not a name
                    Args = [next.ToString("MM'/'yyyy", CultureInfo.InvariantCulture)],
                    ActionKey = "tax.Todo.Lock.Open",
                    ActionHref = TaxModule.LocksPage,
                    Icon = "lock",
                    Severity = TodoSeverity.Warn,
                    Permission = TaxModule.Lock,
                },
                ct);
        }

        await sink.ResolveMissingAsync(Module, Kind, live, ct);
    }
}
