using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Files;
using MatBiz.Contracts.Mail;
using MatBiz.Contracts.Payments;
using MatBiz.Contracts.Records;
using MatBiz.Domain.Payments;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatBiz.Payments.Data;
using MatBiz.Payments.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatBiz.Payments.Business;

/// <summary>Who a letter goes to.</summary>
/// <param name="Number">The number of the contact.</param>
/// <param name="Name">Its name.</param>
/// <param name="Address">The address in the window.</param>
/// <param name="Language">The language of the letter.</param>
/// <param name="Email">Where a mail goes to; null for none.</param>
/// <param name="IsOurs">Whether that language is the one of the company, in which it wrote the texts of its levels.</param>
internal sealed record LetterRecipient(string? Number, string? Name, DocumentAddressDto? Address, string Language, string? Email, bool IsOurs);

/// <summary>
/// The letters of the dunning on paper and by mail (V-10): what a letter says is fixed with its number, its PDF is stored once, and its mail goes out at most once. Checks no right: the service
/// before it does.
/// </summary>
/// <remarks>
/// The mail service queues in a transaction of its own, so a mail may be there while the letter does not know it (the process ended in between). The key of the mail is made from the letter and how
/// often a mail was asked for; the count is stored with the state. So the next click finds that mail by its key instead of sending another one.
/// </remarks>
internal sealed class DunningLetters(PaymentScope scope, ItemLedger ledger, ILogger<DunningLetters> logger)
{
    /// <summary>What the PDFs are for in the file service.</summary>
    public const string Purpose = "dunning";

    /// <summary>What a mail template of the dunning may use, with the values of the preview.</summary>
    public static IReadOnlyList<(string Name, string Example)> Placeholders { get; } =
    [
        ("Number", "MA-2026-0007"),
        ("Level", "Zahlungserinnerung"),
        ("Contact", "Hotel Seeblick GmbH"),
        ("Invoices", "RE-2026-0431"),
        ("Total", "3.867,50 \u20ac"),
        ("PayUntil", "31.10.2026"),
        ("Company", "Klangwerk HiFi GmbH"),
    ];

    private PaymentsDbContext Db => scope.Db;

    // ------------------------------------------------------------------------------------------------------------- what a letter says

    /// <summary>The contact as it is today, else (none, or it is gone) as the invoice <paramref name="document"/> names it.</summary>
    public async Task<LetterRecipient> RecipientAsync(Guid? contact, Guid? document, CancellationToken ct)
    {
        using var system = scope.Host.RunAs(BizActor.System(scope.RequireCompany()));
        var language = BizLanguages.Normalize((await scope.Service<ICompanyReader>().CurrentAsync(ct)).Language);
        if (contact is { } id && await scope.Service<IContactReader>().SnapshotAsync(id, null, ct) is { } known)
        {
            var a = known.Billing;
            var address = new DocumentAddressDto
            {
                Name = a.Name ?? known.Name,
                NameLine2 = a.Addition ?? (a.Name is null || a.Name == known.Name ? known.Addition : null),
                Street = a.Street,
                PostalCode = a.PostalCode,
                City = a.City,
                Country = a.Country,
            };
            var theirs = BizLanguages.Normalize(known.Language ?? language);
            return new LetterRecipient(known.Number, known.Name, address, theirs, Clean(known.InvoiceEmail) ?? Clean(known.Email), theirs == language);
        }

        document ??= await Db.OpenItem.AsNoTracking().Where(i => i.ContactAppId == contact && i.CounterOfAppId == null).OrderByDescending(i => i.Id).Select(i => (Guid?)i.DocumentAppId).FirstOrDefaultAsync(ct);
        var invoice = document is { } number ? await scope.Service<IDocuments>().GetAsync(number, ct) : null;
        var said = BizLanguages.Normalize(invoice?.Language ?? language);
        return new LetterRecipient(
            invoice?.Contact?.Number, invoice?.Contact?.Name, invoice?.BillingAddress, said, Clean(invoice?.Contact?.InvoiceEmail) ?? Clean(invoice?.Contact?.Email), said == language);
    }

