using MatBiz.Accounting.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounting;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Tax;
using MatBiz.Domain.Accounting;
using MatBiz.Domain.Datev;
using MatBiz.Domain.Tax;
using MatBiz.Kernel.Lists;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Accounting.Business;

/// <summary>What is not booked, and why (E-11). Each of them ends one of three ways: MatBiz books it once the reason is gone, somebody books it by hand, or somebody says why it is not booked.</summary>
public sealed class UnpostedService
{
    /// <summary>What no attempt can book: it takes a decision nobody has written down.</summary>
    internal static readonly LedgerGapCode[] ByHand =
        [LedgerGapCode.WriteOffTax, LedgerGapCode.Prepaid, LedgerGapCode.MarginTax, LedgerGapCode.Practice, LedgerGapCode.TillCash, LedgerGapCode.TillVoucher, LedgerGapCode.Currency, LedgerGapCode.SumDiffers];

    private readonly AccountingScope _scope;
    private readonly LedgerSources _sources;
    private readonly Booker _booker;

    // the scope is internal, so the constructor is too: the module registers a factory
    internal UnpostedService(AccountingScope scope, LedgerSources sources, Booker booker) => (_scope, _sources, _booker) = (scope, sources, booker);

    /// <summary>What the list offers, in the language of the one who acts.</summary>
    public ListDefinitionDto ListDefinition() => UnpostedList.Spec.Describe(_scope.Language);

    /// <summary>One page, the oldest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<PageResult<UnpostedDto>> ListAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        _scope.Demand(AccountingRights.Read);
        var page = await ListRunner.RunAsync(_scope.Db.Unposted.AsNoTracking().Include(u => u.Entry), request, UnpostedList.Spec, u => u, ct);
        return new PageResult<UnpostedDto>(await ToDtosAsync(page.Items, ct), page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>One of them; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<UnpostedDto?> FindAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await _scope.Db.Unposted.AsNoTracking().Include(u => u.Entry).FirstOrDefaultAsync(u => u.AppId == id, ct) is { } row ? (await ToDtosAsync([row], ct))[0] : null;
    }

