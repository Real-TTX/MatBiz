using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Contracts.Rights;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The mail service of the kernel (K-20) every module uses: a mail is queued (<see cref="QueueAsync"/>), sent by <see cref="MailSender"/> over
/// the way that is set up (MatSMTP, the own server, MatCloud), tried again after a failure and logged with its outcome. A mail belongs to
/// the actor's company; <see cref="QueueAsync"/> saves in the kernel's own context, never in the transaction of the calling module.
/// </summary>
public interface IMail
{
    /// <summary>
    /// Whether mail can go out in the actor's company, over which way and from which address. The way through MatCloud asks there whether it sends mail,
    /// at most every five minutes (C-05).
    /// </summary>
    Task<MailStatusDto> StatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Builds the mail (sender name and address for answers from the company, its blind copy and signature) and queues it; with a
    /// <see cref="MailRequest.DedupKey"/> that is already there the first mail comes back and nothing is queued.
    /// </summary>
    /// <exception cref="BizException">
    /// <c>no_company</c>, <c>mail_not_configured</c>, <c>mail_no_recipient</c>, <c>mail_bad_address</c>, <c>mail_too_large</c> (more than 50
    /// recipients, 20 attachments or 20 MB); at the subject <c>required</c>, <c>too_long</c>.
    /// </exception>
    Task<MailDeliveryDto> QueueAsync(MailRequest request, CancellationToken ct = default);

    /// <summary>Sends a test mail to <paramref name="to"/> at once over the current way and logs it; the reason in words when it failed, else null.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <see cref="KernelRights.MailManage"/>), <c>mail_bad_address</c>.</exception>
    Task<string?> SendTestAsync(string to, CancellationToken ct = default);

    /// <summary>Sends a failed mail again, at once (one attempt by hand). When the way takes no mail for a while it waits (<see cref="MailDeliveryState.Pending"/>).</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <see cref="KernelRights.MailManage"/>), <c>not_found</c>, <c>invalid</c> (not failed, or its content is gone).</exception>
    Task<MailDeliveryDto> RetryAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>The log of the company, newest first.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <see cref="KernelRights.MailRead"/>).</exception>
    Task<PageResult<MailDeliveryDto>> ListAsync(MailLogQuery query, CancellationToken ct = default);

    /// <summary>One mail of the log; null when there is none with this id in the company.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <see cref="KernelRights.MailRead"/>).</exception>
    Task<MailDeliveryDto?> GetAsync(Guid deliveryId, CancellationToken ct = default);

    /// <summary>The mails of one record, newest first.</summary>
    /// <exception cref="BizException"><c>no_company</c>, <c>forbidden</c> (needs <see cref="KernelRights.MailRead"/>).</exception>
    Task<IReadOnlyList<MailDeliveryDto>> ForRecordAsync(RecordRef record, CancellationToken ct = default);
}

/// <summary><see cref="IMail"/> over <c>kernel.MailDelivery</c> and <c>kernel.MailContent</c>; the sending itself for <see cref="MailSender"/>.</summary>
public sealed class MailService : IMail
{
    /// <summary>The key of the kernel's template of the test mail.</summary>
    public const string TestTemplate = "kernel.test";

    /// <summary>How often a mail is tried automatically before it stays <see cref="MailDeliveryState.Failed"/>.</summary>
    public const int MaxAttempts = 3;

    /// <summary>The pauses after the first and the second failed attempt (port of MatBill: 10 minutes, an hour); the third failure gives up.</summary>
    public static readonly IReadOnlyList<TimeSpan> Backoff = [TimeSpan.FromMinutes(10), TimeSpan.FromHours(1)];

    /// <summary>How long the content of a failed mail is kept after its last attempt.</summary>
    public static readonly TimeSpan ContentKept = TimeSpan.FromDays(30);

    /// <summary>
    /// How long an attempt whose outcome was not saved counts as running (C-05); afterwards the process ended in the middle and nobody knows whether the
    /// mail went out. Longer than any way takes for one mail.
    /// </summary>
    public static readonly TimeSpan Unsettled = TimeSpan.FromMinutes(15);

