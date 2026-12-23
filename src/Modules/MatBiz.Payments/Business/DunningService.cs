using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Payments;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Numbers;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Payments.Business;

/// <summary>
/// Dunning (V-10): the levels of the company, the proposal of a run, the run a person confirms, and its letters. Nothing is written, raised or sent by itself.
/// Everything needs <see cref="PaymentsModule.Read"/>; the proposal, the letters and their amounts the right to read invoices too; the run and the mails
/// <see cref="PaymentsModule.Dunning"/>; the levels <see cref="PaymentsModule.Manage"/>. The PDF names the contact, so it needs the right to read contacts.
/// </summary>
/// <remarks>
/// A run writes one letter per contact and currency, each in a transaction of its own that holds the blocks, the rests of payments and the items of that contact and works the letter out
/// again: what was paid, blocked or dunned since the person saw the proposal is left out. A letter is final with its number; its PDF and its mail come afterwards and can be made up
/// for.
/// </remarks>
public sealed class DunningService
{
    /// <summary>The most levels a company has.</summary>
    public const int MaxLevels = DunningRules.MaxLevels;

    /// <summary>The most invoices one run takes.</summary>
    public const int MaxItems = 5000;

    /// <summary>The mail templates a level may take.</summary>
    public static IReadOnlyList<string> MailTemplates => DunningDefaults.Templates;

    private readonly PaymentScope _scope;
    private readonly ItemLedger _ledger;
    private readonly DunningLetters _letters;
    private readonly ILogger _logger;

    internal DunningService(PaymentScope scope, ItemLedger ledger, DunningLetters letters, ILogger<DunningService> logger)
    {
        _scope = scope;
        _ledger = ledger;
        _letters = letters;
        _logger = logger;
    }

    private PaymentsDbContext Db => _scope.Db;

    /// <summary>Whether the one who acts may see letters.</summary>
    public bool MayRead => _scope.Actor.CompanyId is not null && _scope.Actor.Has(PaymentsModule.Read) && _scope.SeesInvoices;

    // ------------------------------------------------------------------------------------------------------------- levels

    /// <summary>The levels of the company, the first one first.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<DunningLevelsDto> LevelsAsync(CancellationToken ct = default)
    {
        _scope.Demand(PaymentsModule.Read);
        return ToDto(await Db.DunningLevel.AsNoTracking().OrderBy(l => l.Level).ToListAsync(ct));
    }

    /// <summary>
    /// Stores the levels as they are given, in their order; those left out at the end are taken away. Letters that are written keep their name, and an invoice keeps
    /// its level.
    /// </summary>
    /// <param name="levels">All levels, the first one first; their numbers are their places.</param>
    /// <param name="revision">The revision <see cref="LevelsAsync"/> gave.</param>
    /// <param name="ct">The cancellation.</param>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>invalid</c> (none or too many levels, a value out of its range), <c>required</c>, <c>too_long</c>.</exception>
    /// <exception cref="BizConflictException">Somebody changed them meanwhile.</exception>
    public async Task<DunningLevelsDto> SaveLevelsAsync(IReadOnlyList<DunningLevelDto> levels, long revision, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(levels);
        _scope.Demand(PaymentsModule.Manage, PaymentsModule.Read);
        if (levels.Count is 0 or > DunningRules.MaxLevels)
        {
            throw new BizException("invalid", "payments.Error.LevelCount", DunningRules.MaxLevels);
        }

        var wanted = levels.Select((l, i) => Checked(l, i + 1)).ToList();
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await _ledger.HoldNameAsync("levels", ct);
        var rows = await Db.DunningLevel.OrderBy(l => l.Level).ToListAsync(ct);
        if (RevisionOf(rows) != revision)
        {
            throw new BizConflictException(RevisionOf(rows));
        }

        foreach (var level in wanted)
        {
            if (rows.FirstOrDefault(r => r.Level == level.Level) is not { } row)
            {
                row = new DunningLevel { AppId = Guid.CreateVersion7(), Level = level.Level };
                Db.Add(row);
            }

            row.Name = level.Name;
            row.DaysAfter = level.DaysAfter;
            row.Fee = level.Fee;
            row.ChargeInterest = level.ChargeInterest;
            row.PaymentDays = level.PaymentDays;
            row.MailTemplate = level.MailTemplate;
            row.Text = level.Text;
        }

        Db.RemoveRange(rows.Where(r => r.Level > wanted.Count));
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await LevelsAsync(ct);
    }

