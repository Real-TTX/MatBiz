using MatBiz.Accounting.Data;
using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Domain.Accounting;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>
/// The journal (E-11), for pages and API alike. An entry is written once: whoever made a mistake undoes it with another one. An entry by hand is written as a draft, line by line, and counts only once it
/// is booked.
/// </summary>
public sealed class JournalService
{
    /// <summary>The most lines of an entry by hand.</summary>
    public const int MaxLines = 200;

    private readonly AccountingScope _scope;
    private readonly EntryWriter _writer;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal JournalService(AccountingScope scope, EntryWriter writer) => (_scope, _writer) = (scope, writer);

    private AccountingDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- reading

    /// <summary>What the list offers, in the language of the one who acts.</summary>
    public async Task<ListDefinitionDto> ListDefinitionAsync(CancellationToken ct = default) => (await SpecAsync(ct)).Describe(_scope.Language);

    private async Task<ListSpec<JournalEntry>> SpecAsync(CancellationToken ct) => JournalList.Spec(await _scope.TodayAsync(ct), (await _scope.Datev.SetAsync(ct))?.FiscalYearStartMonth ?? 1);

    /// <summary>One page of the journal, the newest number first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<JournalEntryDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(AccountingRights.Read);
        var page = await ListRunner.RunAsync(Db.JournalEntry.AsNoTracking().Include(e => e.Reverses), request, await SpecAsync(ct), e => e, ct);
        return new PageResult<JournalEntryDto>(await ToDtosAsync(page.Items, full: false, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>Every line of the journal a request selects, entry after entry, for a file.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    internal async IAsyncEnumerable<(JournalEntry Entry, JournalLine Line)> LinesAsync(ListRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Export);
        await foreach (var entry in ListRunner.AllAsync(Db.JournalEntry.AsNoTracking().Include(e => e.Lines).ThenInclude(l => l.Account), request, await SpecAsync(ct), e => e).WithCancellation(ct))
        {
            foreach (var line in entry.Lines.OrderBy(l => l.Position))
            {
                yield return (entry, line);
            }
        }
    }

    /// <summary>An entry with its lines; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<JournalEntryDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await WithLines().FirstOrDefaultAsync(e => e.AppId == id, ct) is { } entry ? (await ToDtosAsync([entry], full: true, ct))[0] : null;
    }