    /// <summary>The sender address when the way names none (MatCloud puts its own).</summary>
    public const string FallbackFrom = "matbiz@localhost";

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly IKernelSettings _settings;
    private readonly IMailTemplates _templates;
    private readonly PlatformSmtp _platform;
    private readonly IReadOnlyList<IMailTransport> _transports;
    private readonly IReadOnlyList<IMailCheck> _checks;
    private readonly ILogger<MailService> _logger;

    // the context is internal, so the constructor is too: the kernel registers a factory
    internal MailService(
        IBizHost host, KernelDbContext db, IKernelSettings settings, IMailTemplates templates, PlatformSmtp platform, IEnumerable<IMailTransport> transports, IEnumerable<IMailCheck> checks,
        ILogger<MailService> logger)
    {
        _host = host;
        _db = db;
        _settings = settings;
        _templates = templates;
        _platform = platform;
        _transports = [.. transports];
        _checks = [.. checks];
        _logger = logger;
    }

    /// <summary>The way mails go now in the actor's company (<see cref="MailWays.WayOf"/> over the registered transports).</summary>
    public MailWay Way => MailWays.WayOf(
        MailSettings.RouteOf(_settings.Get(MailSettings.Route)),
        _platform.IsSet && Available(MailWay.MatSmtp),
        Available(MailWay.Smtp),
        Available(MailWay.MatCloud));

    public async Task<MailStatusDto> StatusAsync(CancellationToken ct = default)
    {
        await PrepareAsync(ct);
        return Known();
    }

    /// <summary>The same as <see cref="StatusAsync"/> from what is known, without asking anybody (C-05: the page of MatCloud).</summary>
    public MailStatusDto Known()
    {
        var way = Way;
        var transport = Transport(way);
        return new MailStatusDto(transport is not null, transport is null ? MailWay.None : way, transport?.FromAddress, _platform.IsSet)
        {
            MessageKey = (transport ?? Wanted())?.MessageKey,
            PausedUntil = transport?.PausedUntil,
            OwnServerFirst = transport is not null && way == MailWay.Smtp && Available(MailWay.MatCloud),
        };
    }

    /// <summary>The server the mails go to now (<see cref="IMailTransport.Server"/>); null when there is none a check could try (C-10).</summary>
    internal string? Server => Transport(Way)?.Server;