    private static DunningLevelDto Checked(DunningLevelDto level, int place)
    {
        static int Days(int days, string field) =>
            days is < 0 or > 365 ? throw new BizException("invalid", "payments.Error.LevelDays") { Field = field } : days;

        if (level.Fee is < 0m or > 10_000m || decimal.Round(level.Fee, 2) != level.Fee)
        {
            throw new BizException("invalid", "payments.Error.LevelFee") { Field = nameof(DunningLevelDto.Fee) };
        }

        var template = string.IsNullOrWhiteSpace(level.MailTemplate) ? DunningDefaults.TemplateOf(place) : level.MailTemplate.Trim();
        return new DunningLevelDto(
            place,
            PaymentText.Required(level.Name, DunningLevel.NameLength, nameof(DunningLevelDto.Name), "payments.Error.LevelName"),
            Days(level.DaysAfter, nameof(DunningLevelDto.DaysAfter)),
            level.Fee,
            level.ChargeInterest,
            Days(level.PaymentDays, nameof(DunningLevelDto.PaymentDays)),
            DunningDefaults.Templates.Contains(template) ? template : throw new BizException("invalid", "payments.Error.LevelTemplate") { Field = nameof(DunningLevelDto.MailTemplate) },
            PaymentText.Clean(level.Text, DunningLevel.TextLength, nameof(DunningLevelDto.Text)));
    }

    private static DunningLevelsDto ToDto(List<DunningLevel> rows) => new(
        [.. rows.Select(l => new DunningLevelDto(l.Level, l.Name, l.DaysAfter, l.Fee, l.ChargeInterest, l.PaymentDays, l.MailTemplate, l.Text))], RevisionOf(rows));

    /// <summary>One number for all levels: another one after every change, one taken away included. It fits into a number of JavaScript.</summary>
    private static long RevisionOf(IEnumerable<DunningLevel> rows) => rows.Aggregate(17L, (hash, l) => unchecked((hash * 1_000_003L) + (l.Revision * 31L) + l.Level) & 0x1F_FFFF_FFFF_FFFFL);

    // ------------------------------------------------------------------------------------------------------------- the proposal

    /// <summary>
    /// What a run on <paramref name="asOf"/> (today when null) would write, a letter per contact and currency: invoices whose next level is due, without a block, at least the smallest amount,
    /// after what the company owes the contact is taken off the oldest ones. Nothing is stored.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>.</exception>
    public async Task<DunningProposalDto> ProposeAsync(DateOnly? asOf = null, CancellationToken ct = default)
    {
        _scope.Demand(PaymentsModule.Dunning, PaymentsModule.Read, PaymentScope.ReadInvoices);
        var day = asOf ?? await _scope.TodayAsync(ct);
        var names = _scope.SeesContacts;
        var drafts = (await DraftsAsync(day, ct)).Select(d => d.ToDto(day, names));
        return new DunningProposalDto(day, names
            ? [.. drafts.OrderBy(d => d.ContactName, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Items[0].DocumentNumber, StringComparer.Ordinal)]
            : [.. drafts.OrderBy(d => d.Items[0].DocumentNumber, StringComparer.Ordinal)]);
    }

    /// <summary>How many invoices are due for a letter today (the point in "Zu erledigen").</summary>
    internal async Task<int> DueAsync(CancellationToken ct) => (await DraftsAsync(await _scope.TodayAsync(ct), ct)).Sum(d => d.Items.Count);

