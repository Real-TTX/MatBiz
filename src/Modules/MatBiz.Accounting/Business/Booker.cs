using MatBiz.Accounting.Models;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>Who wants records booked: that decides what of an earlier decision holds.</summary>
internal enum Asked
{
    /// <summary>Nobody, it goes by itself: what was booked once, undone or set aside stays as it is.</summary>
    ByNobody,

    /// <summary>Somebody who closes a month of books kept by hand: only what is not listed anywhere yet.</summary>
    ToList,

    /// <summary>Somebody for all that waits: also what was tried once more after its entry was undone, but nothing a person undid or set aside meanwhile.</summary>
    ForAll,

    /// <summary>Somebody for this one: also what was undone.</summary>
    ForOne,
}

/// <summary>
/// Books what happened in the other modules, each part of a record once: the journal is held while it looks what is there and writes what is missing, so neither an event that comes twice nor two workers at
/// once book anything twice. An event only wakes it; what counts is what the modules say now, so an event out of order, a pause of the module or a crash between event and entry changes nothing.
/// What cannot be booked for certain waits in <see cref="Unposted"/> with its reason.
/// </summary>
internal sealed class Booker(AccountingScope scope, LedgerSources sources, EntryWriter writer, IBizHost host)
{
    /// <summary>How many records are booked in one transaction: others write into the journal in between.</summary>
    private const int Together = 50;

    /// <summary>How far ahead documents are looked for: one can be dated later than today.</summary>
    private const int DaysAhead = 366;

    /// <summary>The records of some days that are not booked yet; without <paramref name="from"/> everything from the first day of the books on.</summary>
    public async Task CatchUpAsync(DateOnly? from, DateOnly? until, CancellationToken ct)
    {
        if (await scope.BooksAsync(ct) is not { AutoPost: true } books)
        {
            return;
        }

        var start = from is { } asked && asked > books.BookFrom ? asked : books.BookFrom;
        var last = until ?? (await scope.TodayAsync(ct)).AddDays(DaysAhead);

        // a month after the other: a long time is never read at once
        for (var day = start; day <= last;)
        {
            var end = AccountingScope.LastDay(day.Year, day.Month) is var month && month < last ? month : last;
            await BookAsync(await sources.OfAsync(day, end, ct), Asked.ByNobody, null, null, ct);
            day = end.AddDays(1);
        }
    }

    /// <summary>
    /// Of books that are kept by hand: puts what is dated until <paramref name="until"/> and neither booked nor settled into "not booked", so that no month is closed while nobody looked at its records.
    /// It looks a year back as well, for a supplier invoice can come after its month was closed.
    /// </summary>
    public async Task ListMissingAsync(DateOnly from, DateOnly until, CancellationToken ct)
    {
        if (await scope.BooksAsync(ct) is not { AutoPost: false } books)
        {
            return;
        }

        var start = from.AddYears(-1) is var back && back > books.BookFrom ? back : books.BookFrom;
        for (var day = start; day <= until;)
        {
            var end = AccountingScope.LastDay(day.Year, day.Month) is var month && month < until ? month : until;
            await BookAsync(await sources.OfAsync(day, end, ct), Asked.ToList, null, null, ct);
            day = end.AddDays(1);
        }
    }

    /// <summary>What events may have missed: everything of the months that are open, and a year before them, for a supplier invoice can come long after its day.</summary>
    public async Task SweepAsync(CancellationToken ct) => await CatchUpAsync((await scope.ClosedUntilAsync(ct))?.AddYears(-1), null, ct);