    /// <summary>The letter as it is stored and drawn: every word and amount in the language of the contact.</summary>
    public static string Write(LetterDraft draft, string number, DateOnly day, LetterRecipient recipient)
    {
        var language = recipient.Language;
        string T(string key, params object[] args) => Text.In(language, "payments.Letter." + key, args);
        string Day(DateOnly? date) => LetterFormat.Day(date, language);
        string Money(decimal amount) => LetterFormat.Money(amount, draft.Items[0].Item.Currency, language);

        var interest = draft.Interest != 0m;
        var partly = draft.Items.Any(i => i.Item.Open != i.Item.Amount);
        var place = draft.IsMixed ? "Mixed" : Math.Clamp(draft.Level.Level, 1, DunningDefaults.Templates.Count).ToString(CultureInfo.InvariantCulture);
        List<LetterColumn> columns = [new(T("Invoice"), 1.5f), new(T("Date"), 1.2f), new(T("Due"), 1.2f)];
        List<LetterFact> facts = [new(T("Number"), number), new(T("Date"), Day(day))];
        if (recipient.Number is { } customer)
        {
            facts.Add(new LetterFact(T("Customer"), customer));
        }

        if (draft.IsMixed)
        {
            columns.Add(new LetterColumn(T("Level"), 2f));
        }

        // what was paid or credited of an invoice is seen beside what is left of it
        if (partly)
        {
            columns.Add(new LetterColumn(T("Amount"), 1.4f, Right: true));
        }

        columns.Add(new LetterColumn(T("Open"), 1.4f, Right: true));
        if (interest)
        {
            columns.Add(new LetterColumn(T("Interest"), 1.2f, Right: true));
        }

        // a letter over one invoice without anything added asks for one amount; it needs no sums above the total
        List<LetterFact> sums = [];
        if (draft.Items.Count > 1 || draft.Total != draft.Open + draft.Credit)
        {
            sums.Add(new LetterFact(T("Sum"), Money(draft.Open + draft.Credit)));
        }

        void Add(string key, decimal amount)
        {
            if (amount != 0m)
            {
                sums.Add(new LetterFact(T(key), Money(amount)));
            }
        }

        Add("Credit", -draft.Credit);
        Add("Fee", draft.Level.Fee);
        Add("Interest", draft.Interest);
        return JsonSerializer.Serialize(
            new LetterInput
            {
                Title = DunningDefaults.NameIn(draft.Level, language),
                Number = number,
                Language = language,
                RecipientName = recipient.Name ?? draft.Items[0].Item.ContactName,
                Address = recipient.Address,
                Facts = facts,
                Text = (recipient.IsOurs ? draft.Level.Text : null) ?? T("Text." + place),
                Columns = columns,
                Rows =
                [
                    .. draft.Items.Select(i => (IReadOnlyList<string>)
                    [
                        i.Item.DocumentNumber ?? "\u2013",
                        Day(i.Item.DocumentDate),
                        Day(i.Item.DueDate),
                        .. draft.IsMixed ? [DunningDefaults.NameIn(i.Level, language)] : Array.Empty<string>(),
                        .. partly ? [Money(i.Item.Amount)] : Array.Empty<string>(),
                        Money(i.Item.Open),
                        .. interest ? [Money(i.Interest)] : Array.Empty<string>(),
                    ]),
                ],
                Sums = sums,
                Total = new LetterFact(T("Total"), Money(draft.Total)),
                Closing = T("Closing", Day(draft.PayUntil)),
            },
            BizJson.Options);
    }

    // ------------------------------------------------------------------------------------------------------------- the PDF

    /// <summary>Stores the PDF of a letter that was just written and, when a person asked for it, sends its mail. What fails can be made up for at the letter.</summary>
    /// <returns>Whether everything that was asked for was done.</returns>
    public async Task<bool> DeliverAsync(Guid id, bool mail)
    {
        try
        {
            await PdfAsync(id, CancellationToken.None);
            if (mail)
            {
                await SendAsync(id, null, CancellationToken.None);
            }

            return true;
        }
        catch (BizException ex)
        {
            logger.LogInformation("The dunning letter {Notice} was not sent: {Reason}", id, ex.Code);
            return false;
        }
        catch (Exception ex)
        {
            // the letter has its number and the others of the run still wait for their turn
            logger.LogError(ex, "The dunning letter {Notice} has no PDF or no mail yet", id);
            return false;
        }
    }