    private async Task<List<LetterDraft>> DraftsAsync(DateOnly day, CancellationToken ct)
    {
        var overdue = await Db.OpenItem.AsNoTracking().Where(i => i.Open > 0m && i.DueDate < day).ToListAsync(ct);
        if (overdue.Count == 0)
        {
            return [];
        }

        var levels = await Db.DunningLevel.AsNoTracking().OrderBy(l => l.Level).ToListAsync(ct);
        var blocks = await _scope.BlocksAsync(overdue, day, ct);
        var credits = (await Db.OpenItem.AsNoTracking().Where(i => i.Open < 0m && i.ContactAppId != null).Select(i => new { i.ContactAppId, i.Currency, Amount = -i.Open }).ToListAsync(ct))
            .Concat(await Db.Payment.AsNoTracking().Where(p => p.Unallocated > 0m && p.ContactAppId != null).Select(p => new { p.ContactAppId, p.Currency, Amount = p.Unallocated }).ToListAsync(ct))
            .GroupBy(c => (c.ContactAppId, c.Currency)).ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));
        return [.. overdue.GroupBy(LetterKey.Of)
            .Select(g => Draft(day, [.. g], credits.GetValueOrDefault((g.Key.Contact, g.Key.Currency)), levels, blocks, null))
            .OfType<LetterDraft>()];
    }

    /// <summary>The letter over the overdue items of one contact; null when none of them is due for one.</summary>
    /// <param name="day">The day of the run.</param>
    /// <param name="overdue">Every overdue item of the contact in one currency.</param>
    /// <param name="credit">What the company owes the contact in that currency.</param>
    /// <param name="levels">The levels, the first one first.</param>
    /// <param name="blocks">The blocks that hold, by item.</param>
    /// <param name="chosen">The items a person confirmed; null for all.</param>
    private LetterDraft? Draft(
        DateOnly day, List<OpenItem> overdue, decimal credit, List<DunningLevel> levels, Dictionary<long, DunningBlockDto> blocks, HashSet<Guid>? chosen)
    {
        // the credit goes to the oldest ones whether they are chosen, blocked or due for a letter: the amounts do not depend on what is ticked
        overdue = [.. overdue.OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.Id)];
        var asked = DunningRules.Deduct([.. overdue.Select(i => i.Open)], credit);
        var steps = levels.Select(l => new DunningStep(l.Level, l.DaysAfter, l.Fee, l.ChargeInterest, l.PaymentDays)).ToList();
        var due = new List<(OpenItem Item, DunningStep Step, decimal Asked)>();
        for (var i = 0; i < overdue.Count; i++)
        {
            var item = overdue[i];
            if (!blocks.ContainsKey(item.Id) && DunningRules.IsWorth(asked[i], _scope.MinimumOpen) && chosen?.Contains(item.AppId) != false
                && DunningRules.Next(day, item.DueDate, item.DunningLevel, item.LastDunningDate, steps) is { } step)
            {
                due.Add((item, step, asked[i]));
            }
        }

        if (due.Count == 0)
        {
            return null;
        }

        // the letter is of the highest level its invoices get: its name, its fee and its days. Interest is charged per invoice, by the level it gets itself
        var level = levels.First(l => l.Level == due.Max(d => d.Step.Level));
        return new LetterDraft(level, day.AddDays(level.PaymentDays),
        [
            .. due.Select(d => new LetterDraftItem(
                d.Item,
                levels.First(l => l.Level == d.Step.Level),
                d.Asked,
                d.Step.ChargeInterest ? DunningRules.Interest(d.Asked, _scope.InterestPercent, day.DayNumber - d.Item.DueDate!.Value.DayNumber) : 0m)),
        ]);
    }

    // ------------------------------------------------------------------------------------------------------------- the run

    /// <summary>
    /// Writes the letters a person confirmed: one per contact and currency over the chosen invoices, as they are at this moment. What is no longer due (paid, blocked or dunned since the
    /// proposal) is left out and named in the answer, so a run confirmed twice writes nothing the second time. Each letter goes out before the next one is written, and one that fails is
    /// named while the others go on.
    /// </summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c>, <c>required</c> (nothing chosen), <c>invalid</c> (too many), <c>outdated</c> (the proposal is of another day), <c>item_not_found</c>.</exception>
    public async Task<DunningRunDto> RunAsync(DunningSelection selection, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        _scope.Demand(PaymentsModule.Dunning, PaymentsModule.Read, PaymentScope.ReadInvoices);
        if (selection.SendMail)
        {
            // as for one letter: the mail goes to an address of a contact
            _scope.Demand(PaymentScope.ReadContacts);
        }

        var today = await _scope.TodayAsync(ct);
        if (selection.AsOf is { } day && day != today)
        {
            throw new BizException("outdated", "payments.Error.ProposalOutdated");
        }

        var chosen = (selection.ItemIds ?? []).ToHashSet();
        if (chosen.Count is 0 or > MaxItems)
        {
            throw chosen.Count == 0
                ? new BizException("required", "payments.Error.NothingChosen") { Field = nameof(DunningSelection.ItemIds) }
                : new BizException("invalid", "payments.Error.TooManyChosen", MaxItems) { Field = nameof(DunningSelection.ItemIds) };
        }

        Db.ChangeTracker.Clear();
        var items = await Db.OpenItem.AsNoTracking().Where(i => chosen.Contains(i.AppId)).OrderBy(i => i.Id).ToListAsync(ct);
        if (items.Count != chosen.Count)
        {
            throw new BizException("item_not_found", "payments.Error.ItemNotFound");
        }

        // confirmed is confirmed: from here on the run goes to its end, also when the person leaves the page
        var written = new List<Guid>();
        var dunned = new HashSet<Guid>();
        var failed = new List<OpenItem>();
        var notSent = 0;
        foreach (var group in items.GroupBy(LetterKey.Of))
        {
            try
            {
                if (await WriteAsync(today, group.Key, chosen, CancellationToken.None) is { } notice)
                {
                    written.Add(notice.Id);
                    dunned.UnionWith(notice.Items);
                    notSent += await _letters.DeliverAsync(notice.Id, selection.SendMail) ? 0 : 1;
                }
            }
            catch (Exception ex)
            {
                // nothing of this letter is stored; the ones before it are out, and the ones after it get their turn
                _logger.LogError(ex, "A dunning letter over {Count} invoices could not be written", group.Count());
                failed.AddRange(group);
            }
        }

        Db.ChangeTracker.Clear();
        var rows = await Db.DunningNotice.AsNoTracking().Where(n => written.Contains(n.AppId)).OrderBy(n => n.Id).ToListAsync(CancellationToken.None);
        var left = items.Where(i => !dunned.Contains(i.AppId) && !failed.Contains(i)).ToList();
        var ids = left.Select(i => i.Id).ToList();
        var again = await Db.OpenItem.AsNoTracking().Where(i => ids.Contains(i.Id) && i.LastDunningDate == today).Select(i => i.Id).ToListAsync(CancellationToken.None);
        return new DunningRunDto([.. rows.Select(ToDto)], Numbers(left), selection.SendMail ? notSent : 0)
        {
            AlreadyDunned = Numbers(left.Where(i => again.Contains(i.Id))),
            Failed = Numbers(failed),
        };

        static IReadOnlyList<string> Numbers(IEnumerable<OpenItem> some) => [.. some.Select(i => i.DocumentNumber ?? string.Empty)];
    }

    /// <summary>Writes one letter in a transaction of its own; null when nothing chosen is due any more.</summary>
    private async Task<(Guid Id, List<Guid> Items)?> WriteAsync(DateOnly day, LetterKey key, HashSet<Guid> chosen, CancellationToken ct)
    {
        var recipient = await _letters.RecipientAsync(key.Contact, key.Document, ct);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);

        // first the names of the blocks, then the payments, then the items, each in the order of their keys: a block set, a payment and another run at the same moment come before
        // or after this letter
        var rows = Of(key);
        var ids = await rows.Where(i => i.Open > 0m && i.DueDate < day).OrderBy(i => i.Id).Select(i => i.Id).ToListAsync(ct);
        if (key.Contact is { } contact)
        {
            await _ledger.HoldNameAsync("block:contact:" + contact.ToString("N"), ct);
        }

        foreach (var id in ids)
        {
            await _ledger.HoldNameAsync("block:item:" + id, ct);
        }

        var rests = key.Contact is null ? null : Db.Payment.AsNoTracking().Where(p => p.ContactAppId == key.Contact && p.Currency == key.Currency && p.Unallocated > 0m);
        if (rests is not null)
        {
            await _ledger.HoldPaymentsAsync(await rests.OrderBy(p => p.Id).Select(p => p.Id).ToListAsync(ct), ct);
        }

        var invoices = await rows.Where(i => i.Open != 0m).Select(i => i.CounterOfAppId ?? i.DocumentAppId).Distinct().ToListAsync(ct);
        var families = await _ledger.HoldAsync(invoices, ct);
        var overdue = families.Select(f => f.Invoice).Where(i => i.Open > 0m && i.DueDate < day && ids.Contains(i.Id)).ToList();
        var credit = key.Contact is null ? 0m : -families.SelectMany(f => f.Items).Where(i => i.Open < 0m && i.Currency == key.Currency).Sum(i => i.Open) + await rests!.SumAsync(p => p.Unallocated, ct);
        var levels = await Db.DunningLevel.AsNoTracking().OrderBy(l => l.Level).ToListAsync(ct);
        if (Draft(day, overdue, credit, levels, await _scope.BlocksAsync(overdue, day, ct), chosen) is not { } draft)
        {
            return null;
        }

        var number = await _scope.Service<INumbers>().NextAsync(Db, PaymentsModule.NoticeRange, day, ct);
        var first = draft.Items[0].Item;
        var notice = new DunningNotice
        {
            AppId = Guid.CreateVersion7(),
            Number = number,
            ContactAppId = key.Contact,
            ContactNumber = recipient.Number ?? first.ContactNumber,
            ContactName = recipient.Name ?? first.ContactName,
            NoticeDate = day,
            Level = draft.Level.Level,
            LevelName = draft.Level.Name,
            Currency = key.Currency,
            Open = draft.Open,
            Credit = draft.Credit,
            Fee = draft.Level.Fee,
            Interest = draft.Interest,
            Total = draft.Total,
            PayUntil = draft.PayUntil,
            MailTemplate = draft.IsMixed ? DunningDefaults.MixedTemplate : draft.Level.MailTemplate,
            Letter = DunningLetters.Write(draft, number, day, recipient),
        };
        foreach (var item in draft.Items)
        {
            notice.Items.Add(new DunningNoticeItem { AppId = Guid.CreateVersion7(), DunningNotice = notice, OpenItem = item.Item, Level = item.Level.Level, LevelName = item.Level.Name, Open = item.Asked, Interest = item.Interest });
            item.Item.DunningLevel = item.Level.Level;
            item.Item.LastDunningDate = day;
        }

        Db.Add(notice);
        _ledger.Close([.. families.Where(f => draft.Items.Any(i => i.Item.Id == f.Invoice.Id))]);
        Db.Publish(PaymentsEvents.DunningSent, 1, new DunningEvent(
            notice.AppId, number, key.Contact, day, notice.Level, notice.LevelName, notice.Currency, notice.Open, notice.Fee, notice.Interest, notice.Total, notice.PayUntil,
            [.. draft.Items.Select(i => i.Item.DocumentAppId)]));
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (notice.AppId, [.. draft.Items.Select(i => i.Item.AppId)]);
    }

    private IQueryable<OpenItem> Of(LetterKey key) => key.Contact is { } contact
        ? Db.OpenItem.AsNoTracking().Where(i => i.ContactAppId == contact && i.Currency == key.Currency)
        : Db.OpenItem.AsNoTracking().Where(i => i.DocumentAppId == key.Document);

    // ------------------------------------------------------------------------------------------------------------- the letters

    /// <summary>What the list of letters offers.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public ListDefinitionDto ListDefinition((Guid Id, string Name)? contact = null)
    {
        Demand();
        return DunningNoticeList.Definition(_scope.Actor.Language, contact);
    }

    /// <summary>A page of the letters, the newest first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<PageResult<DunningNoticeDto>> NoticesAsync(ListRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Demand();
        if (_scope.Actor.CompanyId is null)
        {
            return new PageResult<DunningNoticeDto>([], 0, 0, 1, DunningNoticeList.PageSize);
        }

        var spec = DunningNoticeList.Spec(_scope.SeesContacts, request.Filters.GetValueOrDefault(DunningNoticeList.ContactFilter));
        var page = await ListRunner.RunAsync(Db.DunningNotice.AsNoTracking(), request, spec, n => n, ct);
        return new PageResult<DunningNoticeDto>([.. page.Items.Select(ToDto)], page.Total, page.Matching, page.Page, page.PageSize);
    }

    /// <summary>The letters whose number (and, with the right for it, whose contact) has <paramref name="text"/> in it, the newest first (the search).</summary>
    internal async Task<IReadOnlyList<DunningNoticeDto>> SearchAsync(string text, int max, CancellationToken ct)
    {
        Demand();
        return [.. (await DunningNoticeList.Spec(_scope.SeesContacts, null).Search!(Db.DunningNotice.AsNoTracking(), text).OrderByDescending(n => n.Id).Take(max).ToListAsync(ct)).Select(ToDto)];
    }

    /// <summary>A letter as the list shows it; null when there is none.</summary>
    internal async Task<DunningNoticeDto?> FindAsync(Guid id, CancellationToken ct)
    {
        Demand();
        return await Db.DunningNotice.AsNoTracking().FirstOrDefaultAsync(n => n.AppId == id, ct) is { } notice ? ToDto(notice) : null;
    }

    /// <summary>A letter with its invoices and where its mail stands; null when there is none.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<DunningNoticeDetailDto?> NoticeAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        if (await Db.DunningNotice.AsNoTracking().Include(n => n.Items).ThenInclude(i => i.OpenItem).FirstOrDefaultAsync(n => n.AppId == id, ct) is not { } notice)
        {
            return null;
        }

        var mail = await _letters.MailAsync(notice, ct);
        var detail = new DunningNoticeDetailDto
        {
            Id = notice.AppId,
            Number = notice.Number,
            LevelName = notice.LevelName,
            Currency = notice.Currency,
            Credit = notice.Credit,
            Items =
            [
                .. notice.Items.OrderBy(i => i.Id).Select(i => new DunningCandidateItemDto(
                    i.OpenItem.AppId, i.OpenItem.DocumentAppId, i.OpenItem.DocumentNumber, i.OpenItem.DocumentDate, i.OpenItem.DueDate ?? i.OpenItem.DocumentDate, i.Level, i.LevelName, i.Open, i.Interest)),
            ],
            Email = _scope.SeesContacts ? mail.Address : null,
            MailError = _scope.SeesContacts ? mail.Error : null,
            Changed = DunningLetters.IsChanged(notice),
            CanSend = mail.CanSend && _scope.SeesContacts && _scope.Actor.Has(PaymentsModule.Dunning),
            HasPdf = notice.FileAppId is not null,
        };
        return Fill(detail, notice);
    }

    /// <summary>The PDF of a letter, always the same bytes; made now when it could not be stored with the letter.</summary>
    /// <returns>The PDF with its name; null when there is no such letter.</returns>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<Contracts.Documents.DocumentFile?> NoticePdfAsync(Guid id, CancellationToken ct = default)
    {
        Demand();
        _scope.Actor.Demand(PaymentScope.ReadContacts);
        return await _letters.PdfAsync(id, ct);
    }

    /// <summary>Sends a letter by mail with the template of its level, or once more after it failed. One that waits, went out or may have gone out is never sent again.</summary>
    /// <exception cref="BizException">
    /// <c>forbidden</c>, <c>not_found</c>, <c>nothing_open</c> (everything it asks for is settled), <c>notice_changed</c> (less is open than it asks for), <c>mail_waiting</c>, <c>mail_sent</c>, <c>mail_unclear</c>, <c>mail_not_configured</c>; at the
    /// address <c>required</c>, <c>mail_bad_address</c>.
    /// </exception>
    public async Task<DunningNoticeDetailDto> SendAsync(Guid id, DunningMailInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        _scope.Demand(PaymentsModule.Dunning, PaymentsModule.Read, PaymentScope.ReadInvoices, PaymentScope.ReadContacts);
        await _letters.SendAsync(id, input.To, ct);
        return (await NoticeAsync(id, ct))!;
    }

    private void Demand()
    {
        _scope.Actor.Demand(PaymentsModule.Read);
        _scope.Actor.Demand(PaymentScope.ReadInvoices);
    }

    private DunningNoticeDto ToDto(DunningNotice notice) =>
        Fill(new DunningNoticeDto { Id = notice.AppId, Number = notice.Number, LevelName = notice.LevelName, Currency = notice.Currency }, notice);

    private T Fill<T>(T dto, DunningNotice notice)
        where T : DunningNoticeDto => (T)((DunningNoticeDto)dto with
        {
            Revision = notice.Revision,
            ContactAppId = notice.ContactAppId,
            ContactName = _scope.SeesContacts ? notice.ContactName : null,
            Date = notice.NoticeDate,
            Level = notice.Level,
            Open = notice.Open,
            Fee = notice.Fee,
            Interest = notice.Interest,
            Total = notice.Total,
            PayUntil = notice.PayUntil,
            Mail = notice.MailState,
            MailTo = _scope.SeesContacts ? notice.MailTo : null,
        });
}

