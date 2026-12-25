using MatBill.Domain.Billing;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Dispatch;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatBiz.Subscriptions.Data;
using MatBiz.Subscriptions.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Subscriptions.Business;

/// <summary>
/// Makes the invoices of the subscriptions (E-04). The invoice, its number, the row of the run and the step to the next date are one transaction on the held row of
/// the subscription, so there is one invoice per date whatever runs at once, stops in between or starts again. A failure is written down, told, and tried again
/// after a growing time, five times; then a person looks at it. The mail of an issued invoice is noted with it and handed to the mail service afterwards.
/// </summary>
public sealed partial class SubscriptionRunner
{
    /// <summary>How often a date (or a mail) is tried by itself.</summary>
    public const int MaxAttempts = 5;

    /// <summary>The most dates a subscription makes up for in one pass; the next pass goes on.</summary>
    public const int MaxPerPass = 60;

    /// <summary>The most runs a page shows.</summary>
    public const int MaxRuns = 100;

    /// <summary>The time after the first failure; it doubles with every other one.</summary>
    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(15);

    /// <summary>What has nothing more to do: the mail service has it, it went out, or nobody knows and a person decides.</summary>
    private static readonly string[] HandedCodes = ["mail_waiting", "mail_sent", "mail_unclear"];

    private readonly SubscriptionScope _scope;
    private readonly ILogger<SubscriptionRunner> _logger;

    internal SubscriptionRunner(SubscriptionScope scope, ILogger<SubscriptionRunner> logger)
    {
        _scope = scope;
        _logger = logger;
    }

    private SubscriptionsDbContext Db => _scope.Db;

    // ------------------------------------------------------------------------------------------------------------- the pass of the scheduler

    /// <summary>
    /// Every active subscription whose date has come makes its invoices, one per date, but none for a date before the module came on; then the mails that wait go to the
    /// mail service, and what is behind its end is over. Returns how many invoices were made.
    /// </summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<int> RunDueAsync(CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Run);
        await CatchUpNothingAsync(ct);
        var made = 0;
        foreach (var id in await DueAsync(null, ct))
        {
            // one that missed dates (the server was off) makes up for them, each with its own date
            try
            {
                for (var pass = 0; pass < MaxPerPass; pass++)
                {
                    if ((await DueAsync(id, ct)).Count == 0 || await StepAsync(id, null, manual: false, ct) is not { Error: null } step)
                    {
                        break;
                    }

                    made += step.Existing ? 0 : 1;
                }
            }
            catch (BizException)
            {
                // somebody paused, ended or ran it in this moment: there is nothing to do here any more
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // not even the failure could be written down; the others still get their invoices, and the next pass tries this one again
                LogPassFailed(_logger, ex, id);
            }
        }