    /// <summary>Connects to <see cref="Server"/> and signs in without sending (C-10): the text key of what went wrong, null for nothing.</summary>
    internal async Task<string?> CheckAsync(CancellationToken ct)
    {
        if (Transport(Way) is not { Server: not null } transport)
        {
            return null;
        }

        try
        {
            await transport.CheckAsync(ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // only the kind: what the server said may name the user
            _logger.LogWarning("The check of the mail server failed ({Way}: {Reason}).", transport.Way, ex.GetType().Name);
            return MailErrors.KeyOf(ex);
        }
    }

    public async Task<MailDeliveryDto> QueueAsync(MailRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var companyId = _host.Actor.CompanyId ?? throw NoCompany();
        if (request.DedupKey is { Length: > 0 } key && await FindByKeyAsync(key, ct) is { } existing)
        {
            return existing;
        }

        var (row, content) = await BuildAsync(companyId, request, ct);
        if (Transport(Way) is null)
        {
            // what MatCloud said last may be old by now
            await PrepareAsync(ct);
            if (Transport(Way) is null)
            {
                throw new BizException("mail_not_configured", Wanted()?.MessageKey ?? "mail.Error.NotConfigured");
            }
        }

        _db.Add(row);
        _db.Add(content);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (row.DedupKey is { } dedup)
        {
            // the same key at the same time: the other one won
            _db.ChangeTracker.Clear();
            return await FindByKeyAsync(dedup, ct) ?? throw new InvalidOperationException("A mail with this key vanished.");
        }

        return await ToDtoAsync(row, ct);
    }

    public async Task<string?> SendTestAsync(string to, CancellationToken ct = default)
    {
        var companyId = Require(KernelRights.MailManage);
        var language = _host.Actor.Language;
        var company = await CompanyAsync(companyId, ct);
        var text = await _templates.RenderAsync(TestTemplate, language, new Dictionary<string, string> { ["Company"] = company.Name }, ct);
        var (row, content) = await BuildAsync(companyId, new MailRequest(to, null, text.Subject, text.Body, TemplateKey: TestTemplate, Language: language), ct);
        row.Way = Way;

        // it is being sent from the start: the background never picks it up
        row.LastAttemptAt = _host.Clock.GetUtcNow().UtcDateTime;
        _db.Add(row);
        _db.Add(content);
        await _db.SaveChangesAsync(ct);

        // to the end, also when the person leaves the page: every way has its own time limit
        await PrepareAsync(CancellationToken.None);
        return await SendAsync(row, content, Attempt.Test, language, [], CancellationToken.None);
    }

    public async Task<MailDeliveryDto> RetryAsync(Guid deliveryId, CancellationToken ct = default)
    {
        Require(KernelRights.MailManage);
        var row = await _db.Set<MailDelivery>().FirstOrDefaultAsync(d => d.AppId == deliveryId, ct)
                  ?? throw new BizException("not_found", "mail.Error.NotFound");
        var content = await _db.Set<MailContent>().FirstOrDefaultAsync(c => c.MailDeliveryId == row.Id, ct);
        if (row.State != MailDeliveryState.Failed || content is null)
        {
            throw new BizException("invalid", "mail.Error.CannotRetry");
        }

        await PrepareAsync(ct);
        await SendAsync(row, content, Attempt.ByHand, null, [], ct);
        return await ToDtoAsync(row, CancellationToken.None);
    }

    public async Task<PageResult<MailDeliveryDto>> ListAsync(MailLogQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        Require(KernelRights.MailRead);
        var page = new PageQuery(query.Page, query.PageSize).Normalized();
        var all = _db.Set<MailDelivery>().AsNoTracking();
        var rows = all;
        if (query.State is { } state)
        {
            rows = rows.Where(d => d.State == state);
        }

        if (query.Search?.Trim() is { Length: > 0 } search)
        {
            var lower = search.ToLowerInvariant();
            rows = rows.Where(d => d.To.ToLower().Contains(lower) || d.Subject.ToLower().Contains(lower));
        }

        var total = await all.CountAsync(ct);
        var matching = await rows.CountAsync(ct);
        var items = await ProjectAsync(rows.OrderByDescending(d => d.Id).Skip(page.Skip).Take(page.PageSize), ct);
        return new PageResult<MailDeliveryDto>(items, total, matching, page.Page, page.PageSize);
    }

    public async Task<MailDeliveryDto?> GetAsync(Guid deliveryId, CancellationToken ct = default)
    {
        Require(KernelRights.MailRead);
        return (await ProjectAsync(_db.Set<MailDelivery>().AsNoTracking().Where(d => d.AppId == deliveryId), ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<MailDeliveryDto>> ForRecordAsync(RecordRef record, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        Require(KernelRights.MailRead);
        return await ProjectAsync(
            _db.Set<MailDelivery>().AsNoTracking().Where(d => d.RecordType == record.Type && d.RecordId == record.Id).OrderByDescending(d => d.Id).Take(200),
            ct);
    }

    /// <summary>
    /// Sends up to <paramref name="limit"/> due mails of the actor's company (the background service runs it as the system of each company) and
    /// removes the content of failed mails whose last attempt is older than 30 days; returns how many were tried. Once a way takes no more mail
    /// (<see cref="MailDeferredException"/>), the others of this run wait with it.
    /// </summary>
    internal async Task<int> SendDueAsync(int limit, CancellationToken ct)
    {
        var now = _host.Clock.GetUtcNow().UtcDateTime;
        var stale = now - ContentKept;
        await _db.Set<MailContent>()
            .Where(c => _db.Set<MailDelivery>().Any(d => d.Id == c.MailDeliveryId && d.State == MailDeliveryState.Failed && d.LastAttemptAt != null && d.LastAttemptAt < stale))
            .ExecuteDeleteAsync(ct);

        await SettleAsync(now, ct);

        // without a next attempt but with a last one it is being sent right now
        var due = await _db.Set<MailDelivery>()
            .Where(d => d.State == MailDeliveryState.Pending && ((d.NextAttemptAt == null && d.LastAttemptAt == null) || d.NextAttemptAt <= now))
            .OrderBy(d => d.Id)
            .Take(limit)
            .ToListAsync(ct);
        var closed = new Dictionary<MailWay, MailDeferredException>();
        foreach (var row in due)
        {
            var content = await _db.Set<MailContent>().FirstOrDefaultAsync(c => c.MailDeliveryId == row.Id, ct);
            await PrepareAsync(ct);
            try
            {
                await SendAsync(row, content, Attempt.Queued, null, closed, ct);
            }
            catch (BizConflictException)
            {
                // somebody else has this mail in hand: it is theirs
                _db.Entry(row).State = EntityState.Detached;
                _logger.LogInformation("Mail {Delivery} was changed meanwhile and is left alone", row.AppId);
            }
        }

        return due.Count;
    }

    /// <summary>
    /// Attempts that never ended because the process did (C-05). The mail may have gone out, so it is never sent again by itself: it fails, says so, and
    /// a person decides.
    /// </summary>
    private async Task SettleAsync(DateTime now, CancellationToken ct)
    {
        var before = now - Unsettled;
        var rows = await _db.Set<MailDelivery>()
            .Where(d => d.State == MailDeliveryState.Pending && d.NextAttemptAt == null && d.LastAttemptAt != null && d.LastAttemptAt < before)
            .ToListAsync(ct);
        foreach (var row in rows)
        {
            var language = (await CompanyAsync(row.CompanyId, ct)).Language;
            Fail(row, Text.In(language, row.Way == MailWay.MatCloud ? "connections.MatCloud.Mail.Unknown" : "mail.Error.Unsettled"), unclear: true);
        }

        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Whether <paramref name="address"/> is one mailbox (<c>name@domain</c>).</summary>
    public static bool IsAddress(string? address) =>
        !string.IsNullOrWhiteSpace(address)
        && MailboxAddress.TryParse(address.Trim(), out var mailbox)
        && mailbox.Address.Contains('@', StringComparison.Ordinal)
        && !mailbox.Address.StartsWith('@')
        && !mailbox.Address.EndsWith('@');

    /// <summary>Who wants a mail sent.</summary>
    private enum Attempt
    {
        /// <summary>The background: a failure is tried again.</summary>
        Queued,

        /// <summary>A person, once more: a failure stays one, a way that is closed for a while makes the mail wait.</summary>
        ByHand,

        /// <summary>The test mail: it goes now or not at all.</summary>
        Test,
    }

    /// <summary>
    /// One attempt of <paramref name="row"/> (the reason in <paramref name="language"/>, null: the company's), saved with its outcome: sent (null comes back),
    /// or the reason in words with the next attempt, or failed for good. A way that takes no mail for a while (<paramref name="closed"/> remembers it for the
    /// run) is no attempt: the mail waits as it was.
    /// </summary>
    /// <exception cref="BizConflictException">Somebody else is sending this mail; nothing went out here.</exception>
    private async Task<string?> SendAsync(MailDelivery row, MailContent? content, Attempt attempt, string? language, Dictionary<MailWay, MailDeferredException> closed, CancellationToken ct)
    {
        var now = _host.Clock.GetUtcNow();
        var before = (row.State, row.Attempts, row.LastAttemptAt, row.NextAttemptAt);
        var way = Way;
        var transport = Transport(way);
        language ??= (await CompanyAsync(row.CompanyId, ct)).Language;
        if (content is null)
        {
            return await SaveAsync(row, Text.In(language, "mail.Error.ContentGone"), attempt, final: true, now);
        }

        if (Expires(content) is { } expires && expires <= now)
        {
            return await SaveAsync(row, Text.In(language, "mail.Error.Expired"), attempt, final: true, now);
        }

        if (await RefusalAsync(row, ct) is { } refusal)
        {
            return await SaveAsync(row, Text.In(language, refusal), attempt, final: true, now);
        }

        if (transport is null)
        {
            var wanted = Wanted();
            var why = Text.In(language, wanted?.MessageKey ?? "mail.Error.NotConfigured");
            return attempt == Attempt.Queued && wanted?.OpensAgainAt is { } opens
                ? await WaitAsync(row, opens, why)
                : await SaveAsync(row, why, attempt, final: false, now);
        }

        row.Way = way;
        if (attempt == Attempt.Queued && Pause(transport, closed, language) is { } pause)
        {
            return await WaitAsync(row, pause.Until, pause.Why);
        }

        row.Attempts++;
        row.LastAttemptAt = now.UtcDateTime;
        if (transport.MayArriveUnheard)
        {
            // noted before it begins; the revision of the row lets only one attempt through
            row.State = MailDeliveryState.Pending;
            row.NextAttemptAt = null;
            await _db.SaveChangesAsync(ct);
        }

        try
        {
            var message = await MimeMessage.LoadAsync(new MemoryStream(content.Mime), ct);
            if (message.From.Mailboxes.FirstOrDefault() is { } from && transport.FromAddress is { Length: > 0 } address && from.Address != address)
            {
                // the way decides the address (MatSMTP may name its own), the name stays the company's
                message.From.Clear();
                message.From.Add(new MailboxAddress(from.Name, address));
            }

            await transport.SendAsync(message, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // the application is stopping, or the person left: nothing went out, the mail is as it was
            (row.State, row.Attempts, row.LastAttemptAt, row.NextAttemptAt) = before;
            await _db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (MailDeferredException ex)
        {
            closed[way] = ex;
            var why = MailErrors.Describe(ex, language);
            _logger.LogInformation("{Way} takes no mail until {Until}: {Delivery} waits", way, ex.Until, row.AppId);
            (row.State, row.Attempts, row.LastAttemptAt, row.NextAttemptAt) = before;
            return attempt == Attempt.Test ? await SaveAsync(row, why, attempt, final: true, now) : await WaitAsync(row, ex.Until, why);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Mail {Delivery} could not be sent over {Way}", row.AppId, way);
            return await SaveAsync(row, MailErrors.Describe(ex, language), attempt, final: ex is MailTransportException { IsFinal: true }, now, counted: true, unclear: ex is MailTransportException { MayHaveArrived: true });
        }

        row.State = MailDeliveryState.Sent;
        row.SentAt = now.UtcDateTime;
        row.NextAttemptAt = null;
        row.Error = null;
        _db.Remove(content);
        Publish(MailEvents.Sent, row, null);

        // it is gone: nobody who leaves the page may keep that from being saved
        await _db.SaveChangesAsync(CancellationToken.None);
        return null;
    }

    /// <summary>Why the record of the mail does not let it go out any more (<see cref="IMailCheck"/>); null when it does.</summary>
    private async Task<string?> RefusalAsync(MailDelivery row, CancellationToken ct)
    {
        if (row is not { RecordType: { } type, RecordId: { } record })
        {
            return null;
        }

        foreach (var check in _checks.Where(c => c.RecordType == type))
        {
            if (await check.RefuseAsync(row.AppId, record, ct) is { } refusal)
            {
                return refusal;
            }
        }

        return null;
    }

    /// <summary>Until when a mail makes sense (<see cref="MailRequest.ValidUntil"/>), from its head: a link that expired on the way helps nobody.</summary>
    private static DateTimeOffset? Expires(MailContent content)
    {
        try
        {
            return DateUtils.TryParse(HeaderList.Load(new MemoryStream(content.Mime))[HeaderId.Expires] ?? string.Empty, out var at) ? at : null;
        }
        catch (FormatException)
        {
            // no mail at all: sending it says so
            return null;
        }
    }

    /// <summary>Why <paramref name="transport"/> takes no mail at the moment, and until when; null when it does.</summary>
    private static (DateTimeOffset Until, string Why)? Pause(IMailTransport transport, Dictionary<MailWay, MailDeferredException> closed, string language)
    {
        if (closed.TryGetValue(transport.Way, out var said))
        {
            return (said.Until, MailErrors.Describe(said, language));
        }

        return transport.PausedUntil is { } until ? (until, Text.In(language, transport.MessageKey ?? "mail.Error.Paused")) : null;
    }

    /// <summary>The mail waits: no attempt was made, so none is counted.</summary>
    private async Task<string> WaitAsync(MailDelivery row, DateTimeOffset until, string why)
    {
        row.State = MailDeliveryState.Pending;
        row.NextAttemptAt = until.UtcDateTime;
        row.Error = Cut(why);
        await _db.SaveChangesAsync(CancellationToken.None);
        return row.Error;
    }

    /// <summary>The attempt failed: the next one after a pause, or failed for good.</summary>
    private async Task<string> SaveAsync(MailDelivery row, string why, Attempt attempt, bool final, DateTimeOffset now, bool counted = false, bool unclear = false)
    {
        if (!counted)
        {
            row.Attempts++;
            row.LastAttemptAt = now.UtcDateTime;
        }

        if (final || attempt != Attempt.Queued || row.Attempts >= MaxAttempts)
        {
            Fail(row, why, unclear);
        }
        else
        {
            row.State = MailDeliveryState.Pending;
            row.NextAttemptAt = now.UtcDateTime + Backoff[Math.Min(row.Attempts - 1, Backoff.Count - 1)];
            row.Error = Cut(why);
        }

        await _db.SaveChangesAsync(CancellationToken.None);
        return row.Error!;
    }

    private void Fail(MailDelivery row, string why, bool unclear = false)
    {
        row.State = MailDeliveryState.Failed;
        row.NextAttemptAt = null;
        row.Error = Cut(why);
        Publish(MailEvents.Failed, row, row.Error, unclear);
    }

    private void Publish(string name, MailDelivery row, string? error, bool unclear = false)
    {
        // the events of the sending carry the correlation of the call that queued the mail (work in the background keeps its cause)
        using var cause = row.CorrelationId is { } correlation ? _host.RunAs(_host.Actor with { CorrelationId = correlation }) : null;
        var record = row.RecordType is { } type && row.RecordId is { } id ? new RecordRef(type, id) : null;
        _db.Publish(name, MailEvents.Version, new MailEvent(row.AppId, row.TemplateKey, record, [.. MailLimits.Split(row.To).Concat(MailLimits.Split(row.Cc))], row.Attempts, error) { Unclear = unclear });
    }

    private static string Cut(string text) => text.Length > MailErrors.Length ? text[..MailErrors.Length] : text;

    /// <summary>The finished mail and its row, after checking recipients and limits.</summary>
    private async Task<(MailDelivery Row, MailContent Content)> BuildAsync(long companyId, MailRequest request, CancellationToken ct)
    {
        var to = Addresses(request.To, "To");
        if (to.Count == 0)
        {
            throw new BizException("mail_no_recipient", "mail.Error.NoRecipient") { Field = "To" };
        }

        var cc = Addresses(request.Cc, "Cc");
        var bcc = Addresses(_settings.Get(MailSettings.Bcc), "Bcc");
        var subject = (request.Subject ?? string.Empty).Trim();
        if (subject.Length == 0)
        {
            throw new BizException("required", "mail.Error.SubjectRequired") { Field = "Subject" };
        }

        if (subject.Length > MailLimits.SubjectLength)
        {
            throw new BizException("too_long", "mail.Error.SubjectTooLong", MailLimits.SubjectLength) { Field = "Subject" };
        }

        var attachments = request.Attachments ?? [];
        var recipients = to.Count + cc.Count + bcc.Count;
        if (recipients > MailLimits.MaxRecipients)
        {
            throw new BizException("mail_too_large", "mail.Error.TooManyRecipients", MailLimits.MaxRecipients);
        }

        if (attachments.Count > MailLimits.MaxAttachments)
        {
            throw new BizException("mail_too_large", "mail.Error.TooManyAttachments", MailLimits.MaxAttachments);
        }

        var body = request.Body ?? string.Empty;
        var bytes = Encoding.UTF8.GetByteCount(subject) + Encoding.UTF8.GetByteCount(body) + attachments.Sum(a => (long)(a.Content?.Length ?? 0));
        if (!MailLimits.Fits(recipients, attachments.Count, bytes))
        {
            throw new BizException("mail_too_large", "mail.Error.TooLarge", MailLimits.MaxBytes / (1024 * 1024));
        }

        var company = await CompanyAsync(companyId, ct);
        var fromName = Clean(_settings.Get(MailSettings.FromName)) ?? company.Name;
        var replyTo = Clean(_settings.Get(MailSettings.ReplyTo)) ?? Clean(company.Email);
        var from = Transport(Way)?.FromAddress is { Length: > 0 } address && IsAddress(address) ? address : FallbackFrom;

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, from));
        if (replyTo is not null && IsAddress(replyTo))
        {
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        }

        message.To.AddRange(to);
        message.Cc.AddRange(cc);
        message.Bcc.AddRange(bcc);
        message.Subject = subject;
        message.Date = _host.Clock.GetUtcNow();
        if (request.ValidUntil is { } until)
        {
            message.Headers.Add(HeaderId.Expires, DateUtils.FormatDate(until));
        }

        if (BizLanguages.IsSupported(request.Language))
        {
            message.Headers.Add(HeaderId.ContentLanguage, request.Language!.ToLowerInvariant());
        }

        var signature = Clean(_settings.Get(MailSettings.Signature));
        var text = new TextPart("plain") { Text = signature is null ? body : body.TrimEnd() + "\n\n-- \n" + signature };
        if (attachments.Count == 0)
        {
            message.Body = text;
        }
        else
        {
            var mixed = new Multipart("mixed") { text };
            foreach (var attachment in attachments)
            {
                mixed.Add(new MimePart(ContentType.TryParse(attachment.ContentType ?? string.Empty, out var type) ? type : new ContentType("application", "octet-stream"))
                {
                    Content = new MimeContent(new MemoryStream(attachment.Content ?? [])),
                    ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
                    ContentTransferEncoding = ContentEncoding.Base64,
                    FileName = string.IsNullOrWhiteSpace(attachment.FileName) ? "attachment" : attachment.FileName.Trim(),
                });
            }

            message.Body = mixed;
        }

        using var buffer = new MemoryStream();
        await message.WriteToAsync(buffer, ct);
        var mime = buffer.ToArray();
        var dedup = request.DedupKey is { Length: > 0 } key ? key.Trim() : null;
        if (dedup is { Length: > MailDelivery.KeyLength })
        {
            throw new BizException("too_long", "mail.Error.KeyTooLong", MailDelivery.KeyLength) { Field = "DedupKey" };
        }

        var row = new MailDelivery
        {
            TemplateKey = Clean(request.TemplateKey) is { } template ? template[..Math.Min(template.Length, MailTemplate.KeyLength)] : null,
            RecordType = request.Record?.Type is { Length: > 0 and <= MailDelivery.RecordTypeLength } recordType ? recordType : null,
            RecordId = request.Record?.Id,
            To = string.Join(", ", to.Select(m => m.Address)),
            Cc = cc.Count == 0 ? null : string.Join(", ", cc.Select(m => m.Address)),
            Bcc = bcc.Count == 0 ? null : string.Join(", ", bcc.Select(m => m.Address)),
            Subject = subject,
            Way = Way,
            State = MailDeliveryState.Pending,
            DedupKey = dedup,
            CorrelationId = _host.Actor.CorrelationId is { Length: > 0 and <= 100 } correlation ? correlation : null,
            AttachmentNames = string.Join('\n', attachments.Select(a => string.IsNullOrWhiteSpace(a.FileName) ? "attachment" : a.FileName.Trim())),
            Size = mime.LongLength,
        };
        return (row, new MailContent { Delivery = row, Mime = mime });
    }

    /// <summary>The mailboxes of a field; <c>mail_bad_address</c> for one that is none.</summary>
    private static List<MailboxAddress> Addresses(string? field, string name)
    {
        var list = new List<MailboxAddress>();
        foreach (var address in MailLimits.Split(field))
        {
            if (!IsAddress(address))
            {
                throw new BizException("mail_bad_address", "mail.Error.BadAddressOf", address) { Field = name };
            }

            var mailbox = MailboxAddress.Parse(address);
            if (!list.Any(m => string.Equals(m.Address, mailbox.Address, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(mailbox);
            }
        }

        return list;
    }

    private bool Available(MailWay way) => _transports.Any(t => t.Way == way && t.IsAvailable);

    /// <summary>
    /// The way mails would go if MatCloud were open: the one that has to say why there is none, and the only one that is asked. An installation with a
    /// server of its own asks nobody.
    /// </summary>
    private IMailTransport? Wanted()
    {
        var way = MailWays.WayOf(MailSettings.RouteOf(_settings.Get(MailSettings.Route)), _platform.IsSet && Available(MailWay.MatSmtp), Available(MailWay.Smtp), cloudAvailable: true);
        return _transports.LastOrDefault(t => t.Way == way);
    }

    private Task PrepareAsync(CancellationToken ct) => Wanted()?.PrepareAsync(ct) ?? Task.CompletedTask;

    /// <summary>The transport of <paramref name="way"/> that is set up; a later registration wins.</summary>
    private IMailTransport? Transport(MailWay way) => way == MailWay.None ? null : _transports.LastOrDefault(t => t.Way == way && t.IsAvailable);

    private async Task<MailDeliveryDto?> FindByKeyAsync(string key, CancellationToken ct)
    {
        var trimmed = key.Trim();
        return (await ProjectAsync(_db.Set<MailDelivery>().AsNoTracking().Where(d => d.DedupKey == trimmed), ct)).FirstOrDefault();
    }

    private async Task<(string Name, string? Email, string Language)> CompanyAsync(long companyId, CancellationToken ct)
    {
        var company = await _db.Set<Company>().AsNoTracking().Where(c => c.Id == companyId).Select(c => new { c.Name, c.Email, c.Language }).FirstOrDefaultAsync(ct);
        return company is null ? (string.Empty, null, BizLanguages.Default) : (company.Name, company.Email, BizLanguages.Normalize(company.Language));
    }

    private async Task<MailDeliveryDto> ToDtoAsync(MailDelivery row, CancellationToken ct) =>
        (await ProjectAsync(_db.Set<MailDelivery>().AsNoTracking().Where(d => d.Id == row.Id), ct)).Single();

    private async Task<List<MailDeliveryDto>> ProjectAsync(IQueryable<MailDelivery> rows, CancellationToken ct)
    {
        var list = await rows
            .Select(d => new { Row = d, HasContent = _db.Set<MailContent>().Any(c => c.MailDeliveryId == d.Id) })
            .ToListAsync(ct);
        return [.. list.Select(x => ToDto(x.Row, x.HasContent))];
    }

    private static MailDeliveryDto ToDto(MailDelivery d, bool hasContent) => new(
        d.AppId,
        d.TemplateKey,
        d.RecordType is { } type && d.RecordId is { } id ? new RecordRef(type, id) : null,
        d.To,
        d.Cc,
        d.Bcc,
        d.Subject,
        d.Way,
        d.State,
        d.Attempts,
        Utc(d.NextAttemptAt),
        Utc(d.LastAttemptAt),
        Utc(d.SentAt),
        d.Error,
        [.. d.AttachmentNames.Split('\n', StringSplitOptions.RemoveEmptyEntries)],
        d.Size,
        d.State == MailDeliveryState.Failed && hasContent,
        Utc(d.CreateDate)!.Value);

    private static DateTimeOffset? Utc(DateTime? value) => value is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private long Require(string right)
    {
        var actor = _host.Actor;
        var company = actor.CompanyId ?? throw NoCompany();
        return actor.Has(right) ? company : throw new BizException("forbidden", "mail.Error.Forbidden");
    }

    private static BizException NoCompany() => new("no_company", "kernel.Error.NoCompany");
}