/// <summary>What one letter is over: a contact and a currency; an invoice without a contact is a letter of its own.</summary>
/// <param name="Contact">The contact; null for none.</param>
/// <param name="Currency">The currency.</param>
/// <param name="Document">The invoice, when there is no contact.</param>
internal sealed record LetterKey(Guid? Contact, string Currency, Guid? Document)
{
    public static LetterKey Of(OpenItem item) => new(item.ContactAppId, item.Currency, item.ContactAppId is null ? item.DocumentAppId : null);
}

/// <summary>An invoice in a letter that is worked out, not written yet.</summary>
/// <param name="Item">The item.</param>
/// <param name="Level">The level it gets.</param>
/// <param name="Asked">What is asked for of it, after the credit.</param>
/// <param name="Interest">The interest on that.</param>
internal sealed record LetterDraftItem(OpenItem Item, DunningLevel Level, decimal Asked, decimal Interest);

/// <summary>A letter that is worked out, not written yet.</summary>
/// <param name="Level">Its level.</param>
/// <param name="PayUntil">The day until which it is to be paid.</param>
/// <param name="Items">Its invoices, the oldest due first.</param>
internal sealed record LetterDraft(DunningLevel Level, DateOnly PayUntil, List<LetterDraftItem> Items)
{
    /// <summary>Whether its invoices get different levels: then its texts claim of none that it was dunned before.</summary>
    public bool IsMixed => Items.Any(i => i.Level.Level != Level.Level);