    /// <summary>The PDF of a letter: the stored one, or made now and stored; null when there is no such letter.</summary>
    public async Task<DocumentFile?> PdfAsync(Guid id, CancellationToken ct)
    {
        if (await Db.DunningNotice.AsNoTracking().FirstOrDefaultAsync(n => n.AppId == id, ct) is not { } known)
        {
            return null;
        }

        if (await StoredAsync(known, ct) is { } stored)
        {
            return stored;
        }

        // drawn before the row is held: only storing waits for somebody who makes it at the same moment
        var bytes = await scope.Service<ILetterOutput>().RenderAsync(JsonSerializer.Deserialize<LetterInput>(known.Letter, BizJson.Options)!, ct);
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await ledger.HoldNoticeAsync(id, ct);
        var notice = await Db.DunningNotice.FirstAsync(n => n.AppId == id, ct);
        if (notice.FileAppId != known.FileAppId && await StoredAsync(notice, ct) is { } first)
        {
            return first;
        }

        using var content = new MemoryStream(bytes);
        notice.FileAppId = (await scope.Service<IFiles>().SaveAsync(new FileUpload(FileName(notice), bytes.Length, content), Purpose, ct)).Id;
        await Db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToFile(notice, bytes);
    }

    private async Task<DocumentFile?> StoredAsync(DunningNotice notice, CancellationToken ct)
    {
        if (notice.FileAppId is not { } file || await scope.Service<IFiles>().OpenAsync(file, ct) is not { } stored)
        {
            return null;
        }

        await using var content = stored.Content;
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        return ToFile(notice, buffer.ToArray());
    }

