namespace MatBiz.Contracts.Connections;

/// <summary>The codes of the problems of mail and backups through MatCloud (C-05, <see cref="BizException.Code"/>).</summary>
public static class CloudErrors
{
    /// <summary>MatCloud does not know the device any more (401), or MatBiz is not connected.</summary>
    public const string Lost = "cloud_lost";

    /// <summary>MatBiz is switched off in MatCloud, or the account may not send mail (403).</summary>
    public const string SwitchedOff = "cloud_switched_off";

    /// <summary>The mail or the backup is too large (413).</summary>
    public const string TooLarge = "cloud_too_large";

    /// <summary>The limit of mails is reached (429).</summary>
    public const string MailLimit = "cloud_mail_limit";

    /// <summary>MatCloud, or its mail server, did not take this mail (400, 502).</summary>
    public const string MailRefused = "cloud_mail_refused";

    /// <summary>MatCloud sends no mail at the moment (503).</summary>
    public const string MailUnavailable = "cloud_mail_unavailable";

    /// <summary>The mail was handed over, but nobody knows whether MatCloud sent it: no answer came back. It must not be sent again by itself.</summary>
    public const string MailUnknown = "cloud_mail_unknown";

    /// <summary>The storage of the account is full (507).</summary>
    public const string StorageFull = "cloud_storage_full";

    /// <summary>There is no such backup (any more) (404).</summary>
    public const string BackupGone = "cloud_backup_gone";

    /// <summary>Nobody answered.</summary>
    public const string Unreachable = "cloud_unreachable";

    /// <summary>Any other answer that is no answer of a MatCloud, or a problem over there.</summary>
    public const string Refused = "cloud_refused";
}

/// <summary>What MatCloud offers for mail to the account (C-05).</summary>
/// <param name="Available">Whether it sends mail for the account.</param>
/// <param name="SenderAddress">The address every mail comes from; null when it names none.</param>
/// <param name="MaxRecipients">The most recipients of a mail.</param>
/// <param name="MaxMessageBytes">The largest mail with its attachments, in bytes.</param>
/// <param name="DailyLimit">How many mails the account may send in 24 hours.</param>
/// <param name="SentToday">How many it sent in the last 24 hours, through every app.</param>
public sealed record CloudMailStatusDto(bool Available, string? SenderAddress, int MaxRecipients, long MaxMessageBytes, int DailyLimit, int SentToday)
{
    /// <summary>What MatCloud says about it in its own German words, cleaned (why it sends none); null for nothing.</summary>
    public string? Note { get; init; }
}

/// <summary>An attachment of a mail through MatCloud.</summary>
/// <param name="FileName">Its name.</param>
/// <param name="ContentType">Its media type.</param>
/// <param name="Content">Its bytes.</param>
public sealed record CloudAttachmentDto(string FileName, string ContentType, byte[] Content);

/// <summary>A mail through MatCloud: it comes from the address of the cloud with <see cref="SenderName"/>, answers go to <see cref="ReplyTo"/>.</summary>
/// <param name="To">The recipients.</param>
/// <param name="Subject">The subject.</param>
/// <param name="Text">The text.</param>
public sealed record CloudMailDto(IReadOnlyList<string> To, string Subject, string Text)
{
    /// <summary>Copies.</summary>
    public IReadOnlyList<string> Cc { get; init; } = [];

    /// <summary>Blind copies.</summary>
    public IReadOnlyList<string> Bcc { get; init; } = [];

    /// <summary>The name in "From" (the company); null: the name of the account.</summary>
    public string? SenderName { get; init; }

    /// <summary>Where answers go; null for the cloud's own address.</summary>
    public string? ReplyTo { get; init; }

    /// <summary>The attachments.</summary>
    public IReadOnlyList<CloudAttachmentDto> Attachments { get; init; } = [];
}

/// <summary>A backup of MatBiz in MatCloud.</summary>
/// <param name="Id">Its id over there.</param>
/// <param name="Name">Its file name.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="CreatedAt">When it arrived.</param>
/// <param name="DeviceName">The name of the device that made it.</param>
/// <param name="Encrypted">Whether it was marked as encrypted.</param>
/// <param name="Sha256">The SHA-256 of its bytes, lower case hex.</param>
/// <param name="OwnDevice">Whether this installation made it (over its present connection).</param>
public sealed record CloudBackupDto(string Id, string Name, long Size, DateTimeOffset CreatedAt, string DeviceName, bool Encrypted, string Sha256, bool OwnDevice);

/// <summary>The backups of MatBiz in the account (of every installation) and the space.</summary>
/// <param name="Backups">The backups, the newest first.</param>
/// <param name="UsedBytes">What the backups of every app of the account take.</param>
/// <param name="QuotaBytes">What they may take; null for no limit.</param>
public sealed record CloudStorageDto(IReadOnlyList<CloudBackupDto> Backups, long UsedBytes, long? QuotaBytes)
{
    /// <summary>What the backups of MatBiz take.</summary>
    public long OwnBytes => Backups.Sum(b => b.Size);

    /// <summary>What is left; null for no limit.</summary>
    public long? FreeBytes => QuotaBytes is { } quota ? Math.Max(0, quota - UsedBytes) : null;
}
