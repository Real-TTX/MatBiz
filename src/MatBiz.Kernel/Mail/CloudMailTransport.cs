using System.Text;
using MatBiz.Contracts;
using MatBiz.Contracts.Connections;
using MatBiz.Contracts.Mail;
using MatBiz.Domain.Mail;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Settings;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// The way through the account of MatCloud (C-05), the last one of the fixed order. The mail comes from the address of the cloud with the name of the
/// company, answers go to the company; it never says "from" with the company's own address (SPF and DKIM would fail). The host registers it with its
/// <see cref="ICloudAccount"/>.
/// <para>
/// What an answer means: the limit is reached, the account may not send, no mail at the moment (429, 403, 503): the mails wait an hour
/// (<see cref="CloudMailPause"/>). The mail server over there refused the mail, nobody was reached: a failed attempt of this mail. The mail was handed over
/// and no answer came back: it may have gone out, so it fails at once and only a person sends it again; the others wait ten minutes.
/// </para>
/// </summary>
public sealed class CloudMailTransport : IMailTransport
{
    /// <summary>The longest sender name MatCloud takes.</summary>
    public const int NameLength = 100;

    private readonly ICloudAccount _cloud;
    private readonly IKernelSettings _settings;
    private readonly CloudMailPause _pause;
    private readonly IBizHost _host;
    private readonly ILogger<CloudMailTransport> _logger;
    private CloudState? _state;

    public CloudMailTransport(ICloudAccount cloud, IKernelSettings settings, CloudMailPause pause, IBizHost host, ILogger<CloudMailTransport> logger)
    {
        _cloud = cloud;
        _settings = settings;
        _pause = pause;
        _host = host;
        _logger = logger;
    }

    public MailWay Way => MailWay.MatCloud;

    public bool IsAvailable => MailWays.CloudAvailable(_cloud.IsConnected, _cloud.KnownMail?.Available, IsOn);

    public string? FromAddress => _cloud.KnownMail?.SenderAddress;

    public string? MessageKey
    {
        get
        {
            if (IsAvailable)
            {
                return PausedUntil is null ? null : _pause.MessageKey;
            }

            if (!IsOn)
            {
                return IsChosen || _cloud.IsConnected ? "mail.Cloud.Off" : null;
            }

            return _state switch
            {
                CloudState.Lost => "mail.Cloud.Lost",
                CloudState.SwitchedOff => "mail.Cloud.SwitchedOff",
                CloudState.Connected => "mail.Cloud.NoMail",

                // nobody asked for MatCloud: then the general "no way" is enough
                _ => IsChosen ? "mail.Cloud.NotConnected" : null,
            };
        }
    }

    public DateTimeOffset? PausedUntil => _pause.Until;

    /// <summary>Switched off in MatCloud, or its mail server is off: both end there, without a hand on MatBiz. A lost or missing connection does not.</summary>
    public DateTimeOffset? OpensAgainAt =>
        !IsAvailable && IsOn && _state is CloudState.SwitchedOff or CloudState.Connected ? _host.Clock.GetUtcNow() + CloudMailPause.Long : null;

    public bool MayArriveUnheard => true;

    private bool IsOn => _settings.GetBool(MailSettings.UseCloud);

    private bool IsChosen => MailSettings.RouteOf(_settings.Get(MailSettings.Route)) == MailRoute.MatCloud;

    public async Task PrepareAsync(CancellationToken ct)
    {
        _state = await _cloud.StateAsync(ct);

        // asked also while the last check found MatBiz switched off there: nobody else notices that it is on again
        if (!IsOn || _state is not (CloudState.Connected or CloudState.SwitchedOff))
        {
            return;
        }

        try
        {
            await _cloud.MailStatusAsync(ct);
        }
        catch (BizException)
        {
            // nobody answered, or the connection has just ended: what is known holds, and the mail itself finds out
        }

        _state = await _cloud.StateAsync(ct);
    }

    public async Task SendAsync(MimeMessage message, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var mail = ToCloud(message);
        Check(mail);
        try
        {
            await _cloud.SendMailAsync(mail, ct);
        }
        catch (BizException ex)
        {
            throw ex.Code switch
            {
                CloudErrors.MailLimit or CloudErrors.SwitchedOff or CloudErrors.MailUnavailable =>
                    new MailDeferredException(await PauseAsync(ex.Code, CloudMailPause.Long), ex),
                CloudErrors.MailUnknown => await UnheardAsync(ex),
                CloudErrors.TooLarge => new MailTransportException(ex) { IsFinal = true },
                _ => new MailTransportException(ex),
            };
        }

        await KeepAsync(() => _pause.EndAsync(CancellationToken.None));
    }