    /// <summary>What of a record is not booked.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<IReadOnlyList<UnpostedDto>> OfRecordAsync(Guid record, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await ToDtosAsync(await OfRecord(record, await _scope.PaymentKeysAsync(record, ct)).OrderBy(u => u.Id).ToListAsync(ct), ct);
    }

    private IQueryable<Unposted> OfRecord(Guid record, IReadOnlyList<string> payments) => Open().Include(u => u.Entry).Where(u => u.ReferenceId == record || payments.Contains(u.SourceKey));

    private IQueryable<Unposted> Open() => _scope.Db.Unposted.AsNoTracking().Where(u => u.State == UnpostedState.Open);

    /// <summary>How many are open, and the newest of them.</summary>
    internal async Task<(int Count, Guid? Newest, DateOnly? Oldest)> OpenAsync(CancellationToken ct) =>
        (await Open().CountAsync(ct), await Open().OrderByDescending(u => u.Id).Select(u => (Guid?)u.AppId).FirstOrDefaultAsync(ct), await Open().OrderBy(u => u.Date).Select(u => (DateOnly?)u.Date).FirstOrDefaultAsync(ct));

    // ------------------------------------------------------------------------------------------------------------- settling

    /// <summary>Tries to book one of them once more, also a record whose entry somebody undid.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>unposted_settled</c>, <c>by_hand</c>, <c>source_off</c>, <c>source_gone</c>.</exception>
    public async Task<RetryResultDto> RetryAsync(Guid id, CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        var row = await _scope.Db.Unposted.AsNoTracking().FirstOrDefaultAsync(u => u.AppId == id, ct) ?? throw AccountingScope.NotFound();
        if (row.State != UnpostedState.Open)
        {
            throw new BizException("unposted_settled", "accounting.Error.UnpostedSettled");
        }

        if (!CanRetry(row))
        {
            throw new BizException("by_hand", "accounting.Error.ByHand");
        }

        if (!_sources.CanRead(row.SourceKey))
        {
            throw new BizException("source_off", "accounting.Error.SourceOff");
        }

        var around = await _sources.AroundAsync(row.SourceKey, row.ReferenceId, row.Date, ct);
        var records = around.Where(s => s.Key == row.SourceKey).ToList();
        if (records.Count == 0)
        {
            throw new BizException("source_gone", "accounting.Error.SourceGone");
        }

        // an entry that had everything in it comes back as the parts it has by now: all of them, or the months before would be lost
        var covered = await _booker.CoveredAsync(around.Where(s => s.Whole?.Key == row.SourceKey), ct);
        await _booker.BookAsync(records, Asked.ForOne, null, null, ct);
        if (covered.Count > 0)
        {
            await _booker.BookAsync([.. around.Where(s => covered.Contains(s.Key))], Asked.ByNobody, null, null, ct);
        }

        return await LeftAsync([row.Id], ct);
    }

    /// <summary>
    /// What a try of all of them takes: not what somebody undid, that takes a decision for each. Nor, in books kept by hand, what is only listed because it has no entry of its own: an entry by hand does not
    /// name its record, so all of it may be in the journal already.
    /// </summary>
    private async Task<IQueryable<Unposted>> TriedTogetherAsync(CancellationToken ct)
    {
        var rows = Open().Where(u => u.Reason != LedgerGapCode.Reversed && !ByHand.Contains(u.Reason));
        return await _scope.BooksAsync(ct) is { AutoPost: false } ? rows.Where(u => u.Reason != LedgerGapCode.AutoPostOff) : rows;
    }

    /// <summary>Whether <see cref="RetryAllAsync"/> has anything to try.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<bool> CanRetryAllAsync(CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read);
        return await (await TriedTogetherAsync(ct)).AnyAsync(ct);
    }

    /// <summary>Tries all of them once more that MatBiz can book. What somebody undid is left alone, and so is what books kept by hand only list: that takes a decision for each.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>.</exception>
    public async Task<RetryResultDto> RetryAllAsync(CancellationToken ct = default)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        var rows = await (await TriedTogetherAsync(ct)).Select(u => new { u.Id, u.SourceKey, u.Date }).ToListAsync(ct);
        foreach (var month in rows.GroupBy(r => (r.Date.Year, r.Date.Month)).OrderBy(g => g.Key))
        {
            var keys = month.Select(r => r.SourceKey).ToHashSet(StringComparer.Ordinal);
            await _booker.BookAsync([.. (await _sources.OfAsync(month.Min(r => r.Date), month.Max(r => r.Date), ct)).Where(s => keys.Contains(s.Key))], Asked.ForAll, null, null, ct);
        }

        return await LeftAsync([.. rows.Select(r => r.Id)], ct) with { Left = await Open().CountAsync(ct) };
    }

    private async Task<RetryResultDto> LeftAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var left = await Open().CountAsync(u => ids.Contains(u.Id), ct);
        return new RetryResultDto(ids.Count - left, left);
    }

    /// <summary>Says that something is not booked, and why. It can be opened again.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>unposted_settled</c>, at its field <c>required</c>, <c>too_long</c>.</exception>
    public Task<UnpostedDto> DismissAsync(Guid id, DismissInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var note = AccountingScope.Require(input.Note, Unposted.NoteLength, nameof(input.Note), "accounting.Error.NoteRequired");
        return ChangeAsync(id, input.Revision, UnpostedState.Open, row => (row.State, row.ResolvedAt, row.Note) = (UnpostedState.Dismissed, _scope.Now, note), ct);
    }

    /// <summary>Opens one again that somebody had set aside.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>no_company</c>, <c>not_found</c>, <c>conflict</c>, <c>unposted_settled</c>.</exception>
    public Task<UnpostedDto> ReopenAsync(Guid id, long? revision = null, CancellationToken ct = default) => ChangeAsync(id, revision, UnpostedState.Dismissed, Booker.Open, ct);

    private async Task<UnpostedDto> ChangeAsync(Guid id, long? revision, UnpostedState from, Action<Unposted> change, CancellationToken ct)
    {
        _scope.Demand(AccountingRights.Read, AccountingRights.Book);
        var db = _scope.Db;
        db.ChangeTracker.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            // nobody books it meanwhile
            await _scope.HoldAsync(ct);
            var row = await db.Unposted.FirstOrDefaultAsync(u => u.AppId == id, ct) ?? throw AccountingScope.NotFound();
            db.ExpectRevision(row, revision);
            if (row.State != from)
            {
                throw new BizException("unposted_settled", "accounting.Error.UnpostedSettled");
            }

            change(row);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return await FindAsync(id, ct) ?? throw AccountingScope.NotFound();
    }

    // ------------------------------------------------------------------------------------------------------------- words

    private static bool CanRetry(Unposted row) => !ByHand.Contains(row.Reason);

    private async Task<IReadOnlyList<UnpostedDto>> ToDtosAsync(IReadOnlyList<Unposted> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var set = await _scope.Datev.SetAsync(ct);
        var profile = await _scope.ProfileAsync(ct);
        return
        [
            .. rows.Select(u => new UnpostedDto
            {
                Id = u.AppId, Revision = u.Revision, Date = u.Date, ReferenceType = u.ReferenceType, ReferenceId = u.ReferenceId, ReferenceLabel = u.ReferenceLabel, Text = u.Text, Amount = u.Amount,
                Currency = u.Currency, Code = u.Reason, Key = u.Place, Reason = _scope.T("accounting.Reason." + u.Reason, PlaceName(u, set, profile)), State = u.State, ResolvedAt = u.ResolvedAt, Note = u.Note,
                EntryId = u.Entry?.AppId, CanRetry = u.State == UnpostedState.Open && CanRetry(u),
            }),
        ];
    }

    private string PlaceName(Unposted row, DatevAccountSet? set, TaxProfile profile) =>
        row.Place is not { } place ? string.Empty
        : row.Reason == LedgerGapCode.TaxAccountMissing && LedgerTax.Parse(place) is { } tax ? AccountingScope.TaxLabel(tax, profile, _scope.Language)
        : DatevSlot.Parse(place) is { } slot && set is not null ? _scope.T("accounting.Purpose." + slot.Purpose, set.NameOf(slot))
        : place;
}
