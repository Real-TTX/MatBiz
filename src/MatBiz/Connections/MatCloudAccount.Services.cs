using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatPlatform;

namespace MatBiz.Host.Connections;

/// <content>Mail and backups through the account (C-05).</content>
internal sealed partial class MatCloudAccount
{
    /// <summary>The most characters of a sentence of MatCloud that are quoted.</summary>
    public const int WordsLength = 300;

    /// <summary>What was asked for: the same status means something else for a mail and for a backup.</summary>
    private enum Service
    {
        Mail,
        Backup,
    }

    public CloudMailStatusDto? KnownMail => memory.Mail;

    public CloudStorageDto? KnownStorage => memory.Storage;

    public async Task<CloudState> StateAsync(CancellationToken ct = default)
    {
        var status = await signIn.StatusAsync(ct);
        return StateOf(status, status.State == MatCloudState.Connected ? await checks.LastAsync(ConnectionId, ct) : null);
    }

    public Task<CloudMailStatusDto> MailStatusAsync(CancellationToken ct = default) => MailStatusAsync(fresh: false, ct);

    public async Task SendMailAsync(CloudMailDto mail, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mail);
        ct.ThrowIfCancellationRequested();
        var message = new MatCloudMail
        {
            To = mail.To,
            Cc = mail.Cc.Count == 0 ? null : mail.Cc,
            Bcc = mail.Bcc.Count == 0 ? null : mail.Bcc,
            Subject = mail.Subject,
            Text = mail.Text,
            SenderName = mail.SenderName,
            ReplyTo = mail.ReplyTo,
            Attachments = mail.Attachments.Count == 0 ? null : [.. mail.Attachments.Select(a => new MatCloudMailAttachment(a.FileName, a.ContentType, a.Content))],
        };
        var answer = CloudAnswer.Listen();
        try
        {
            // to the end: a mail that was given up halfway may have gone out all the same
            await connection.SendMailAsync(message, CancellationToken.None);
        }
        catch (Exception ex) when (FromOutside(ex, CancellationToken.None))
        {
            throw IsUnheard(answer)
                ? new BizException(CloudErrors.MailUnknown, "connections.MatCloud.Mail.Unknown")
                : await RefusedAsync(ex, answer, Service.Mail);
        }