    /// <summary>The finished message as MatCloud takes it (port of MatBill's <c>MailService.ToCloud</c>): plain addresses, the text, the attachments as bytes.</summary>
    public static CloudMailDto ToCloud(MimeMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new CloudMailDto(Addresses(message.To), message.Subject ?? string.Empty, message.TextBody ?? string.Empty)
        {
            Cc = Addresses(message.Cc),
            Bcc = Addresses(message.Bcc),
            SenderName = Name(message.From.Mailboxes.FirstOrDefault()?.Name),
            ReplyTo = message.ReplyTo.Mailboxes.FirstOrDefault()?.Address,
            Attachments = [.. message.Attachments.Select(Attachment)],
        };
    }

    private async Task<Exception> UnheardAsync(BizException reason)
    {
        await PauseAsync(reason.Code, CloudMailPause.Short);
        return new MailTransportException(reason) { IsFinal = true, MayHaveArrived = true };
    }

    private async Task<DateTimeOffset> PauseAsync(string code, TimeSpan length)
    {
        var until = _host.Clock.GetUtcNow() + length;
        await KeepAsync(() => _pause.BeginAsync(code, until, CancellationToken.None));
        return until;
    }

    /// <summary>
    /// Writes the pause. What became of the mail never depends on it: a mail that went out, or may have, would be sent again because the database did not
    /// take the pause.
    /// </summary>
    private async Task KeepAsync(Func<Task> write)
    {
        try
        {
            await write();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The pause of the mails through MatCloud could not be written.");
        }
    }

    /// <summary>The limits of MatCloud, before it is asked: a mail that does not fit will never fit.</summary>
    private void Check(CloudMailDto mail)
    {
        var known = _cloud.KnownMail;
        var recipients = known is { MaxRecipients: > 0 } r ? Math.Min(r.MaxRecipients, MailLimits.MaxRecipients) : MailLimits.MaxRecipients;
        var bytes = known is { MaxMessageBytes: > 0 } b ? Math.Min(b.MaxMessageBytes, MailLimits.MaxBytes) : MailLimits.MaxBytes;
        if (mail.To.Count + mail.Cc.Count + mail.Bcc.Count > recipients)
        {
            throw Refused("mail.Error.TooManyRecipients", recipients);
        }

        if (mail.Attachments.Count > MailLimits.MaxAttachments)
        {
            throw Refused("mail.Error.TooManyAttachments", MailLimits.MaxAttachments);
        }

        if (Encoding.UTF8.GetByteCount(mail.Subject) + Encoding.UTF8.GetByteCount(mail.Text) + mail.Attachments.Sum(a => a.Content.LongLength) > bytes)
        {
            throw Refused("mail.Error.TooLarge", Math.Max(1, bytes / (1024 * 1024)));
        }
    }

    private static MailTransportException Refused(string textKey, object limit) => new(new BizException(CloudErrors.TooLarge, textKey, limit)) { IsFinal = true };

    private static List<string> Addresses(InternetAddressList list) => [.. list.Mailboxes.Select(m => m.Address)];

    private static string? Name(string? name)
    {
        var clean = new string([.. (name ?? string.Empty).Where(c => !char.IsControl(c))]).Trim();
        return clean.Length == 0 ? null : clean.Length <= NameLength ? clean : clean[..NameLength].Trim();
    }

    private static CloudAttachmentDto Attachment(MimeEntity entity)
    {
        using var bytes = new MemoryStream();
        if (entity is MimePart { Content: { } content })
        {
            content.DecodeTo(bytes);
        }
        else if (entity is MessagePart { Message: { } message })
        {
            // a mail as an attachment has no content of its own to decode
            message.WriteTo(bytes);
        }

        var name = entity.ContentDisposition?.FileName ?? entity.ContentType.Name;
        return new CloudAttachmentDto(string.IsNullOrWhiteSpace(name) ? "attachment" : name, entity.ContentType.MimeType, bytes.ToArray());
    }
}
