using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Tax;
using MatBiz.Kernel.Home;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>
/// The months whose books are closed (E-11). Two things are closed one after the other: first the documents of a month (S-03, module "tax"), so that nothing new comes into it, then its books. A month is
/// closed only when its documents are; between the two the tax adviser still books what belongs to it by hand. Months are closed in their order, and never opened again.
/// </summary>
public sealed class PeriodService
{
    private readonly AccountingScope _scope;
    private readonly Booker _booker;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal PeriodService(AccountingScope scope, Booker booker) => (_scope, _booker) = (scope, booker);

    /// <summary>The months of a calendar year the books have, the first one first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<PeriodDto>> ListAsync(int year, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        if (await _scope.BooksAsync(ct) is not { } books || year is < 1900 or > 9998)
        {
            return [];
        }

        var today = await _scope.TodayAsync(ct);
        var (first, last) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var closed = await _scope.Db.Period.AsNoTracking().Where(p => p.Year == year).ToDictionaryAsync(p => p.Month, ct);
        var until = await _scope.ClosedUntilAsync(ct);
        var locked = await _scope.Service<IPeriodLocks>().LockedUntilAsync(ct);
        var entries = await _scope.Db.JournalEntry.AsNoTracking().Where(e => e.EntryDate >= first && e.EntryDate <= last).GroupBy(e => e.EntryDate.Month).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var open = await _scope.Db.Unposted.AsNoTracking().Where(u => u.State == UnpostedState.Open && u.Date <= last).Select(u => u.Date).ToListAsync(ct);
        var people = await _scope.PeopleAsync(closed.Values.Select(p => p.ClosedById), ct);
        var next = until is { } done ? done.AddDays(1) : new DateOnly(books.BookFrom.Year, books.BookFrom.Month, 1);
        List<PeriodDto> months = [];
        for (var month = 1; month <= 12; month++)
        {
            var from = new DateOnly(year, month, 1);
            var to = AccountingScope.LastDay(year, month);
            if (to < books.BookFrom || from > today)
            {
                continue;
            }

            var row = closed.GetValueOrDefault(month);
            months.Add(new PeriodDto
            {
                Year = year, Month = month, From = from, To = to, Entries = entries.GetValueOrDefault(month), Unposted = open.Count(d => d >= from && d <= to),
                ClosedAt = row?.ClosedAt, ClosedBy = row?.ClosedById is { } person ? people.GetValueOrDefault(person) : null,
                State = row is not null ? BooksPeriodState.Closed : to >= today ? BooksPeriodState.Running : from != next ? BooksPeriodState.Waiting : !(locked >= to) ? BooksPeriodState.NotLocked
                    : open.Exists(d => d <= to) ? BooksPeriodState.Unposted : BooksPeriodState.Ready,
            });
        }

        return months;
    }

    /// <summary>Closes the books of a month for good. What the other modules have of it is booked first; nothing of it may be left unbooked.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_set_up</c>, <c>not_found</c>, <c>period_running</c>, <c>period_order</c>, <c>period_not_locked</c>, <c>shift_open</c>, <c>unposted_open</c>;
    /// <c>conflict</c> when somebody switched the automatic booking meanwhile.
    /// </exception>
    public async Task<PeriodDto> CloseAsync(int year, int month, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Close);
        var books = await _scope.RequireBooksAsync(ct);
        if (year is < 1900 or > 9998 || month is < 1 or > 12 || AccountingScope.LastDay(year, month) is var last && last < books.BookFrom)
        {
            throw AccountingScope.NotFound();
        }

        var from = new DateOnly(year, month, 1);
        if (last >= await _scope.TodayAsync(ct))
        {
            throw new BizException("period_running", "accounting.Error.PeriodRunning");
        }

        if (await _scope.ClosedUntilAsync(ct) is not { } done || done < last)
        {
            if (!await _scope.Service<IPeriodLocks>().IsLockedAsync(last, ct))
            {
                throw new BizException("period_not_locked", "accounting.Error.PeriodNotLocked");
            }

            // what a till sold in the month is booked once its shift is closed
            var zone = (await _scope.CompanyAsync(ct)).TimeZone;
            if (await _scope.Service<IShiftReader>().OpenSoldAsync(HomeClock.StartOfDayUtc(from, zone).UtcDateTime, HomeClock.StartOfDayUtc(last.AddDays(1), zone).UtcDateTime, ct))
            {
                throw new BizException("shift_open", "accounting.Error.ShiftOpen");
            }

            // one of the two does something: books that are kept by hand get a list of what they miss
            await _booker.CatchUpAsync(from, last, ct);
            await _booker.ListMissingAsync(from, last, ct);
            await CloseAsync(from, last, books.AutoPost, ct);
        }

        return (await ListAsync(year, ct)).First(p => p.Month == month);
    }

    private async Task CloseAsync(DateOnly from, DateOnly last, bool autoPost, CancellationToken ct)
    {
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await _scope.HoldAsync(ct);

        // somebody may have moved the first day meanwhile
        var books = await _scope.RequireBooksAsync(ct);
        var until = await _scope.ClosedUntilAsync(ct);
        if (until >= last)
        {
            // pressed twice, or somebody else was faster
            return;
        }

        if (from != (until?.AddDays(1) ?? new DateOnly(books.BookFrom.Year, books.BookFrom.Month, 1)))
        {
            throw new BizException("period_order", "accounting.Error.PeriodOrder");
        }

        if (books.AutoPost != autoPost)
        {
            // switched between the two looks, neither of them may have seen the records of the month
            throw new BizConflictException(books.Revision);
        }

        if (await db.Unposted.CountAsync(u => u.State == UnpostedState.Open && u.Date <= last, ct) is > 0 and var open)
        {
            throw new BizException("unposted_open", open == 1 ? "accounting.Error.UnpostedOpen.One" : "accounting.Error.UnpostedOpen", open);
        }

        db.Add(new Period { Year = last.Year, Month = last.Month, ClosedAt = _scope.Now, ClosedById = _scope.Actor.PersonId });
        db.Publish(AccountingEvents.PeriodClosed, 1, new BooksClosedEvent(last.Year, last.Month, last));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