        memory.Sent();
    }

    public async Task<CloudStorageDto> ListBackupsAsync(CancellationToken ct = default)
    {
        DemandAdministrator();
        var number = memory.Connection;
        var list = await AskAsync(() => connection.ListBackupsAsync(ct), Service.Backup, ct);
        var storage = new CloudStorageDto(
            [.. (list.Items ?? []).Where(b => b is not null && IdPattern().IsMatch(b.Id ?? string.Empty)).Select(Backup).OrderByDescending(b => b.CreatedAt)],
            Math.Max(0, list.UsedBytes),
            list.QuotaBytes is { } quota ? Math.Max(0, quota) : null);
        memory.Heard(number, storage);
        return storage;
    }

    public async Task<CloudBackupDto> UploadBackupAsync(string name, Stream content, int keep, bool encrypted, CancellationToken ct = default)
    {
        DemandAdministrator();
        return Backup(await AskAsync(() => connection.UploadBackupAsync(name, content, keep, encrypted, ct), Service.Backup, ct));
    }

    public async Task DownloadBackupAsync(string id, Stream destination, CancellationToken ct = default)
    {
        DemandAdministrator();
        await AskAsync(
            async () =>
            {
                await connection.DownloadBackupAsync(id, destination, ct);
                return true;
            },
            Service.Backup, ct);
    }

    public async Task DeleteBackupAsync(string id, CancellationToken ct = default)
    {
        DemandAdministrator();
        await AskAsync(
            async () =>
            {
                await connection.DeleteBackupAsync(id, ct);
                return true;
            },
            Service.Backup, ct);
    }

    /// <summary>
    /// Whether nobody can say if the mail went out: it was handed over and no answer came, or an answer that does not say it was refused. MatCloud has no key
    /// against sending twice and tells nothing about a mail afterwards, so such a mail is never sent again by itself. A refusal (4xx), "no mail at the
    /// moment" (503) and the mail server's "no" in MatCloud's own words (502) are clear.
    /// </summary>
    private static bool IsUnheard(CloudAnswer answer) => answer.IsHandedOver && (answer.Status is not { } status || (int)status switch
    {
        >= 400 and < 500 or 503 => false,
        502 => !answer.HasWords,
        _ => true,
    });

    /// <summary>"Prüfen" also brings mail and space up to date. A problem with them is no problem of the connection: it shows where they are used.</summary>
    private async Task RefreshAsync(CancellationToken ct)
    {
        await TryAsync(() => MailStatusAsync(fresh: true, ct));
        await TryAsync(() => ListBackupsAsync(ct));

        static async Task TryAsync(Func<Task> ask)
        {
            try
            {
                await ask();
            }
            catch (BizException)
            {
                // what was known stays
            }
        }
    }

    private Task<CloudMailStatusDto> MailStatusAsync(bool fresh, CancellationToken ct) => memory.MailAsync(
        async () =>
        {
            var number = memory.Connection;
            var status = await AskAsync(() => connection.GetMailStatusAsync(ct), Service.Mail, ct);
            await NoteSwitchedOnAsync(number);
            var sender = status.SenderAddress?.Trim();
            return new CloudMailStatusDto(
                status.Available, MailService.IsAddress(sender) ? sender : null,
                Math.Max(0, status.MaxRecipients), Math.Max(0, status.MaxMessageBytes), Math.Max(0, status.DailyLimit), Math.Max(0, status.SentToday))
            {
                Note = string.IsNullOrWhiteSpace(status.Note) ? null : Clean(status.Note),
            };
        },
        fresh, ct);

    /// <summary>
    /// MatCloud has just answered over the connection <paramref name="number"/>: if the last check found MatBiz switched off there, it is on again, and the
    /// mails that wait go out without a hand on MatBiz.
    /// </summary>
    private async Task NoteSwitchedOnAsync(int number)
    {
        if (number != memory.Connection || (await checks.LastAsync(ConnectionId, CancellationToken.None))?.State != nameof(CloudState.SwitchedOff))
        {
            return;
        }

        using (host.RunAs(BizActor.System(companyId: null)))
        {
            await checks.SaveAsync(ConnectionId, nameof(CloudState.Connected), null, CancellationToken.None);
        }
    }

    private async Task<T> AskAsync<T>(Func<Task<T>> ask, Service service, CancellationToken ct)
    {
        var answer = CloudAnswer.Listen();
        try
        {
            return await ask();
        }
        catch (Exception ex) when (FromOutside(ex, ct) && !IsLocal(ex))
        {
            throw await RefusedAsync(ex, answer, service);
        }
    }

    /// <summary>The disk of this server is full or cannot be written: a problem of MatBiz, not of MatCloud.</summary>
    private static bool IsLocal(Exception ex) => ex is IOException { InnerException: null } and not HttpIOException;

    /// <summary>
    /// A problem of mail or backups: the code by the status, the text with MatCloud's own words. The exception of MatPlatform does not go along: a log that
    /// writes this one down would write its message, too.
    /// </summary>
    private async Task<BizException> RefusedAsync(Exception ex, CloudAnswer answer, Service service)
    {
        if (ex is MatCloudException { Status: { } status })
        {
            var (code, key) = ((int)status, service) switch
            {
                (401, _) => (CloudErrors.Lost, "connections.MatCloud.Says.Lost"),
                (403, _) => (CloudErrors.SwitchedOff, "connections.MatCloud.Says.NotAllowed"),
                (404, Service.Backup) => (CloudErrors.BackupGone, "connections.MatCloud.Says.Refused"),
                (413, _) => (CloudErrors.TooLarge, "connections.MatCloud.Says.TooLarge"),
                (429, Service.Mail) => (CloudErrors.MailLimit, "connections.MatCloud.Says.MailLimit"),
                (503, Service.Mail) => (CloudErrors.MailUnavailable, "connections.MatCloud.Says.MailUnavailable"),
                (400 or 502, Service.Mail) => (CloudErrors.MailRefused, "connections.MatCloud.Says.MailRefused"),
                (507, _) => (CloudErrors.StorageFull, "connections.MatCloud.Says.StorageFull"),
                _ => (CloudErrors.Refused, "connections.MatCloud.Says.Refused"),
            };
            return new BizException(code, key, Clean(answer.WithoutKey(ex.Message)));
        }

        // without a key MatPlatform does not even ask
        var now = await connection.GetStatusAsync(CancellationToken.None);
        return now.State == MatCloudState.Connected
            ? Unreached(now.Server ?? MatCloudOptions.DefaultServer, field: null)
            : new BizException(CloudErrors.Lost, now.State == MatCloudState.Lost ? "mail.Cloud.Lost" : "mail.Cloud.NotConnected");
    }

    /// <summary>A sentence of MatCloud in one line, without control characters and marks that turn the reading direction, cut to <see cref="WordsLength"/>.</summary>
    private static string Clean(string words)
    {
        var line = new StringBuilder(words.Length);
        foreach (var rune in words.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is System.Globalization.UnicodeCategory.Control)
            {
                if (line.Length > 0 && line[^1] != ' ')
                {
                    line.Append(' ');
                }
            }
            else if (category is not System.Globalization.UnicodeCategory.Format)
            {
                line.Append(rune.ToString());
            }
        }

        var text = line.ToString().Trim();
        if (text.Length <= WordsLength)
        {
            return text;
        }

        var end = char.IsHighSurrogate(text[WordsLength - 2]) ? WordsLength - 2 : WordsLength - 1;
        return text[..end].TrimEnd() + "…";
    }

    private static CloudBackupDto Backup(MatCloudBackup backup) => new(
        backup.Id, new string([.. (backup.Name ?? string.Empty).Where(c => !char.IsControl(c))]), Math.Max(0, backup.Size), backup.CreatedAt, CloudAddress.Name(backup.DeviceName) ?? string.Empty,
        backup.Encrypted, backup.Sha256 ?? string.Empty, backup.OwnDevice);

    /// <summary>An id of a backup: it comes back in an address and in a form.</summary>
    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