    /// <summary>What it asks for of the invoices.</summary>
    public decimal Open => Items.Sum(i => i.Asked);

    /// <summary>What the company owes the contact and was taken off these invoices.</summary>
    public decimal Credit => Items.Sum(i => i.Item.Open - i.Asked);

    public decimal Interest => Items.Sum(i => i.Interest);

    /// <summary>Everything it asks for.</summary>
    public decimal Total => Open + Level.Fee + Interest;

    public DunningCandidateDto ToDto(DateOnly day, bool names) => new()
    {
        ContactAppId = Items[0].Item.ContactAppId,
        ContactNumber = names ? Items[0].Item.ContactNumber : null,
        ContactName = names ? Items[^1].Item.ContactName : null,
        Currency = Items[0].Item.Currency,
        Level = Level.Level,
        LevelName = Level.Name,
        Open = Open,
        Credit = Credit,
        Fee = Level.Fee,
        Interest = Interest,
        Total = Total,
        PayUntil = PayUntil,
        Items =
        [
            .. Items.Select(i => new DunningCandidateItemDto(
                i.Item.AppId, i.Item.DocumentAppId, i.Item.DocumentNumber, i.Item.DocumentDate, i.Item.DueDate ?? day, i.Level.Level, i.Level.Name, i.Asked, i.Interest)),
        ],
    };
}
