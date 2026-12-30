using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Rendering;
using Microsoft.EntityFrameworkCore;

namespace MatBiz.Kernel.Documents.Dispatch;

/// <summary>
/// The sending of issued documents (V-11), one for every type that names a mail template: the mail with the stored files, a note that a document went out another
/// way, and what became of each. Public, so that a module can send by itself (E-04: <see cref="SendAsync"/> with <c>automatic</c>).
/// </summary>
/// <remarks>
/// A mail and its row are written in one transaction that holds the document, so two people or two clicks send one after the other, and the second one is refused.
/// Trying again after a failure is the mail service's (K-20); the row follows it (<see cref="SettleAsync"/>). The dates of the document say when a mail went out,
/// not when it was asked for.
/// </remarks>
public sealed class DocumentDispatchService
{
    /// <summary>The setting: whether a link goes with a mail when nobody says otherwise.</summary>
    public const string IncludeLinkSetting = "doc.mail.includeLink";

    /// <summary>The setting: who gets a copy of every mail with a document.</summary>
    public const string CopyToSetting = "doc.mail.copyTo";

    /// <summary>A note by hand that is the same as one of the last minutes is that one (two clicks).</summary>
    private static readonly TimeSpan SameNote = TimeSpan.FromMinutes(5);

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;
    private readonly DispatchDocuments _documents;
    private readonly DocumentShareService _shares;
    private readonly IMail _mail;
    private readonly IMailTemplates _templates;
    private readonly IKernelSettings _settings;
    private readonly ICompanyReader _companies;
    private readonly ICompanyClock _days;

    internal DocumentDispatchService(
        IBizHost host,
        KernelDbContext db,
        DispatchDocuments documents,
        DocumentShareService shares,
        IMail mail,
        IMailTemplates templates,
        IKernelSettings settings,
        ICompanyReader companies,
        ICompanyClock days)
    {
        _host = host;
        _db = db;
        _documents = documents;
        _shares = shares;
        _mail = mail;
        _templates = templates;
        _settings = settings;
        _companies = companies;
        _days = days;
    }

    private DateTime Now => _host.Clock.GetUtcNow().UtcDateTime;

    /// <summary>What a mail with the document would be now. Nothing is stored.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>, <c>not_sendable</c>, <c>document_not_issued</c>, <c>document_cancelled</c>.</exception>
    public async Task<DispatchProposalDto> ProposeAsync(Guid documentAppId, CancellationToken ct = default)
    {
        var (document, type) = await _documents.SendableAsync(documentAppId, ct);
        var mails = await MailsAsync(documentAppId, ct);
        var text = await TextAsync(document, type, ct);
        var last = Deciding(mails);
        return new DispatchProposalDto
        {
            DocumentId = document.Id,
            To = await _documents.RecipientAsync(document, type, ct),
            Cc = DispatchDocuments.Clean(_settings.Get(CopyToSetting)),
            Subject = text.Subject,
            Body = _shares.CanShare ? text.Body : DispatchText.WithoutLink(text.Body),
            Language = BizLanguages.Normalize(document.Language),
            Attachments = await _documents.AttachmentsAsync(document, ct),
            CanLink = _shares.CanShare,
            IncludeLink = _shares.CanShare && _settings.GetBool(IncludeLinkSetting),
            CanMail = (await _mail.StatusAsync(ct)).Available,
            RecipientFixed = await _documents.HidesPricesAsync(document.Id, type, ct),
            Attempt = Number(mails),
            Last = last,
            Failed = Latest(mails) is { State: DispatchState.Failed } failed && failed.Id != last?.Id ? failed : null,
        };
    }

    /// <summary>
    /// The one of <paramref name="dispatches"/> (newest first) that says how things stand: a mail that waits, else the newest that went out or may have, else the newest.
    /// An older mail can be sent once more from the mail log, so the newest alone does not tell.
    /// </summary>
    public static DispatchDto? Deciding(IReadOnlyList<DispatchDto> dispatches) =>
        dispatches.FirstOrDefault(d => d.State == DispatchState.Waiting)
        ?? dispatches.FirstOrDefault(d => d.State is DispatchState.Sent or DispatchState.Unclear)
        ?? dispatches.FirstOrDefault();