    /// <summary>Books what of <paramref name="records"/> is not in the journal.</summary>
    /// <param name="records">The records, in the order they are booked.</param>
    /// <param name="asked">Who wants it; <see cref="Asked.ToList"/> writes no entry.</param>
    /// <param name="told">The event that told of them; null for none.</param>
    /// <param name="toldOf">The record the event is about.</param>
    /// <param name="ct">The cancellation.</param>
    /// <returns>How many entries were written.</returns>
    public async Task<int> BookAsync(IReadOnlyList<LedgerSource> records, Asked asked, EventEnvelope? told, string? toldOf, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(records);
        scope.Db.ChangeTracker.Clear();
        if (await scope.BooksAsync(ct) is not { } books || !await AnythingAsync(records, books, asked, ct))
        {
            return 0;
        }

        // MatBiz books, in the language of the company, whoever set it off
        var company = await scope.CompanyAsync(ct);
        using var system = host.RunAs(BizActor.System(scope.Actor.CompanyId) with { Language = company.Language });
        var currency = company.Currency;
        var profile = await scope.ProfileAsync(ct);
        var set = await scope.Datev.SetAsync(ct);
        var parties = await PartiesAsync(records, ct);
        var taxes = await scope.Db.PostingRule.AsNoTracking().Select(r => new { r.Place, r.Account.Number }).ToDictionaryAsync(r => r.Place, r => r.Number, StringComparer.Ordinal, ct);
        var kit = set is null ? null : new BookingKit(
            new LedgerRules(set.Plan, profile, t => taxes.GetValueOrDefault(t.Key) ?? taxes.GetValueOrDefault((t with { Percent = null }).Key)), set, key => parties.GetValueOrDefault(key));
        var written = 0;
        foreach (var chunk in records.Where(r => r.Date >= books.BookFrom).Chunk(Together))
        {
            // what is there already is left out before anything is worked out: a contact gets a number of its own only for what is booked
            var there = await ThereAsync(chunk, asked, ct);
            List<(LedgerSource Record, LedgerOutcome Outcome, string? Party)> ready = [];
            foreach (var record in chunk.Where(r => !there.Contains(r.Key)))
            {
                var (outcome, party) = asked == Asked.ToList ? (Listed(record, kit, parties, currency), null)
                    : kit is null || (books.Chart != DatevChart.None && set!.Chart != books.Chart) ? (LedgerOutcome.Of(LedgerGapCode.ChartDiffers), null)
                    : !string.Equals(record.Currency, currency, StringComparison.OrdinalIgnoreCase) ? (LedgerOutcome.Of(LedgerGapCode.Currency), null)
                    : await WorkOutAsync(record, kit, parties, ct);
                if (party is not null)
                {
                    parties[record.Key] = party;
                }

                ready.Add((record, outcome, party));
            }

            if (ready.Count > 0)
            {
                written += await WriteAsync(books, set, profile, ready, asked, told, toldOf, ct);
            }
        }

        return written;
    }

    // ------------------------------------------------------------------------------------------------------------- what is to do