    /// <summary>The entries of a record with their lines, the first one first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<JournalEntryDto>> OfRecordAsync(Guid record, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await ToDtosAsync(await Of(WithLines(), record, await _scope.PaymentKeysAsync(record, ct)).OrderBy(e => e.Id).ToListAsync(ct), full: true, ct);
    }

    internal async Task<int> CountOfRecordAsync(Guid record, CancellationToken ct) => await Of(Db.JournalEntry, record, await _scope.PaymentKeysAsync(record, ct)).CountAsync(ct);

    /// <summary>The entries of a record: its own, those of a payment that also stands at another document, what a person booked for such a payment, and what undid one of them.</summary>
    private IQueryable<JournalEntry> Of(IQueryable<JournalEntry> entries, Guid record, IReadOnlyList<string> payments) => entries.Where(e =>
        e.ReferenceId == record || payments.Contains(e.SourceKey!) || payments.Contains(e.Reverses!.SourceKey!) || Db.Unposted.Any(u => u.EntryId == e.Id && payments.Contains(u.SourceKey)));

    internal async Task<IReadOnlyList<JournalEntryDto>> SearchAsync(string text, int max, CancellationToken ct) =>
        await ToDtosAsync(await (await SpecAsync(ct)).Search!(Db.JournalEntry.AsNoTracking().Include(e => e.Reverses), text.Trim()).OrderByDescending(e => e.Id).Take(max).ToListAsync(ct), full: false, ct);

    private IQueryable<JournalEntry> WithLines() => Db.JournalEntry.AsNoTracking().Include(e => e.Reverses).Include(e => e.Lines).ThenInclude(l => l.Account);

    private async Task<IReadOnlyList<JournalEntryDto>> ToDtosAsync(IReadOnlyList<JournalEntry> entries, bool full, CancellationToken ct)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var ids = entries.Select(e => e.Id).ToList();
        var undone = await Db.JournalEntry.AsNoTracking().Where(e => ids.Contains(e.ReversesId!.Value)).Select(e => new { Of = e.ReversesId!.Value, e.AppId, e.Number }).ToDictionaryAsync(e => e.Of, ct);
        var people = await _scope.PeopleAsync(entries.Select(e => e.CreateUserId), ct);
        var profile = await _scope.ProfileAsync(ct);
        var may = _scope.May(AccountingRights.Book);
        return
        [
            .. entries.Select(e => new JournalEntryDto
            {
                Id = e.AppId, Number = e.Number, EntryDate = e.EntryDate, TaxDay = e.TaxDay, Text = e.Text, Source = e.Source, ReferenceType = e.ReferenceType, ReferenceId = e.ReferenceId,
                ReferenceLabel = e.ReferenceLabel, ReversesId = e.Reverses?.AppId, ReversesNumber = e.Reverses?.Number, ReversedById = undone.GetValueOrDefault(e.Id)?.AppId,
                ReversedByNumber = undone.GetValueOrDefault(e.Id)?.Number, Total = e.Total, PostedAt = e.CreateDate, PostedBy = e.CreateUserId is { } person ? people.GetValueOrDefault(person) : null,
                CanReverse = may && e.ReversesId is null && !undone.ContainsKey(e.Id),
                Lines = !full ? [] :
                [
                    .. e.Lines.OrderBy(l => l.Position).Select(l => new JournalLineDto
                    {
                        AccountId = l.Account.AppId, Account = l.Account.Number, AccountName = l.Account.Name, Debit = l.Debit, Credit = l.Credit, TaxRole = l.TaxRole, TaxCase = l.TaxCase, TaxPercent = l.TaxPercent,
                        TaxLabel = l.TaxRole is { } role && l.TaxCase is { } taxCase ? AccountingScope.TaxLabel(new LedgerTax(role, taxCase, l.TaxPercent), profile, _scope.Language) : null,
                    }),
                ],
            }),
        ];
    }

    // ------------------------------------------------------------------------------------------------------------- booking

    /// <summary>Books an entry by hand. A call that comes twice with the same id books once.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_set_up</c>, <c>id_taken</c>, <c>too_few_lines</c>, <c>not_balanced</c>, <c>too_many</c>, <c>unposted_settled</c>, at their fields <c>required</c>,
    /// <c>too_long</c>, <c>before_start</c>, <c>date_future</c>, <c>books_closed</c>, <c>account_unknown</c>, <c>account_closed</c>, <c>both_sides</c>, <c>negative</c>, <c>no_amount</c>, <c>too_fine</c>,
    /// <c>too_large</c>.
    /// </exception>
    public async Task<JournalEntryDto> PostAsync(PostingInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        Db.ChangeTracker.Clear();
        Guid id;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldAsync(ct);
            id = await PostAsync(input, null, ct);
            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw AccountingScope.NotFound();
    }

    /// <summary>Writes it inside the open transaction that holds the journal; <paramref name="draft"/> goes with it.</summary>
    private async Task<Guid> PostAsync(PostingInput input, EntryDraft? draft, CancellationToken ct)
    {
        var books = await _scope.RequireBooksAsync(ct);
        var text = AccountingScope.Require(input.Text, JournalEntry.TextLength, nameof(input.Text), "accounting.Error.TextRequired");
        var day = input.EntryDate ?? await _scope.TodayAsync(ct);
        if (input.Id is { } wanted && wanted != Guid.Empty && await Db.JournalEntry.AsNoTracking().FirstOrDefaultAsync(e => e.AppId == wanted, ct) is { } there)
        {
            // the same call once more, not another entry under its id
            return there.Source == EntrySource.Manual && there.Text == text && there.EntryDate == day && there.Total == input.Lines.Sum(l => l.Debit) ? there.AppId : throw AccountingScope.Taken();
        }

        await CheckDayAsync(books, day, ct);
        if (input.Lines.Count > MaxLines)
        {
            throw new BizException("too_many", "accounting.Error.TooManyLines", MaxLines);
        }

        var numbers = input.Lines.Select(l => l.Account?.Trim()).OfType<string>().Distinct().ToList();
        var accounts = await Db.Account.Where(a => numbers.Contains(a.Number)).ToDictionaryAsync(a => a.Number, StringComparer.Ordinal, ct);
        var set = await _scope.Datev.SetAsync(ct);
        var profile = await _scope.ProfileAsync(ct);
        List<NewLine> lines = [];
        for (var i = 0; i < input.Lines.Count; i++)
        {
            var account = Usable(accounts.GetValueOrDefault(input.Lines[i].Account?.Trim() ?? string.Empty), input.Lines[i].Account, $"{nameof(input.Lines)}[{i}]");

            // what an amount means for the VAT says its account, as long as only one case and rate goes there
            var tax = BooksService.TaxOf(account, set?.Plan.PlacesOf(account.Number, books.AccountLength) ?? [], profile);
            lines.Add(new NewLine(account, new LedgerSides(input.Lines[i].Debit, input.Lines[i].Credit), tax));
        }

        Unposted? settles = null;
        if (input.UnpostedId is { } open)
        {
            settles = await Db.Unposted.FirstOrDefaultAsync(u => u.AppId == open, ct) ?? throw AccountingScope.NotFound();
            if (settles.State != UnpostedState.Open)
            {
                throw new BizException("unposted_settled", "accounting.Error.UnpostedSettled");
            }
        }

        var entry = await _writer.AddAsync(
            new JournalEntry
            {
                AppId = AccountingScope.NewId(input.Id), EntryDate = day, TaxDay = day, Text = text, Source = EntrySource.Manual, ReferenceType = settles?.ReferenceType, ReferenceId = settles?.ReferenceId,
                ReferenceLabel = settles?.ReferenceLabel,
            },
            lines, await _scope.ClosedUntilAsync(ct), ct);
        if (settles is not null)
        {
            (settles.State, settles.ResolvedAt, settles.Entry) = (UnpostedState.Booked, _scope.Now, entry);
        }

        if (draft is not null)
        {
            await DropAsync(draft, ct);
        }

        await Db.SaveChangesAsync(ct);
        return entry.AppId;
    }

    private async Task CheckDayAsync(Books books, DateOnly day, CancellationToken ct)
    {
        if (day < books.BookFrom)
        {
            throw AccountingScope.At(nameof(PostingInput.EntryDate), "before_start", "accounting.Error.BeforeStart", books.BookFrom);
        }

        if (day > (await _scope.TodayAsync(ct)).AddYears(1))
        {
            throw AccountingScope.At(nameof(PostingInput.EntryDate), "date_future", "accounting.Error.DateFuture");
        }

        if (await _scope.ClosedUntilAsync(ct) is { } closed && day <= closed)
        {
            throw EntryWriter.Closed(closed);
        }
    }

    private static Account Usable(Account? account, string? number, string field) =>
        string.IsNullOrWhiteSpace(number) ? throw AccountingScope.At(field, "required", "accounting.Error.AccountRequired")
        : account is null ? throw AccountingScope.At(field, "account_unknown", "accounting.Error.AccountUnknown", number.Trim())
        : !account.IsActive ? throw AccountingScope.At(field, "account_closed", "accounting.Error.AccountClosed", account.Number)
        : account;

    /// <summary>
    /// Undoes an entry with one that has the sides swapped, on the same day while its month is open, else on the first open one. A record MatBiz had booked waits in "not booked" from then on; what an
    /// entry by hand settled there is open again.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>is_reversal</c>, <c>already_reversed</c>.</exception>
    public async Task<JournalEntryDto> ReverseAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        var company = await _scope.CompanyAsync(ct);
        Db.ChangeTracker.Clear();
        Guid undone;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldAsync(ct);
            var entry = await Db.JournalEntry.Include(e => e.Lines).ThenInclude(l => l.Account).FirstOrDefaultAsync(e => e.AppId == id, ct) ?? throw AccountingScope.NotFound();
            if (entry.ReversesId is not null)
            {
                throw new BizException("is_reversal", "accounting.Error.IsReversal");
            }

            if (await Db.JournalEntry.AnyAsync(e => e.ReversesId == entry.Id, ct))
            {
                throw new BizException("already_reversed", "accounting.Error.AlreadyReversed");
            }

            var closed = await _scope.ClosedUntilAsync(ct);
            var reversal = await _writer.AddAsync(
                new JournalEntry
                {
                    EntryDate = Ledger.OpenDay(entry.EntryDate, closed), TaxDay = entry.TaxDay, Source = EntrySource.Manual, Reverses = entry, ReferenceType = entry.ReferenceType, ReferenceId = entry.ReferenceId,
                    ReferenceLabel = entry.ReferenceLabel, Text = AccountingScope.Cut(Text.In(company.Language, "accounting.Entry.Reversal", entry.Number, entry.Text), JournalEntry.TextLength),
                },
                [
                    .. entry.Lines.OrderBy(l => l.Position).Select(l => new NewLine(
                        l.Account, Ledger.Reverse(new LedgerSides(l.Debit, l.Credit)), l.TaxRole is { } role && l.TaxCase is { } taxCase ? new LedgerTax(role, taxCase, l.TaxPercent) : null)),
                ],
                closed, ct);
            await WaitAgainAsync(entry, company.Currency, ct);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            undone = reversal.AppId;
        }

        return await FindAsync(undone, ct) ?? throw AccountingScope.NotFound();
    }

    private async Task WaitAgainAsync(JournalEntry entry, string currency, CancellationToken ct)
    {
        if (entry.SourceKey is not { } key)
        {
            foreach (var settled in await Db.Unposted.Where(u => u.EntryId == entry.Id && u.State == UnpostedState.Booked).ToListAsync(ct))
            {
                Booker.Open(settled);
            }

            return;
        }

        var row = await Db.Unposted.FirstOrDefaultAsync(u => u.SourceKey == key, ct);
        if (row is null)
        {
            row = new Unposted { SourceKey = key };
            Db.Add(row);
        }

        (row.Date, row.TaxDay, row.ReferenceType, row.ReferenceId, row.ReferenceLabel, row.Text) = (entry.SourceDate ?? entry.EntryDate, entry.TaxDay, entry.ReferenceType, entry.ReferenceId, entry.ReferenceLabel, entry.Text);
        (row.Amount, row.Currency, row.Reason, row.Place) = (entry.Total, currency, LedgerGapCode.Reversed, entry.Number);
        Booker.Open(row);
    }

    // ------------------------------------------------------------------------------------------------------------- drafts

    /// <summary>The entries by hand that are not booked yet, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<EntryDraftDto>> DraftsAsync(CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        return await ToDtosAsync(await Db.EntryDraft.AsNoTracking().OrderByDescending(d => d.Id).Take(50).ToListAsync(ct), ct);
    }

    /// <summary>A draft with its lines; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<EntryDraftDto?> DraftAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        return await Db.EntryDraft.AsNoTracking().FirstOrDefaultAsync(d => d.AppId == id, ct) is { } draft ? (await ToDtosAsync([draft], ct))[0] : null;
    }

    private async Task<IReadOnlyList<EntryDraftDto>> ToDtosAsync(IReadOnlyList<EntryDraft> drafts, CancellationToken ct)
    {
        var ids = drafts.Select(d => d.Id).ToList();
        var lines = (await Db.EntryDraftLine.AsNoTracking().Include(l => l.Account).Where(l => ids.Contains(l.DraftId)).OrderBy(l => l.Id).ToListAsync(ct)).ToLookup(l => l.DraftId);
        var open = drafts.Select(d => d.UnpostedId).OfType<Guid>().ToList();
        var settles = open.Count == 0 ? [] : await Db.Unposted.AsNoTracking().Where(u => open.Contains(u.AppId)).ToDictionaryAsync(u => u.AppId, u => u.Text, ct);
        return
        [
            .. drafts.Select(d =>
            {
                var sides = lines[d.Id].Select(l => new LedgerSides(l.Debit, l.Credit)).ToList();
                return new EntryDraftDto
                {
                    Id = d.AppId, Revision = d.Revision, EntryDate = d.EntryDate, Text = d.Text, UnpostedId = d.UnpostedId, UnpostedLabel = d.UnpostedId is { } u ? settles.GetValueOrDefault(u) : null,
                    Debit = sides.Sum(s => s.Debit), Credit = sides.Sum(s => s.Credit), Difference = Ledger.Difference(sides), IsComplete = Ledger.Check(sides).Problem == LedgerProblem.None,
                    Lines =
                    [
                        .. lines[d.Id].Select(l => new EntryDraftLineDto { Id = l.AppId, Revision = l.Revision, Account = l.Account.Number, AccountName = l.Account.Name, Debit = l.Debit, Credit = l.Credit }),
                    ],
                };
            }),
        ];
    }

    /// <summary>Begins an entry by hand, or changes the day and the text of the draft with <paramref name="id"/>.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_set_up</c>, <c>not_found</c>, <c>conflict</c>, <c>id_taken</c>, <c>unposted_settled</c>, at their fields <c>required</c>, <c>too_long</c>,
    /// <c>before_start</c>, <c>date_future</c>, <c>books_closed</c>.
    /// </exception>
    public async Task<EntryDraftDto> SaveDraftAsync(EntryDraftInput input, Guid? id = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        var books = await _scope.RequireBooksAsync(ct);
        var text = AccountingScope.Require(input.Text, JournalEntry.TextLength, nameof(input.Text), "accounting.Error.TextRequired");
        Db.ChangeTracker.Clear();
        EntryDraft draft;
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            if (id is { } known)
            {
                draft = await HoldDraftAsync(known, ct);
                Db.ExpectRevision(draft, input.Revision);
            }
            else
            {
                draft = new EntryDraft { AppId = AccountingScope.NewId(input.Id), UnpostedId = input.UnpostedId };
                if (await Db.EntryDraft.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(d => d.AppId == draft.AppId, ct) || await Db.JournalEntry.AnyAsync(e => e.AppId == draft.AppId, ct))
                {
                    throw AccountingScope.Taken();
                }

                if (input.UnpostedId is { } open && !await Db.Unposted.AnyAsync(u => u.AppId == open && u.State == UnpostedState.Open, ct))
                {
                    throw new BizException("unposted_settled", "accounting.Error.UnpostedSettled");
                }

                Db.Add(draft);
            }

            var day = input.EntryDate ?? (id is null ? await _scope.TodayAsync(ct) : draft.EntryDate);
            await CheckDayAsync(books, day, ct);
            (draft.EntryDate, draft.Text) = (day, text);
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await DraftAsync(draft.AppId, ct) ?? throw AccountingScope.NotFound();
    }

    /// <summary>Throws a draft away.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>.</exception>
    public Task DeleteDraftAsync(Guid id, CancellationToken ct = default) => WithDraftAsync(id, DropAsync, ct);

    /// <summary>Books a draft: the entry gets its id, so a second click books nothing more.</summary>
    /// <exception cref="BizException">As <see cref="PostAsync(PostingInput, CancellationToken)"/>, and <c>not_found</c>.</exception>
    public async Task<JournalEntryDto> PostDraftAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        Db.ChangeTracker.Clear();
        await using (var transaction = await Db.Database.BeginTransactionAsync(ct))
        {
            await _scope.HoldAsync(ct);
            if (!await Db.JournalEntry.AnyAsync(e => e.AppId == id, ct))
            {
                var draft = await HoldDraftAsync(id, ct);
                var lines = await Db.EntryDraftLine.AsNoTracking().Include(l => l.Account).Where(l => l.DraftId == draft.Id).OrderBy(l => l.Id).ToListAsync(ct);
                await PostAsync(
                    new PostingInput
                    {
                        Id = draft.AppId, EntryDate = draft.EntryDate, Text = draft.Text, UnpostedId = draft.UnpostedId, Lines = [.. lines.Select(l => new PostingLineInput(l.Account.Number, l.Debit, l.Credit))],
                    },
                    draft, ct);
                await transaction.CommitAsync(ct);
            }
        }

        return await FindAsync(id, ct) ?? throw AccountingScope.NotFound();
    }

    /// <summary>Writes a new line.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>id_taken</c>, <c>too_many</c>, at their fields <c>required</c>, <c>account_unknown</c>, <c>account_closed</c>, <c>both_sides</c>, <c>negative</c>,
    /// <c>no_amount</c>, <c>too_fine</c>, <c>too_large</c>.
    /// </exception>
    public async Task<EntryDraftDto> AddLineAsync(Guid draftId, EntryDraftLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await WithDraftAsync(draftId, async (draft, stop) =>
        {
            var line = new EntryDraftLine { AppId = AccountingScope.NewId(input.Id), Draft = draft };
            if (await Db.EntryDraftLine.IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).AnyAsync(l => l.AppId == line.AppId, stop))
            {
                throw AccountingScope.Taken();
            }

            if (await Db.EntryDraftLine.CountAsync(l => l.DraftId == draft.Id, stop) >= MaxLines)
            {
                throw new BizException("too_many", "accounting.Error.TooManyLines", MaxLines);
            }

            await ApplyAsync(line, input, stop);
            Db.Add(line);
        }, ct);
        return await DraftAsync(draftId, ct) ?? throw AccountingScope.NotFound();
    }

    /// <summary>Changes a line.</summary>
    /// <exception cref="BizException">As <see cref="AddLineAsync"/>, and <c>conflict</c>.</exception>
    public async Task<EntryDraftDto> ChangeLineAsync(Guid draftId, Guid lineId, EntryDraftLineInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await WithDraftAsync(draftId, async (draft, stop) =>
        {
            var line = await Db.EntryDraftLine.FirstOrDefaultAsync(l => l.AppId == lineId && l.DraftId == draft.Id, stop) ?? throw AccountingScope.NotFound();
            Db.ExpectRevision(line, input.Revision);
            await ApplyAsync(line, input, stop);
        }, ct);
        return await DraftAsync(draftId, ct) ?? throw AccountingScope.NotFound();
    }

    /// <summary>Takes a line off.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>.</exception>
    public async Task<EntryDraftDto> RemoveLineAsync(Guid draftId, Guid lineId, long? revision = null, CancellationToken ct = default)
    {
        await WithDraftAsync(draftId, async (draft, stop) =>
        {
            var line = await Db.EntryDraftLine.FirstOrDefaultAsync(l => l.AppId == lineId && l.DraftId == draft.Id, stop) ?? throw AccountingScope.NotFound();
            Db.ExpectRevision(line, revision);
            line.UpdateState = UpdateState.Deleted;
        }, ct);
        return await DraftAsync(draftId, ct) ?? throw AccountingScope.NotFound();
    }

    private async Task ApplyAsync(EntryDraftLine line, EntryDraftLineInput input, CancellationToken ct)
    {
        var number = input.Account?.Trim();
        var account = Usable(await Db.Account.FirstOrDefaultAsync(a => a.Number == number, ct), number, nameof(input.Account));
        var sides = new LedgerSides(input.Debit, input.Credit);
        if (Ledger.Problem(sides) is not LedgerProblem.None and var problem)
        {
            throw EntryWriter.RefusalAt(problem, input.Credit != 0m && input.Debit == 0m ? nameof(input.Credit) : nameof(input.Debit), [sides]);
        }

        (line.Account, line.Debit, line.Credit) = (account, input.Debit, input.Credit);
    }

    private async Task WithDraftAsync(Guid id, Func<EntryDraft, CancellationToken, Task> change, CancellationToken ct)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await change(await HoldDraftAsync(id, ct), ct);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    /// <summary>The draft, held: nobody writes on it while it is booked.</summary>
    private async Task<EntryDraft> HoldDraftAsync(Guid id, CancellationToken ct) =>
        await Db.EntryDraft.FirstOrDefaultAsync(d => d.AppId == id, ct) is { } draft && await Db.LockAsync(draft, ct) && draft.UpdateState != UpdateState.Deleted ? draft : throw AccountingScope.NotFound();

    private async Task DropAsync(EntryDraft draft, CancellationToken ct)
    {
        foreach (var line in await Db.EntryDraftLine.Where(l => l.DraftId == draft.Id).ToListAsync(ct))
        {
            line.UpdateState = UpdateState.Deleted;
        }

        draft.UpdateState = UpdateState.Deleted;
    }
}