        await SendWaitingAsync(ct);
        await CloseAsync(ct);
        return made;
    }

    private async Task<List<Guid>> DueAsync(Guid? only, CancellationToken ct)
    {
        var (today, now) = (await _scope.TodayAsync(ct), _scope.Now);

        // a time to wait that is longer than any there is comes from a clock that went back
        var longest = now + FirstWait * Math.Pow(2, MaxAttempts);
        return await Db.Subscription.AsNoTracking()
            .Where(s => s.Status == SubscriptionStatus.Active && s.NextRunDate != null && s.NextRunDate <= today && s.FailedAttempts < MaxAttempts
                && (s.RetryAfterDate == null || s.RetryAfterDate <= now || s.RetryAfterDate > longest) && (only == null || s.AppId == only))
            .OrderBy(s => s.NextRunDate).ThenBy(s => s.Id).Select(s => s.AppId).ToListAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- one date

    /// <summary>
    /// Makes the invoice of the next date now, also before its day ("Jetzt ausführen") and after a failure ("Erneut ausführen").
    /// </summary>
    /// <param name="appId">The subscription.</param>
    /// <param name="manual">Whether a person asks; a failure of a person's run is written down, but does not use up the tries of the scheduler.</param>
    /// <param name="date">The date the person saw: when it has its invoice already, that one is the answer.</param>
    /// <param name="ct">Stops the run; nothing is there then.</param>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>, <c>subscription_not_active</c>, <c>subscription_no_dates</c>, <c>subscription_moved</c> (another date is next).</exception>
    public async Task<RunResultDto> RunAsync(Guid appId, bool manual = true, DateOnly? date = null, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Run, SubscriptionScope.WriteInvoices);
        var result = await StepAsync(appId, date, manual, ct);
        if (result is { Error: null, Existing: false })
        {
            await SendWaitingAsync(ct, appId);
        }

        return _scope.Actor.Has(SubscriptionScope.ReadInvoices) ? result : result with { DocumentNumber = null };
    }

    private async Task<RunResultDto> StepAsync(Guid appId, DateOnly? wanted, bool manual, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        var seen = await Db.Subscription.AsNoTracking().FirstOrDefaultAsync(s => s.AppId == appId, ct) ?? throw SubscriptionScope.NotFound();
        if (wanted is { } asked && await ExistingAsync(Db, seen.Id, asked, ct) is { } there)
        {
            return there;
        }

        if (seen.Status != SubscriptionStatus.Active)
        {
            throw new BizException("subscription_not_active", "subscriptions.Error.NotActive");
        }

        var date = seen.NextRunDate ?? throw new BizException("subscription_no_dates", "subscriptions.Error.NoDates");
        if (wanted is { } other && other != date)
        {
            throw Moved();
        }

        try
        {
            return await _scope.Documents.TogetherAsync((work, token) => MakeAsync(seen, date, manual, work, token), ct);
        }
        catch (Exception ex) when (IsFailure(ex, manual, ct))
        {
            return await FailAsync(seen, date, manual, ex, ct);
        }
    }

    /// <summary>The invoice of <paramref name="date"/> with everything that belongs to it, in the transaction of the document core.</summary>
    private async Task<RunResultDto> MakeAsync(Subscription seen, DateOnly date, bool manual, DocumentWorkContext work, CancellationToken ct)
    {
        await using var db = await _scope.Services.JoinAsync<SubscriptionsDbContext>(work.Connection, work.Transaction, ct);
        var held = await db.Subscription.FirstOrDefaultAsync(s => s.Id == seen.Id, ct);

        // whoever comes second waits here, and then sees what the first one did
        if (held is null || !await db.LockAsync(held, ct))
        {
            throw SubscriptionScope.NotFound();
        }

        if (await ExistingAsync(db, held.Id, date, ct) is { } there)
        {
            if (held.NextRunDate == date)
            {
                // whatever set it back: this date has its invoice, on to the next one
                held.NextRunDate = SubscriptionScope.NextFrom(held, date.AddDays(1));
                SubscriptionService.Forget(held);
                await db.SaveChangesAsync(ct);
            }

            return there;
        }

        // a date of the time the module was off is not made up for, also when it came on in this very moment
        if (held.Status != SubscriptionStatus.Active || held.NextRunDate != date || (!manual && date < await _scope.FirstDayAsync(ct)))
        {
            throw Moved();
        }

        await db.SubscriptionLine.Where(l => l.SubscriptionId == held.Id).OrderBy(l => l.Position).LoadAsync(ct);
        if (held.Lines.All(l => l.Kind != DocumentLineKind.Item))
        {
            throw new BizException("no_lines", "subscriptions.Error.NoLines");
        }

        SubscriptionScope.DemandUnlocked(await _scope.Contacts.FindAsync(held.ContactAppId, ct));

        // the period ends with the contract; whether a shortened one costs the full price is not decided here, so a person looks at it before it is issued
        var period = SubscriptionScope.PeriodOf(held, date);
        var (issues, sends) = (held.AutoIssue && !period.Shortened, held.AutoSend && !period.Shortened);
        var language = await _scope.CompanyLanguageAsync(ct);
        var note = period.Shortened ? Text.In(language, "subscriptions.Run.Shortened", SubscriptionScope.Day(period.To, language)) : null;
        var input = await _scope.InvoiceAsync(held, date, ct);
        if (sends && string.IsNullOrWhiteSpace(input.Contact?.InvoiceEmail) && string.IsNullOrWhiteSpace(input.Contact?.Email))
        {
            throw new BizException("no_email", "subscriptions.Error.NoEmail");
        }

        // the lines of the template have ids of their own, those of the invoice are new
        input = input with { Lines = [.. input.Lines.Select(l => l with { Id = null })] };
        var documents = _scope.Documents;
        var invoice = await documents.CreateAsync(InvoicingDocuments.Invoice, input, ct);
        if (issues)
        {
            invoice = await documents.TransitionAsync(invoice.Id, InvoiceActions.Issue, invoice.Revision, ct: ct);
        }

        var run = new SubscriptionRun
        {
            AppId = Guid.CreateVersion7(),
            Subscription = held,
            ScheduledDate = date,
            RunDate = _scope.Now,
            Status = SubscriptionRunStatus.Created,
            DocumentAppId = invoice.Id,
            DocumentNumber = invoice.Number,
            Message = note,
            IsManual = manual,
            MailState = issues && sends ? SubscriptionMailState.Pending : SubscriptionMailState.None,
        };
        db.Add(run);
        SubscriptionService.Forget(held);
        held.CreatedCount++;
        held.LastRunDate = _scope.Now;
        (held.NetAmount, held.GrossAmount) = (invoice.Totals.Net, invoice.Totals.Gross);
        held.InvoicedTo = period.To;
        held.NextRunDate = SubscriptionScope.NextFrom(held, date.AddDays(1));
        if (held.Interval == RecurrenceInterval.Weekly)
        {
            // with an invoice of a week the day of the month moves on: a later monthly series comes on the day it begins
            held.AnchorDay = period.To.AddDays(1).Day;
        }

        db.Publish(SubscriptionsEvents.RunCreated, 1, new SubscriptionRunEvent
        {
            Id = run.AppId,
            SubscriptionId = held.AppId,
            Name = (invoice.Number ?? note) is { } more ? held.Name + ": " + more : held.Name,
            ScheduledDate = date,
            DocumentId = invoice.Id,
            DocumentNumber = invoice.Number,
        });
        await db.SaveChangesAsync(ct);
        return new RunResultDto(date, invoice.Id, invoice.Number, Note: note);
    }

    /// <summary>
    /// Writes down why <paramref name="date"/> has no invoice, tells it and says when it is tried again. Two that failed at once count once; one that failed because
    /// another one was faster has the invoice of that one as its answer.
    /// </summary>
    private async Task<RunResultDto> FailAsync(Subscription seen, DateOnly date, bool manual, Exception problem, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        var language = await _scope.CompanyLanguageAsync(ct);
        if (problem is not BizException)
        {
            LogFailed(_logger, problem, seen.AppId, date);
        }

        var message = Said(problem, language);
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var held = await Db.Subscription.FirstOrDefaultAsync(s => s.Id == seen.Id, ct);
        if (held is null || !await Db.LockAsync(held, ct))
        {
            throw SubscriptionScope.NotFound();
        }

        if (await ExistingAsync(Db, held.Id, date, ct) is { } there)
        {
            return there;
        }

        if (held.Status != SubscriptionStatus.Active || held.NextRunDate != date || (!manual && held.FailedAttempts != seen.FailedAttempts))
        {
            return new RunResultDto(date, null, null, message);
        }

        var now = _scope.Now;
        if (!manual)
        {
            held.FailedAttempts++;
            held.RetryAfterDate = held.FailedAttempts < MaxAttempts ? now + Wait(held.FailedAttempts) : null;
        }

        held.LastError = message;
        var run = new SubscriptionRun
        {
            AppId = Guid.CreateVersion7(), Subscription = held, ScheduledDate = date, RunDate = now, Status = SubscriptionRunStatus.Failed, Message = message, IsManual = manual,
        };
        Db.Add(run);
        Db.Publish(SubscriptionsEvents.RunFailed, 1, new SubscriptionRunEvent
        {
            Id = run.AppId,
            SubscriptionId = held.AppId,
            Name = held.Name + ": " + message,
            ScheduledDate = date,
            Error = message,
            Retries = held.FailedAttempts < MaxAttempts,
        });
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new RunResultDto(date, null, null, message);
    }

    /// <summary>The invoice <paramref name="date"/> has already; null for none.</summary>
    private async Task<RunResultDto?> ExistingAsync(SubscriptionsDbContext db, long subscription, DateOnly date, CancellationToken ct)
    {
        var run = await db.SubscriptionRun.AsNoTracking().FirstOrDefaultAsync(r => r.SubscriptionId == subscription && r.ScheduledDate == date && r.Status == SubscriptionRunStatus.Created, ct);
        if (run is null)
        {
            return null;
        }

        var number = run.DocumentNumber ?? (await IssuedMeanwhileAsync([run], ct)).GetValueOrDefault(run.DocumentAppId ?? Guid.Empty);
        return new RunResultDto(date, run.DocumentAppId, number, Existing: true, Note: number is null ? run.Message : null);
    }

    /// <summary>The numbers of the invoices of <paramref name="runs"/> that were drafts then and are issued now, for whoever may read invoices.</summary>
    private async Task<Dictionary<Guid, string>> IssuedMeanwhileAsync(IEnumerable<SubscriptionRun> runs, CancellationToken ct)
    {
        var drafts = runs.Where(r => r is { Status: SubscriptionRunStatus.Created, DocumentNumber: null, DocumentAppId: not null }).Select(r => r.DocumentAppId!.Value).ToList();
        return drafts.Count == 0 || !_scope.Actor.Has(SubscriptionScope.ReadInvoices)
            ? []
            : (await _scope.Documents.IssuedAsync(new IssuedDocumentQuery([InvoicingDocuments.Invoice], Ids: drafts), ct))
                .Where(d => d.Number is not null).ToDictionary(d => d.Id, d => d.Number!);
    }

    /// <summary>What is written down: everything but a stop, what moved meanwhile, and what the person may not do.</summary>
    private static bool IsFailure(Exception ex, bool manual, CancellationToken ct) => ex switch
    {
        OperationCanceledException when ct.IsCancellationRequested => false,
        BizException { Code: "subscription_moved" } => false,
        BizException { Code: BizActor.ForbiddenCode } => !manual,
        _ => true,
    };

    private static BizException Moved() => new("subscription_moved", "subscriptions.Error.Moved");

    private static TimeSpan Wait(int attempts) => FirstWait * Math.Pow(2, attempts - 1);

    private static string Said(Exception problem, string language)
    {
        var text = problem switch
        {
            DocumentProblemsException { Problems: { Count: > 0 } problems } => string.Join(" ", problems.Select(p => p.Text).Distinct(StringComparer.Ordinal)),
            BizException known => Text.In(language, known.TextKey, [.. known.Args]),
            _ => Text.In(language, "subscriptions.Error.Unexpected"),
        };
        return text.Length <= Subscription.MessageLength ? text : text[..Subscription.MessageLength];
    }

    // ------------------------------------------------------------------------------------------------------------- mails

    /// <summary>
    /// Hands the mails that wait to the mail service. That one never sends an invoice twice by itself: a pass that stopped right after it, or two at once, get its
    /// answer that the mail is there already.
    /// </summary>
    private async Task SendWaitingAsync(CancellationToken ct, Guid? only = null)
    {
        Db.ChangeTracker.Clear();
        var now = _scope.Now;
        var longest = now + FirstWait * Math.Pow(2, MaxAttempts);
        var waiting = await Db.SubscriptionRun.AsNoTracking()
            .Where(r => r.MailState == SubscriptionMailState.Pending && r.DocumentAppId != null && (r.MailAfterDate == null || r.MailAfterDate <= now || r.MailAfterDate > longest)
                && (only == null || r.Subscription!.AppId == only))
            .OrderBy(r => r.Id).Select(r => new { r.Id, DocumentAppId = r.DocumentAppId!.Value, r.MailAttempts }).ToListAsync(ct);
        foreach (var run in waiting)
        {
            string? problem = null;
            var state = SubscriptionMailState.Handed;
            try
            {
                if (await _scope.Documents.GetAsync(run.DocumentAppId, ct) is not { Phase: not DocumentPhase.Cancelled })
                {
                    // cancelled before its mail went out: nobody gets it
                    state = SubscriptionMailState.None;
                }
                else
                {
                    await _scope.Services.GetRequiredService<DocumentDispatchService>().SendAsync(run.DocumentAppId, new DispatchInput(), automatic: true, ct);
                }
            }
            catch (BizException ex) when (HandedCodes.Contains(ex.Code, StringComparer.Ordinal))
            {
                // nothing more to do
            }
            catch (BizException ex) when (ex.Code == BizActor.ForbiddenCode)
            {
                // the person of this run may not: the next pass of the scheduler does it
                continue;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (ex is not BizException)
                {
                    LogMailFailed(_logger, ex, run.DocumentAppId);
                }

                problem = Said(ex, await _scope.CompanyLanguageAsync(ct));
            }

            await NoteMailAsync(run.Id, run.MailAttempts, state, problem, ct);
        }
    }

    private async Task NoteMailAsync(long id, int attempts, SubscriptionMailState state, string? problem, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var run = await Db.SubscriptionRun.Include(r => r.Subscription).FirstOrDefaultAsync(r => r.Id == id, ct);
        if (run?.Subscription is null || !await Db.LockAsync(run, ct) || run.MailState != SubscriptionMailState.Pending || run.MailAttempts != attempts)
        {
            return;
        }

        if (problem is null)
        {
            (run.MailState, run.MailError, run.MailAfterDate) = (state, null, null);
        }
        else
        {
            run.MailAttempts++;
            run.MailError = problem;
            var again = run.MailAttempts < MaxAttempts;
            run.MailAfterDate = again ? _scope.Now + Wait(run.MailAttempts) : null;
            run.MailState = again ? SubscriptionMailState.Pending : SubscriptionMailState.Failed;
            if (!again)
            {
                Db.Publish(SubscriptionsEvents.RunFailed, 1, new SubscriptionRunEvent
                {
                    Id = run.AppId,
                    SubscriptionId = run.Subscription.AppId,
                    // who hears of it may not read invoices: which one it is stands behind the run
                    Name = run.Subscription.Name + ": " + Text.In(await _scope.CompanyLanguageAsync(ct), "subscriptions.Notice.MailFailed"),
                    ScheduledDate = run.ScheduledDate,
                    Error = problem,
                });
            }
        }

        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- ends and notices

    /// <summary>What is behind its last day is over; until then a contract without another invoice is still active.</summary>
    private async Task CloseAsync(CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        var today = await _scope.TodayAsync(ct);
        var over = await Db.Subscription.AsNoTracking()
            .Where(s => s.Status != SubscriptionStatus.Ended && s.EndDate != null && s.EndDate < today && s.NextRunDate == null).Select(s => s.Id).ToListAsync(ct);
        foreach (var id in over)
        {
            await HoldAsync(id, s => s.Status != SubscriptionStatus.Ended && s.EndDate < today && s.NextRunDate is null, s =>
            {
                SubscriptionService.End(s);
                Db.Publish(SubscriptionsEvents.Ended, 1, SubscriptionScope.EventOf(s));
            }, ct);
        }
    }

    /// <summary>Tells once per date that a subscription runs in a few days, and once per end that a contract ends. Returns how many were told.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<int> NotifyUpcomingAsync(CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Run);
        Db.ChangeTracker.Clear();
        var today = await _scope.TodayAsync(ct);
        var language = await _scope.CompanyLanguageAsync(ct);
        var told = 0;
        if (_scope.Settings.GetInt(SubscriptionsModule.NoticeDaysKey, 3) is var days and > 0)
        {
            var until = today.AddDays(days);
            var coming = await Db.Subscription.AsNoTracking()
                .Where(s => s.Status == SubscriptionStatus.Active && s.NextRunDate > today && s.NextRunDate <= until && (s.UpcomingToldFor == null || s.UpcomingToldFor != s.NextRunDate))
                .Select(s => s.Id).ToListAsync(ct);
            foreach (var id in coming)
            {
                told += await HoldAsync(id, s => s.Status == SubscriptionStatus.Active && s.NextRunDate > today && s.NextRunDate <= until && s.UpcomingToldFor != s.NextRunDate, s =>
                {
                    s.UpcomingToldFor = s.NextRunDate;
                    Db.Publish(SubscriptionsEvents.Upcoming, 1, Notice(s, s.NextRunDate!.Value, today, language));
                }, ct) ? 1 : 0;
            }
        }

        if (_scope.Settings.GetInt(SubscriptionsModule.ContractNoticeDaysKey, 30) is var before and > 0)
        {
            var until = today.AddDays(before);
            var ending = await Db.Subscription.AsNoTracking()
                .Where(s => s.Status == SubscriptionStatus.Active && s.EndDate >= today && s.EndDate <= until && (s.ExpiringToldFor == null || s.ExpiringToldFor != s.EndDate))
                .Select(s => s.Id).ToListAsync(ct);
            foreach (var id in ending)
            {
                told += await HoldAsync(id, s => s.Status == SubscriptionStatus.Active && s.EndDate >= today && s.EndDate <= until && s.ExpiringToldFor != s.EndDate, s =>
                {
                    s.ExpiringToldFor = s.EndDate;
                    Db.Publish(SubscriptionsEvents.Expiring, 1, Notice(s, s.EndDate!.Value, today, language));
                }, ct) ? 1 : 0;
            }
        }

        return told;
    }

    private static SubscriptionNoticeEvent Notice(Subscription subscription, DateOnly date, DateOnly today, string language)
    {
        var days = date.DayNumber - today.DayNumber;
        var when = days switch
        {
            0 => Text.In(language, "subscriptions.Notice.Today"),
            1 => Text.In(language, "subscriptions.Notice.Tomorrow"),
            _ => Text.In(language, "subscriptions.Notice.InDays", days),
        };
        return new SubscriptionNoticeEvent(subscription.AppId, subscription.Name + ": " + when + ", " + SubscriptionScope.Day(date, language), date, days);
    }

    /// <summary>Changes a subscription on its row alone while <paramref name="still"/> holds; says whether it did.</summary>
    private async Task<bool> HoldAsync(long id, Func<Subscription, bool> still, Action<Subscription> change, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var held = await Db.Subscription.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (held is null || !await Db.LockAsync(held, ct) || !still(held))
        {
            return false;
        }

        change(held);
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    // ------------------------------------------------------------------------------------------------------------- the module comes on, the runs

    /// <summary>
    /// What the module did not do while it was off is not made up for: every active subscription goes on with its first date since the module is on, and a mail that
    /// waited since before is left to a person. It holds from what is stored, so it runs when the module comes on and before every pass: a switch that stopped in
    /// between, or a pass that was faster, makes no invoice of that time.
    /// </summary>
    internal async Task CatchUpNothingAsync(CancellationToken ct)
    {
        if (await _scope.OnSinceAsync(ct) is not { } since || await _scope.FirstDayAsync(ct) is not { } first)
        {
            return;
        }

        Db.ChangeTracker.Clear();
        foreach (var id in await Db.Subscription.AsNoTracking().Where(s => s.Status == SubscriptionStatus.Active && s.NextRunDate < first).Select(s => s.Id).ToListAsync(ct))
        {
            await HoldAsync(id, s => s.Status == SubscriptionStatus.Active && s.NextRunDate < first, s =>
            {
                s.NextRunDate = SubscriptionScope.NextFrom(s, first);
                SubscriptionService.Forget(s);
            }, ct);
        }

        Db.ChangeTracker.Clear();
        foreach (var id in await Db.SubscriptionRun.AsNoTracking().Where(r => r.MailState == SubscriptionMailState.Pending && r.RunDate < since).Select(r => r.Id).ToListAsync(ct))
        {
            var problem = Text.In(await _scope.CompanyLanguageAsync(ct), "subscriptions.Error.MailWasOff");
            Db.ChangeTracker.Clear();
            await using var transaction = await Db.Database.BeginTransactionAsync(ct);
            var run = await Db.SubscriptionRun.Include(r => r.Subscription).FirstOrDefaultAsync(r => r.Id == id, ct);
            if (run is not null && await Db.LockAsync(run, ct) && run.MailState == SubscriptionMailState.Pending)
            {
                (run.MailState, run.MailError, run.MailAfterDate) = (SubscriptionMailState.Failed, problem, null);
                await Db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
        }
    }

    /// <summary>The drafts of a shortened last period nobody has issued yet: the name of the subscription and the invoice, the latest first.</summary>
    internal async Task<IReadOnlyList<(string Name, Guid DocumentId)>> ShortenedDraftsAsync(CancellationToken ct)
    {
        _scope.Demand(SubscriptionsModule.Read, SubscriptionScope.ReadInvoices);
        var runs = await Db.SubscriptionRun.AsNoTracking().Include(r => r.Subscription)
            .Where(r => r.Status == SubscriptionRunStatus.Created && r.Message != null && r.DocumentAppId != null).OrderByDescending(r => r.Id).Take(MaxRuns).ToListAsync(ct);
        var issued = await IssuedMeanwhileAsync(runs, ct);
        var drafts = new List<(string, Guid)>();
        foreach (var run in runs.Where(r => !issued.ContainsKey(r.DocumentAppId!.Value)))
        {
            if (await _scope.Documents.GetAsync(run.DocumentAppId!.Value, ct) is { IssuedAt: null, Phase: DocumentPhase.Draft })
            {
                drafts.Add((run.Subscription!.Name, run.DocumentAppId!.Value));
            }
        }

        return drafts;
    }

    /// <summary>The runs of a subscription, the last one first.</summary>
    /// <exception cref="BizException"><c>forbidden</c>, <c>not_found</c>.</exception>
    public async Task<IReadOnlyList<SubscriptionRunDto>> RunsAsync(Guid appId, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        var subscription = await Db.Subscription.AsNoTracking().Where(s => s.AppId == appId).Select(s => (long?)s.Id).FirstOrDefaultAsync(ct) ?? throw SubscriptionScope.NotFound();
        var numbers = _scope.Actor.Has(SubscriptionScope.ReadInvoices);
        List<SubscriptionRun> runs = await Db.SubscriptionRun.AsNoTracking().Where(r => r.SubscriptionId == subscription).OrderByDescending(r => r.RunDate).ThenByDescending(r => r.Id).Take(MaxRuns).ToListAsync(ct);
        var issued = await IssuedMeanwhileAsync(runs, ct);
        string? NumberOf(SubscriptionRun run) => run.DocumentNumber ?? issued.GetValueOrDefault(run.DocumentAppId ?? Guid.Empty);
        return
        [
            .. runs.Select(r => new SubscriptionRunDto
            {
                Id = r.AppId,
                ScheduledDate = r.ScheduledDate,
                RunDate = r.RunDate,
                Status = r.Status,
                DocumentId = r.DocumentAppId,
                DocumentNumber = numbers ? NumberOf(r) : null,

                // once the draft is issued there is nothing more to do with it
                Message = r.Status == SubscriptionRunStatus.Created && NumberOf(r) is not null ? null : r.Message,
                IsManual = r.IsManual,
                Mail = r.MailState,
                MailError = r.MailError,
            }),
        ];
    }

    /// <summary>The subscription of a run; null when there is none in the company.</summary>
    /// <exception cref="BizException"><c>forbidden</c>.</exception>
    public async Task<(Guid SubscriptionId, string Name, DateOnly Date)?> OfRunAsync(Guid run, CancellationToken ct = default)
    {
        _scope.Demand(SubscriptionsModule.Read);
        var found = await Db.SubscriptionRun.AsNoTracking().Where(r => r.AppId == run).Select(r => new { r.Subscription!.AppId, r.Subscription.Name, r.ScheduledDate }).FirstOrDefaultAsync(ct);
        return found is null ? null : (found.AppId, found.Name, found.ScheduledDate);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Subscription {Subscription} made no invoice for {Date}")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid subscription, DateOnly date);

    [LoggerMessage(Level = LogLevel.Error, Message = "The run of the subscription {Subscription} ended with an error")]
    private static partial void LogPassFailed(ILogger logger, Exception exception, Guid subscription);

    [LoggerMessage(Level = LogLevel.Error, Message = "The mail of the invoice {Document} could not be handed over")]
    private static partial void LogMailFailed(ILogger logger, Exception exception, Guid document);
}