    /// <summary>What happened last with the document: a mail that waits, else the one of <paramref name="dispatches"/> (newest first) that went out, was noted or was tried last.</summary>
    public static DispatchDto? Latest(IReadOnlyList<DispatchDto> dispatches) =>
        dispatches.FirstOrDefault(d => d.State == DispatchState.Waiting) ?? dispatches.MaxBy(d => d.Sent ?? d.Created);

    /// <summary>
    /// Queues a mail with the files stored at the issue. What <paramref name="input"/> leaves out comes from the proposal. A mail that waits, went out or whose fate
    /// is unclear is never followed by another one unless a person saw it (<see cref="DispatchInput.Attempt"/>).
    /// </summary>
    /// <param name="documentAppId">The document.</param>
    /// <param name="input">The mail.</param>
    /// <param name="automatic">Whether MatBiz sends it by itself (E-04): the row says so, and it is only ever sent once.</param>
    /// <param name="ct">Stops the call before anything is queued.</param>
    /// <exception cref="BizException">
    /// As <see cref="ProposeAsync"/>; <c>mail_not_configured</c>, <c>mail_waiting</c>, <c>mail_sent</c>, <c>mail_unclear</c>, <c>mail_changed</c>, <c>public_url_missing</c>; at its field
    /// <c>required</c>, <c>mail_bad_address</c>, <c>recipient_fixed</c>, <c>too_long</c>, <c>nothing_to_send</c>; <c>mail_too_large</c>.
    /// </exception>
    public async Task<DispatchDto> SendAsync(Guid documentAppId, DispatchInput input, bool automatic = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (document, type) = await _documents.SendableAsync(documentAppId, ct);
        if (!(await _mail.StatusAsync(ct)).Available)
        {
            throw new BizException("mail_not_configured", "dispatch.Error.NoMail");
        }

        var (customer, copyTo) = (await _documents.RecipientAsync(document, type, ct), _settings.Get(CopyToSetting));
        var isFixed = await _documents.HidesPricesAsync(documentAppId, type, ct);
        if (isFixed)
        {
            // with any other address the person would send the prices to themselves
            RequireAmong(input.To, customer, nameof(DispatchInput.To));
            RequireAmong(input.Cc, copyTo, nameof(DispatchInput.Cc));
        }

        var to = Addresses(input.To ?? customer, nameof(DispatchInput.To))
                 ?? throw new BizException("required", isFixed ? "dispatch.Error.NoCustomerAddress" : "dispatch.Error.NoAddress") { Field = nameof(DispatchInput.To) };
        var cc = Addresses(input.Cc ?? copyTo, nameof(DispatchInput.Cc));
        var text = await TextAsync(document, type, ct);

        // only what is null comes from the template: an empty field is what the person wants, and no mail goes without a subject
        var subject = input.Subject is null
            ? text.Subject
            : DispatchDocuments.Clean(input.Subject) ?? throw new BizException("required", "dispatch.Error.NoSubject") { Field = nameof(DispatchInput.Subject) };
        if (subject.Length > MailLimits.SubjectLength)
        {
            throw new BizException("too_long", "dispatch.Error.TooLong", MailLimits.SubjectLength) { Field = nameof(DispatchInput.Subject) };
        }

        var body = (input.Body?.Trim() ?? text.Body).ReplaceLineEndings("\n");
        if (input.IncludeLink == true && !_shares.CanShare)
        {
            throw DocumentShareService.NoPublicUrl();
        }

        var link = _shares.CanShare && (input.IncludeLink ?? _settings.GetBool(IncludeLinkSetting));
        if (!input.AttachFiles && !link)
        {
            throw new BizException("nothing_to_send", "dispatch.Error.Nothing") { Field = nameof(DispatchInput.AttachFiles) };
        }

        var files = input.AttachFiles ? await _documents.FilesAsync(document, ct) : [];
        try
        {
            _db.ChangeTracker.Clear();
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            var held = await _documents.HoldAsync(documentAppId, ct) ?? throw DocumentService.NotFound();
            DispatchDocuments.RequireIssued(held.Phase, held.IssuedAt);
            var mails = await MailsAsync(documentAppId, ct);
            var attempt = Number(mails);
            RequireFree(mails, attempt, automatic ? null : input.Attempt);

            var share = link ? _shares.Add(document, new ShareInput(RecipientName: to.Length > DocumentShare.NameLength ? to[..DocumentShare.NameLength] : to)) : null;
            var delivery = await _mail.QueueAsync(
                new MailRequest(
                    to,
                    cc,
                    subject,
                    share is null ? DispatchText.WithoutLink(body) : DispatchText.WithLink(body, _shares.UrlOf(share)!, BizLanguages.Normalize(document.Language)),
                    [.. files.Select(f => new MailAttachment(f.FileName, f.ContentType, f.Content))],
                    type.MailTemplate,
                    new RecordRef(DocumentRecord.Type, documentAppId),
                    DocumentRecord.Type + ":" + documentAppId.ToString("N") + ":" + attempt.ToString(CultureInfo.InvariantCulture),
                    document.Language)
                {
                    ValidUntil = share is null ? null : new DateTimeOffset(share.ExpiresDate, TimeSpan.Zero),
                },
                ct);
            var row = new DocumentDispatch
            {
                AppId = Guid.CreateVersion7(),
                DocumentAppId = documentAppId,
                Channel = DispatchChannel.Mail,
                State = DispatchState.Waiting,
                To = delivery.To,
                Cc = delivery.Cc,
                Subject = delivery.Subject,
                Attachments = JsonSerializer.Serialize(files.Select(f => new DispatchAttachmentDto(f.FileName, f.ContentType, f.Content.LongLength, f.Sha256)), BizJson.Options),
                IsAutomatic = automatic,
                MailDeliveryAppId = delivery.Id,
                ShareAppId = share?.AppId,
            };
            _db.Add(row);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ToDto(row, null);
        }
        catch
        {
            // what was meant for this mail must not go into the next save of the request
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>Notes that the document went out another way: by post, in person, or with the mail program of the client.</summary>
    /// <exception cref="BizException">As <see cref="ProposeAsync"/>; at its field <c>invalid</c>, <c>too_long</c>.</exception>
    public async Task<DispatchDto> MarkSentAsync(Guid documentAppId, DispatchChannel channel, string? note = null, CancellationToken ct = default)
    {
        await _documents.SendableAsync(documentAppId, ct);
        if (channel == DispatchChannel.Mail || !Enum.IsDefined(channel))
        {
            throw new BizException("invalid", "dispatch.Error.Channel") { Field = nameof(MarkSentInput.Channel) };
        }

        note = DispatchDocuments.Clean(note);
        if (note is { Length: > DocumentDispatch.NoteLength })
        {
            throw new BizException("too_long", "dispatch.Error.TooLong", DocumentDispatch.NoteLength) { Field = nameof(MarkSentInput.Note) };
        }

        var today = await _days.TodayAsync(ct);
        _db.ChangeTracker.Clear();
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        var document = await _documents.HoldAsync(documentAppId, ct) ?? throw DocumentService.NotFound();
        DispatchDocuments.RequireIssued(document.Phase, document.IssuedAt);
        var since = Now - SameNote;
        if (await _db.Set<DocumentDispatch>().AsNoTracking().Where(d => d.DocumentAppId == documentAppId).OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct) is { } last
            && last.Channel == channel && last.Note == note && last.SentAt > since)
        {
            return ToDto(last, null);
        }

        var row = new DocumentDispatch
        {
            AppId = Guid.CreateVersion7(),
            DocumentAppId = documentAppId,
            Channel = channel,
            State = DispatchState.Sent,
            Note = note,
            SentAt = Now,
        };
        _db.Add(row);
        Went(document, row, today);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(row, null);
    }

    /// <summary>Every dispatch of the document, newest first.</summary>
    /// <exception cref="BizException"><c>not_found</c>, <c>module_off</c>, <c>forbidden</c>.</exception>
    public async Task<IReadOnlyList<DispatchDto>> ListAsync(Guid documentAppId, CancellationToken ct = default)
    {
        await _documents.TypeAsync(documentAppId, write: false, ct);
        return await RowsAsync(documentAppId, ct);
    }

    /// <summary>
    /// What became of a mail (<see cref="MailEvents"/>): its row says so, and when it went out the document gets its dates. The news of a mail that is told twice, and
    /// a failure after it went out, change nothing.
    /// </summary>
    /// <param name="mail">What the mail service tells.</param>
    /// <param name="sent">Whether it went out.</param>
    /// <param name="occurred">When that was (UTC); the news of it may come days later.</param>
    /// <param name="ct">Stops the call.</param>
    internal async Task SettleAsync(MailEvent mail, bool sent, DateTime occurred, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (mail.Record is not { Type: DocumentRecord.Type } record)
        {
            return;
        }

        var at = await _db.Set<MailDelivery>().AsNoTracking().Where(d => d.AppId == mail.Delivery).Select(d => d.SentAt).FirstOrDefaultAsync(ct) ?? occurred;
        var day = CompanyClock.DayOf(new DateTimeOffset(at, TimeSpan.Zero), (await _companies.CurrentAsync(ct)).TimeZone);
        _db.ChangeTracker.Clear();
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        // the one who sends holds the document until the row is there
        if (await _documents.HoldAsync(record.Id, ct) is not { } document
            || await _db.Set<DocumentDispatch>().FirstOrDefaultAsync(d => d.DocumentAppId == record.Id && d.MailDeliveryAppId == mail.Delivery, ct) is not { } row
            || row.State == DispatchState.Sent)
        {
            return;
        }

        // a later attempt that surely failed does not say that the first one never arrived
        row.State = sent ? DispatchState.Sent : mail.Unclear || row.State == DispatchState.Unclear ? DispatchState.Unclear : DispatchState.Failed;
        row.Attempts = mail.Attempt;
        row.Error = sent ? null : mail.Error;
        if (sent)
        {
            row.SentAt = at;
            Went(document, row, day);
        }

        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The document went out: its dates (they are not in its hash) and the event, in the save of the row.</summary>
    private void Went(Document document, DocumentDispatch row, DateOnly day)
    {
        document.SetSent(day);
        _db.Publish(DocumentEvents.Sent, DocumentEvents.Version, new DocumentSentEvent(document.AppId, document.TypeId, document.Number, row.Channel, row.IsAutomatic));
    }

    /// <summary>
    /// Whether another mail may follow <paramref name="mails"/>, all there are of the document. Nothing follows while one waits. When one went out or is unclear, only the
    /// mail of a person who saw it follows: <paramref name="seen"/> is the number of the mail that person was offered.
    /// </summary>
    private static void RequireFree(IReadOnlyList<DispatchDto> mails, int attempt, int? seen)
    {
        if (mails.Any(m => m.State == DispatchState.Waiting))
        {
            throw new BizException("mail_waiting", "dispatch.Error.Waiting");
        }

        if (seen is not null)
        {
            if (seen != attempt)
            {
                throw new BizException("mail_changed", "dispatch.Error.Meanwhile");
            }

            return;
        }

        if (mails.Any(m => m.State == DispatchState.Sent))
        {
            throw new BizException("mail_sent", "dispatch.Error.Sent");
        }

        if (mails.Any(m => m.State == DispatchState.Unclear))
        {
            throw new BizException("mail_unclear", "dispatch.Error.Unclear");
        }
    }

    /// <summary>
    /// The number a person is offered with the page (<see cref="DispatchProposalDto.Attempt"/>). It grows with every mail and also when one that failed or waited went out
    /// after all or may have: whoever saw the page before that has the wrong number.
    /// </summary>
    private static int Number(IReadOnlyList<DispatchDto> mails) => 1 + mails.Count + mails.Count(m => m.State is DispatchState.Sent or DispatchState.Unclear);

    private async Task<IReadOnlyList<DispatchDto>> MailsAsync(Guid documentAppId, CancellationToken ct) =>
        [.. (await RowsAsync(documentAppId, ct)).Where(d => d.Channel == DispatchChannel.Mail)];

    private async Task<IReadOnlyList<DispatchDto>> RowsAsync(Guid documentAppId, CancellationToken ct)
    {
        var rows = await _db.Set<DocumentDispatch>().AsNoTracking().Where(d => d.DocumentAppId == documentAppId).OrderByDescending(d => d.Id).ToListAsync(ct);
        var ids = rows.Select(r => r.MailDeliveryAppId).OfType<Guid>().ToList();
        var deliveries = ids.Count == 0
            ? []
            : await _db.Set<MailDelivery>().AsNoTracking().Where(d => ids.Contains(d.AppId)).ToDictionaryAsync(d => d.AppId, ct);
        return [.. rows.Select(r => ToDto(r, r.MailDeliveryAppId is { } id ? deliveries.GetValueOrDefault(id) : null))];
    }

    /// <summary>Subject and text of the template in the language of the document, <c>{Link}</c> still in it.</summary>
    private async Task<RenderedMail> TextAsync(DocumentDto document, DocumentTypeDefinition type, CancellationToken ct)
    {
        var language = BizLanguages.Normalize(document.Language);
        var format = DocFmt.For(language);
        string Day(DateOnly? date, bool has) => has && date is { } day ? format.Date(day) : DispatchText.Missing;
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Title"] = Text.In(language, type.TitleKeyOf(document.Kind)),
            ["Number"] = document.Number ?? DispatchText.Missing,
            ["Customer"] = DispatchDocuments.Clean(document.Contact?.Name) ?? DispatchText.Missing,
            ["Amount"] = DocumentShareService.AmountOf(document, type, format) ?? DispatchText.Missing,
            ["Date"] = format.Date(document.DocumentDate),
            ["DueDate"] = Day(document.DueDate, type.HasDueDate),
            ["ValidUntil"] = Day(document.ValidUntil, type.HasValidUntil),
            ["Company"] = document.Seller?.Name ?? (await _companies.CurrentAsync(ct)).Name,
            ["Link"] = DispatchText.Link,
        };
        var text = await _templates.RenderAsync(type.MailTemplate!, language, values, ct);

        // a link in a subject would stand in every log
        return new RenderedMail(DispatchText.Subject(text.Subject.Replace(DispatchText.Link, string.Empty, StringComparison.Ordinal)), DispatchText.Body(text.Body));
    }

    /// <summary>Refuses an address that is none of <paramref name="allowed"/>.</summary>
    private static void RequireAmong(string? given, string? allowed, string field)
    {
        var known = MailLimits.Split(allowed);
        if (MailLimits.Split(given).Any(a => !known.Contains(a, StringComparer.OrdinalIgnoreCase)))
        {
            throw new BizException("recipient_fixed", "dispatch.Error.RecipientFixed") { Field = field };
        }
    }

    /// <summary>The addresses of a field, every one checked; null for none.</summary>
    private static string? Addresses(string? text, string field)
    {
        var addresses = MailLimits.Split(text);
        if (addresses.FirstOrDefault(a => a.Length > 254 || !MailService.IsAddress(a)) is { } bad)
        {
            throw new BizException("mail_bad_address", "dispatch.Error.BadAddress", bad) { Field = field };
        }

        return addresses.Count == 0 ? null : string.Join(", ", addresses);
    }

    /// <summary>
    /// A row with what its mail says now. A mail somebody sends again from the mail log waits or went out although the row does not know it yet; one that failed waits
    /// here until the event says whether it may have arrived all the same.
    /// </summary>
    private static DispatchDto ToDto(DocumentDispatch row, MailDelivery? mail)
    {
        var state = (row.State, mail?.State) switch
        {
            (DispatchState.Sent, _) or (_, MailDeliveryState.Sent) => DispatchState.Sent,
            (_, MailDeliveryState.Pending) => DispatchState.Waiting,
            _ => row.State,
        };
        return new DispatchDto
        {
            Id = row.AppId,
            Channel = row.Channel,
            State = state,
            To = row.To,
            Cc = row.Cc,
            Subject = row.Subject,
            Note = row.Note,
            Attachments = JsonSerializer.Deserialize<List<DispatchAttachmentDto>>(row.Attachments, BizJson.Options) ?? [],
            Error = state == DispatchState.Sent ? null : mail?.Error ?? row.Error,
            Attempts = Math.Max(row.Attempts, mail?.Attempts ?? 0),
            IsAutomatic = row.IsAutomatic,
            MailId = row.MailDeliveryAppId,
            ShareId = row.ShareAppId,
            Created = row.CreateDate,
            Sent = row.SentAt ?? mail?.SentAt,
        };
    }
}