    private static DocumentFile ToFile(DunningNotice notice, byte[] bytes) => new(FileName(notice), "application/pdf", bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)));

    private static string FileName(DunningNotice notice) => Domain.Files.FileNames.Clean(notice.Number + ".pdf");

    // ------------------------------------------------------------------------------------------------------------- the mail

    /// <summary>
    /// What the page of a letter says about its mail: where one would go to, why the last one did not go out or waits, whether one may be sent now, and whether the letter no longer
    /// holds (<see cref="IsChangedAsync"/>).
    /// </summary>
    public async Task<(string? Address, string? Error, bool CanSend, bool Changed)> MailAsync(DunningNotice notice, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var address = notice.MailTo ?? (await RecipientAsync(notice.ContactAppId, notice.Items.FirstOrDefault()?.OpenItem.DocumentAppId, ct)).Email;
        var error = notice.MailState is DunningMailState.Waiting or DunningMailState.Failed or DunningMailState.Unclear ? (await DeliveryAsync(notice, ct))?.Error : null;
        var changed = await IsChangedAsync(notice, ct);
        var may = notice.MailState is DunningMailState.None or DunningMailState.Failed && !changed && (await scope.Service<IMail>().StatusAsync(ct)).Available;
        return (address, error, may, changed);
    }

    /// <summary>
    /// What is asked for of the overdue items of a contact, the oldest due first: what the company owes the contact goes to the oldest ones. A run and the question whether a letter still
    /// holds work it out in this one way.
    /// </summary>
    /// <param name="overdue">Every overdue item of the contact in one currency.</param>
    /// <param name="credit">What the company owes the contact in that currency.</param>
    public static List<(OpenItem Item, decimal Asked)> Ask(IEnumerable<OpenItem> overdue, decimal credit)
    {
        var items = overdue.OrderBy(i => i.DueDate).ThenBy(i => i.DocumentDate).ThenBy(i => i.Id).ToList();
        return [.. items.Zip(DunningRules.Deduct([.. items.Select(i => i.Open)], credit))];
    }

    /// <summary>What the company owes a contact (credit notes, and money that belongs to no invoice yet), by contact and currency; of every contact when <paramref name="contact"/> is null.</summary>
    public async Task<Dictionary<(Guid? Contact, string Currency), decimal>> CreditsAsync(Guid? contact, CancellationToken ct)
    {
        var items = Db.OpenItem.AsNoTracking().Where(i => i.Open < 0m && i.ContactAppId != null);
        var rests = Db.Payment.AsNoTracking().Where(p => p.Unallocated > 0m && p.ContactAppId != null);
        if (contact is not null)
        {
            (items, rests) = (items.Where(i => i.ContactAppId == contact), rests.Where(p => p.ContactAppId == contact));
        }

        return (await items.Select(i => new { i.ContactAppId, i.Currency, Amount = -i.Open }).ToListAsync(ct))
            .Concat(await rests.Select(p => new { p.ContactAppId, p.Currency, Amount = p.Unallocated }).ToListAsync(ct))
            .GroupBy(c => (c.ContactAppId, c.Currency)).ToDictionary(g => g.Key, g => g.Sum(c => c.Amount));
    }

    /// <summary>
    /// Whether a letter of now would ask for less for these invoices than this one says: something was paid or credited since then, for an invoice or only for the contact, and it would ask
    /// for too much. Money that went from the credit it took off to one of its invoices changes nothing.
    /// </summary>
    public async Task<bool> IsChangedAsync(DunningNotice notice, CancellationToken ct)
    {
        var day = await scope.TodayAsync(ct);
        var ids = notice.Items.Select(i => i.OpenItemId).ToList();
        var overdue = Db.OpenItem.AsNoTracking().Where(i => i.Open > 0m && i.DueDate < day);
        overdue = notice.ContactAppId is { } contact
            ? overdue.Where(i => i.ContactAppId == contact && i.Currency == notice.Currency)
            : overdue.Where(i => ids.Contains(i.Id));
        var credit = notice.ContactAppId is null ? 0m : (await CreditsAsync(notice.ContactAppId, ct)).GetValueOrDefault((notice.ContactAppId, notice.Currency));
        return Ask(await overdue.ToListAsync(ct), credit).Where(a => ids.Contains(a.Item.Id)).Sum(a => a.Asked) < notice.Open;
    }

    /// <summary>Whether no run asks for the invoices of a letter again: something of them is open, and none of those has a level after its own.</summary>
    public async Task<bool> IsLastAsync(DunningNotice notice, CancellationToken ct)
    {
        var open = notice.Items.Select(i => i.OpenItem).Where(i => i.Open > 0m).ToList();
        var last = await Db.DunningLevel.MaxAsync(l => (int?)l.Level, ct) ?? 0;
        return open.Count > 0 && open.All(i => i.DunningLevel >= last);
    }

    /// <summary>Queues the mail of a letter with its PDF.</summary>
    /// <exception cref="BizException">See <see cref="DunningService.SendAsync"/>.</exception>
    public async Task SendAsync(Guid id, string? to, CancellationToken ct)
    {
        var mail = scope.Service<IMail>();
        if (await PdfAsync(id, ct) is not { } pdf)
        {
            throw new BizException("not_found", "payments.Error.NoticeNotFound");
        }

        if (!(await mail.StatusAsync(ct)).Available)
        {
            throw new BizException("mail_not_configured", "payments.Error.NoMail");
        }

        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        await ledger.HoldNoticeAsync(id, ct);
        var notice = await Db.DunningNotice.Include(n => n.Items).ThenInclude(i => i.OpenItem).FirstAsync(n => n.AppId == id, ct);
        switch (notice.MailState)
        {
            case DunningMailState.Waiting:
                throw new BizException("mail_waiting", "payments.Error.MailWaiting");
            case DunningMailState.Sent:
                throw new BizException("mail_sent", "payments.Error.MailSent");
            case DunningMailState.Unclear:
                throw new BizException("mail_unclear", "payments.Error.MailUnclear");
            case DunningMailState.Failed when (await DeliveryAsync(notice, ct))?.State is { } state and not MailDeliveryState.Failed:
                // somebody sent that mail once more from the mail log
                throw state == MailDeliveryState.Sent ? new BizException("mail_sent", "payments.Error.MailSent") : new BizException("mail_waiting", "payments.Error.MailWaiting");
        }

        if (notice.Items.All(i => i.OpenItem.Open <= 0m))
        {
            throw new BizException("nothing_open", "payments.Error.NoticeSettled", notice.Number);
        }

        if (await IsChangedAsync(notice, ct))
        {
            throw new BizException("notice_changed", await IsLastAsync(notice, ct) ? "payments.Error.NoticeChanged.Last" : "payments.Error.NoticeChanged");
        }

        var recipient = await RecipientAsync(notice.ContactAppId, notice.Items[0].OpenItem.DocumentAppId, ct);
        var address = Clean(to) ?? recipient.Email ?? throw new BizException("required", "payments.Error.NoAddress") { Field = nameof(DunningMailInput.To) };
        if (address.Length > 254 || !MailService.IsAddress(address))
        {
            throw new BizException("mail_bad_address", "payments.Error.BadAddress") { Field = nameof(DunningMailInput.To) };
        }

        var letter = JsonSerializer.Deserialize<LetterInput>(notice.Letter, BizJson.Options)!;
        var language = letter.Language;
        var company = await scope.Service<ICompanyReader>().CurrentAsync(ct);
        var text = await scope.Service<IMailTemplates>().RenderAsync(
            notice.MailTemplate,
            language,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Number"] = notice.Number,
                ["Level"] = letter.Title,
                ["Contact"] = notice.ContactName ?? string.Empty,
                ["Invoices"] = string.Join(", ", notice.Items.OrderBy(i => i.Id).Select(i => i.OpenItem.DocumentNumber)),
                ["Total"] = LetterFormat.Money(notice.Total, notice.Currency, language),
                ["PayUntil"] = LetterFormat.Day(notice.PayUntil, language),
                ["Company"] = company.Name,
            },
            ct);

        // the key names the attempt that is not stored yet: a mail queued for it before (and lost here) comes back instead of a second one
        var key = "payments.dunning:" + notice.AppId.ToString("N") + ":" + (notice.MailCount + 1).ToString(CultureInfo.InvariantCulture);
        var delivery = await mail.QueueAsync(
            new MailRequest(address, null, text.Subject, text.Body, [new MailAttachment(pdf.FileName, pdf.ContentType, pdf.Content)], notice.MailTemplate, new RecordRef(PaymentsNames.NoticeRecord, notice.AppId), key, language),
            CancellationToken.None);
        notice.MailCount++;
        notice.MailAppId = delivery.Id;
        notice.MailTo = delivery.To;
        notice.MailState = StateOf(delivery.State);
        await Db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    /// <summary>What became of a mail (<see cref="MailEvents"/>): the letter of that mail says so; the news of an earlier mail and one that is told twice change nothing.</summary>
    public async Task SettleAsync(MailEvent mail, bool sent, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (mail.Record is not { Type: PaymentsNames.NoticeRecord } record)
        {
            return;
        }

        await SettleAsync(record.Id, mail.Delivery, sent ? DunningMailState.Sent : mail.Unclear ? DunningMailState.Unclear : DunningMailState.Failed, ct);
    }

    /// <summary>
    /// The mails that went out or failed while the module was off: nobody told their letters. One that failed counts as unclear then, for the log does not say whether it may have
    /// arrived.
    /// </summary>
    public async Task CatchUpAsync(CancellationToken ct)
    {
        foreach (var notice in await Db.DunningNotice.AsNoTracking().Where(n => n.MailState == DunningMailState.Waiting).ToListAsync(ct))
        {
            if (await DeliveryAsync(notice, ct) is { State: not MailDeliveryState.Pending } delivery)
            {
                await SettleAsync(notice.AppId, delivery.Id, delivery.State == MailDeliveryState.Sent ? DunningMailState.Sent : DunningMailState.Unclear, ct);
            }
        }
    }

    private async Task SettleAsync(Guid id, Guid delivery, DunningMailState state, CancellationToken ct)
    {
        Db.ChangeTracker.Clear();
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);

        // the one who sends holds the letter until it knows its mail
        await ledger.HoldNoticeAsync(id, ct);
        if (await Db.DunningNotice.FirstOrDefaultAsync(n => n.AppId == id, ct) is { } notice && notice.MailAppId == delivery && notice.MailState != DunningMailState.Sent)
        {
            // a later attempt that surely failed does not say that the first one never arrived
            notice.MailState = state == DunningMailState.Failed && notice.MailState == DunningMailState.Unclear ? DunningMailState.Unclear : state;
            await Db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
    }

    private async Task<MailDeliveryDto?> DeliveryAsync(DunningNotice notice, CancellationToken ct)
    {
        // the log needs a right of its own; the letter tells no more of it than what became of its own mail
        using var system = scope.Host.RunAs(BizActor.System(scope.RequireCompany()));
        return notice.MailAppId is { } id ? await scope.Service<IMail>().GetAsync(id, ct) : null;
    }

    private static DunningMailState StateOf(MailDeliveryState state) => state switch
    {
        MailDeliveryState.Sent => DunningMailState.Sent,
        MailDeliveryState.Failed => DunningMailState.Failed,
        _ => DunningMailState.Waiting,
    };

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