    private async Task<bool> AnythingAsync(IReadOnlyList<LedgerSource> records, Books books, Asked asked, CancellationToken ct)
    {
        foreach (var chunk in records.Where(r => r.Date >= books.BookFrom).Chunk(500))
        {
            if ((await ThereAsync(chunk, asked, ct)).Count < chunk.Length)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What of <paramref name="records"/> is settled: booked, or set aside by somebody. What stands in the journal is never booked again, whoever asks.</summary>
    private async Task<HashSet<string>> ThereAsync(IReadOnlyCollection<LedgerSource> records, Asked asked, CancellationToken ct)
    {
        var keys = records.Select(r => r.Key).ToList();
        var entries = await scope.Db.JournalEntry.AsNoTracking().Where(e => keys.Contains(e.SourceKey!))
            .Select(e => new { e.SourceKey, Undone = scope.Db.JournalEntry.Any(r => r.ReversesId == e.Id) }).ToListAsync(ct);
        var there = entries.GroupBy(e => e.SourceKey!).Where(g => asked is Asked.ByNobody or Asked.ToList || g.Any(e => !e.Undone)).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);

        // booked by hand or set aside, a person decided about the record; who asks for one that was undone decides anew
        there.UnionWith(await scope.Db.Unposted.AsNoTracking()
            .Where(u => keys.Contains(u.SourceKey) && (u.State != UnpostedState.Open || asked == Asked.ToList || (asked != Asked.ForOne && u.Reason == LedgerGapCode.Reversed))).Select(u => u.SourceKey).ToListAsync(ct));
        there.UnionWith(await CoveredAsync(records, ct));
        return there;
    }

    /// <summary>
    /// Those of <paramref name="records"/> that are part of one that was booked or set aside as a whole (<see cref="LedgerSource.Whole"/>). Undone, the whole still speaks for its parts, until it is
    /// booked anew: then its entry has only what is its own.
    /// </summary>
    internal async Task<IReadOnlyCollection<string>> CoveredAsync(IEnumerable<LedgerSource> records, CancellationToken ct)
    {
        var parts = records.Where(r => r.Whole is not null).ToList();
        if (parts.Count == 0)
        {
            return [];
        }

        var keys = parts.Select(r => r.Whole!.Key).Distinct(StringComparer.Ordinal).ToList();
        var entries = (await scope.Db.JournalEntry.AsNoTracking().Where(e => keys.Contains(e.SourceKey!))
            .Select(e => new { e.SourceKey, e.SourceRun, Sales = e.Lines.Where(l => l.TaxRole == LedgerTaxRole.SaleBase || l.TaxRole == LedgerTaxRole.SaleTax).Sum(l => l.Credit - l.Debit) }).ToListAsync(ct))
            .GroupBy(e => e.SourceKey!).ToDictionary(g => g.Key, g => g.MaxBy(e => e.SourceRun)!.Sales, StringComparer.Ordinal);
        var settled = await scope.Db.Unposted.AsNoTracking().Where(u => keys.Contains(u.SourceKey) && u.State != UnpostedState.Open).ToDictionaryAsync(u => u.SourceKey, u => u.Amount, StringComparer.Ordinal, ct);
        return
        [
            .. parts.Where(r => entries.TryGetValue(r.Whole!.Key, out var sales) ? sales == r.Whole.Sales : settled.TryGetValue(r.Whole.Key, out var amount) && amount == r.Whole.Amount).Select(r => r.Key),
        ];
    }

    /// <summary>The accounts of customers and suppliers the related records stand on.</summary>
    private async Task<Dictionary<string, string>> PartiesAsync(IReadOnlyList<LedgerSource> records, CancellationToken ct)
    {
        Dictionary<string, string> parties = new(StringComparer.Ordinal);
        foreach (var keys in records.SelectMany(r => r.StandsOn.Concat(r.Related)).Distinct(StringComparer.Ordinal).Chunk(500))
        {
            foreach (var entry in await scope.Db.JournalEntry.AsNoTracking().Where(e => keys.Contains(e.SourceKey!) && e.Party != null).OrderBy(e => e.SourceRun)
                         .Select(e => new { e.SourceKey, e.Party }).ToListAsync(ct))
            {
                parties[entry.SourceKey!] = entry.Party!;
            }
        }

        return parties;
    }

    /// <summary>
    /// What keeps a record waiting that nobody wanted booked: that the company books by hand, or what no attempt could book either. A contact gets no number for it. One without lines is not worth a word.
    /// </summary>
    private static LedgerOutcome Listed(LedgerSource record, BookingKit? kit, Dictionary<string, string> parties, string currency)
    {
        if (!string.Equals(record.Currency, currency, StringComparison.OrdinalIgnoreCase))
        {
            return LedgerOutcome.Of(LedgerGapCode.Currency);
        }

        var outcome = kit is null ? null : record.Book(kit, record.StandsOn.Select(parties.GetValueOrDefault).FirstOrDefault(p => p is not null) ?? string.Empty);
        return outcome is { Lines.Count: 0, Gaps.Count: 0 } ? outcome
            : outcome?.Gaps.FirstOrDefault(g => UnpostedService.ByHand.Contains(g.Code)) is { } gap ? LedgerOutcome.Of(gap.Code, gap.Key)
            : LedgerOutcome.Of(LedgerGapCode.AutoPostOff);
    }

    /// <summary>The lines of a record. The account of the contact is asked for only when it is needed: a contact gets its number for good.</summary>
    private async Task<(LedgerOutcome Outcome, string? Party)> WorkOutAsync(LedgerSource record, BookingKit kit, Dictionary<string, string> parties, CancellationToken ct)
    {
        var known = record.StandsOn.Select(parties.GetValueOrDefault).FirstOrDefault(p => p is not null);
        var outcome = record.Book(kit, known ?? string.Empty);
        if (record.Role is not { } role || known is not null)
        {
            return (outcome, outcome.Lines.Count > 0 ? known : null);
        }

        var missing = new DatevSlot(role == DatevRole.Debtor ? DatevPurpose.DebtorCollective : DatevPurpose.CreditorCollective).Key;
        var others = outcome.Gaps.Where(g => g.Code != LedgerGapCode.AccountMissing || g.Key != missing).ToList();
        if (others.Count > 0 || outcome.Gaps.Count == 0)
        {
            // something else is missing too: that is the reason to name, for the account of the contact was never asked for
            return (outcome with { Gaps = others }, null);
        }

        var party = await scope.Datev.AssignPartyAsync(record.Contact, role, ct);
        return party is null ? (outcome, null) : (record.Book(kit, party), party);
    }

    // ------------------------------------------------------------------------------------------------------------- writing

    private async Task<int> WriteAsync(
        Books books, DatevAccountSet? set, TaxProfile profile, List<(LedgerSource Record, LedgerOutcome Outcome, string? Party)> ready, Asked asked, EventEnvelope? told, string? toldOf, CancellationToken ct)
    {
        var db = scope.Db;
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await scope.HoldAsync(ct);

        // somebody else may have been faster since the look before
        var there = await ThereAsync([.. ready.Select(r => r.Record)], asked, ct);
        var closed = await scope.ClosedUntilAsync(ct);
        var keys = ready.Select(r => r.Record.Key).ToList();
        var margins = ready.Where(r => r.Record.HasMargin).Select(r => LedgerSources.MarginKey(r.Record.TaxDay)).Distinct().ToList();
        var waiting = (await db.Unposted.Where(u => keys.Contains(u.SourceKey) || margins.Contains(u.SourceKey)).ToListAsync(ct)).ToDictionary(u => u.SourceKey, StringComparer.Ordinal);
        var runs = await db.JournalEntry.AsNoTracking().Where(e => keys.Contains(e.SourceKey!)).GroupBy(e => e.SourceKey!).Select(g => new { g.Key, Last = g.Max(e => e.SourceRun) }).ToDictionaryAsync(g => g.Key, g => g.Last, ct);
        var chart = new ChartOfNow(scope, books, set, profile, await db.Account.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).ToListAsync(ct));
        var written = 0;
        foreach (var (record, outcome, party) in ready.Where(r => !there.Contains(r.Record.Key)))
        {
            var gap = outcome.Gaps.Count > 0 ? outcome.Gaps[0] : chart.Gap(outcome.Lines);
            var row = waiting.GetValueOrDefault(record.Key);
            if (gap is not null)
            {
                waiting[record.Key] = Wait(row, record, gap, told, toldOf);
                if (record.HasMargin && row is null)
                {
                    // booked by hand from here on, nobody would name its tax; once is enough, or every run would open a reminder again that is settled
                    Remind(waiting, record, Ledger.OpenDay(record.Date, closed));
                }

                continue;
            }

            if (outcome.Lines.Count == 0)
            {
                // nothing to book, as when an offset stays on one account
                Settle(row, null);
                if (row is not null)
                {
                    row.Amount = record.Amount;
                }

                continue;
            }

            var day = Ledger.OpenDay(record.Date, closed);
            var entry = await writer.AddAsync(
                new JournalEntry
                {
                    EntryDate = day, TaxDay = record.TaxDay, Source = EntrySource.Automatic, ReferenceType = record.ReferenceType, ReferenceId = record.ReferenceId, SourceKey = record.Key, SourceDate = record.Date, Party = party,
                    ReferenceLabel = record.Label is { } label ? AccountingScope.Cut(label, JournalEntry.LabelLength) : null, SourceRun = runs.GetValueOrDefault(record.Key) + 1,
                    EventId = told is not null && toldOf == record.Key && !runs.ContainsKey(record.Key) ? told.Id : null,
                    Text = day == record.Date ? record.Text : AccountingScope.Cut(record.Text, JournalEntry.TextLength - 40) + " " + scope.T("accounting.Entry.Moved", record.Date),
                },
                [.. outcome.Lines.Select(l => new NewLine(chart.Of(l, record), LedgerSides.Of(l.Amount), l.Tax))], closed, ct);
            Settle(row, entry);
            if (record.HasMargin)
            {
                Remind(waiting, record, entry.EntryDate);
            }

            written++;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return written;
    }

    private Unposted Wait(Unposted? row, LedgerSource record, LedgerGap gap, EventEnvelope? told, string? toldOf)
    {
        if (row is null)
        {
            row = new Unposted { AppId = Guid.CreateVersion7(), SourceKey = record.Key };
            scope.Db.Add(row);
        }

        if (row.EventId is null && told is not null && toldOf == record.Key)
        {
            (row.EventId, row.EventType) = (told.Id, told.Type);
        }

        (row.Date, row.TaxDay, row.ReferenceType, row.ReferenceId, row.ReferenceLabel) = (record.Date, record.TaxDay, record.ReferenceType, record.ReferenceId, record.Label is { } label ? AccountingScope.Cut(label, JournalEntry.LabelLength) : null);
        (row.Text, row.Amount, row.Currency) = (record.Text, record.Amount, record.Currency);
        (row.Reason, row.Place) = (gap.Code, gap.Key);
        Open(row);
        return row;
    }

    /// <summary>It waits again.</summary>
    public static void Open(Unposted row) => (row.State, row.ResolvedAt, row.Note, row.Entry, row.EntryId) = (UnpostedState.Open, null, null, null, null);

    private void Settle(Unposted? row, JournalEntry? entry)
    {
        if (row is not null)
        {
            (row.State, row.ResolvedAt, row.Note, row.Entry) = (UnpostedState.Booked, scope.Now, null, entry);
        }
    }

    /// <summary>
    /// The tax of the margin scheme is in the margin, which no invoice names: once a month somebody has to book it. Another sale of the month makes the reminder open again.
    /// </summary>
    private void Remind(Dictionary<string, Unposted> waiting, LedgerSource record, DateOnly booked)
    {
        var key = LedgerSources.MarginKey(record.TaxDay);
        if (!waiting.TryGetValue(key, out var row))
        {
            var month = AccountingScope.LastDay(record.TaxDay.Year, record.TaxDay.Month);
            waiting[key] = row = new Unposted
            {
                AppId = Guid.CreateVersion7(), SourceKey = key, Currency = record.Currency, Reason = LedgerGapCode.MarginTax, Date = month < booked ? booked : month,
                Text = scope.T("accounting.Entry.Margin", record.TaxDay.ToString("MMMM yyyy", Kernel.Home.HomeClock.CultureOf(scope.Language))),
            };
            scope.Db.Add(row);
        }

        if (row.Date < booked)
        {
            // the month of the sale is closed: the tax is booked in the one that is open
            row.Date = booked;
        }

        // an entry by hand counts for the VAT on its own day
        row.TaxDay = row.Date;

        Open(row);
    }

    /// <summary>The accounts of the books as the lines find them; what DATEV names and the books do not have yet is made.</summary>
    private sealed class ChartOfNow
    {
        private readonly AccountingScope _scope;
        private readonly Books _books;
        private readonly DatevAccountSet? _set;
        private readonly TaxProfile _profile;
        private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);

        public ChartOfNow(AccountingScope scope, Books books, DatevAccountSet? set, TaxProfile profile, IEnumerable<Account> accounts)
        {
            (_scope, _books, _set, _profile) = (scope, books, set, profile);
            foreach (var account in accounts.OrderBy(a => a.UpdateState != UpdateState.Deleted))
            {
                // one that is there comes after one that was deleted with the same number
                _accounts[account.Number] = account;
            }
        }

        /// <summary>The first account that takes nothing any more; null for none.</summary>
        public LedgerGap? Gap(IEnumerable<LedgerPosting> lines) => lines.Select(NumberOf)
            .Where(n => _accounts.TryGetValue(n, out var account) && (!account.IsActive || account.UpdateState == UpdateState.Deleted)).Select(n => new LedgerGap(LedgerGapCode.AccountClosed, n)).FirstOrDefault();

        public Account Of(LedgerPosting line, LedgerSource record)
        {
            var number = NumberOf(line);
            if (!_accounts.TryGetValue(number, out var account))
            {
                var tax = TaxOf(line, number);
                account = new Account { Number = number, Type = line.Type, Name = AccountingScope.Cut(NameOf(line, record), Account.NameLength), TaxRole = tax?.Role, TaxCase = tax?.TaxCase, TaxPercent = tax?.Percent };
                _scope.Db.Add(account);
                _accounts[number] = account;
            }

            return account;
        }

        /// <summary>
        /// What an amount booked on the new account by hand means for the VAT: not what its first line happens to be, but what all places agree on that lead there. An account of a cost category takes
        /// every rate, so it says nothing.
        /// </summary>
        private LedgerTax? TaxOf(LedgerPosting line, string number)
        {
            if (line.Slot is null)
            {
                return line.Tax;
            }

            var places = _set?.Plan.PlacesOf(number, _books.AccountLength) ?? [];
            return places.Count > 0 && BooksService.TaxOf(places, _profile) is { Percent: not null } tax ? tax : null;
        }

        /// <summary>DATEV may have accounts of another length by now: the books keep the one they began with.</summary>
        private string NumberOf(LedgerPosting line) =>
            line.Slot is null ? line.Account : DatevAccountPlan.Fit(line.Account, _books.AccountLength + (line.IsParty ? 1 : 0)) ?? line.Account;

        private string NameOf(LedgerPosting line, LedgerSource record)
        {
            // the account of one customer or supplier has their name, the one of all of them that of its place
            var collective = line.IsParty && _set?.Plan.Plain(line.Slot!.Purpose) == line.Account;
            return line.IsParty && !collective && !string.IsNullOrWhiteSpace(record.ContactName) ? record.ContactName
                : line.Slot is { } slot ? BooksService.NameOf(_books.Chart, slot, line.Account, _scope.Language) ?? _set?.NameOf(slot) ?? line.Account
                : line.Account;
        }
    }
}
