using System.Text.Json.Serialization;
using MatBiz.Contracts.Records;

namespace MatBiz.Contracts.Mail;

/// <summary>Which way mails should go (the setting <c>mail.route</c>); with <c>MATSMTP_HOST</c> set every route goes through MatSMTP.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailRoute>))]
public enum MailRoute
{
    /// <summary>MatSMTP when it is set, else the own server, else MatCloud.</summary>
    Auto = 0,

    /// <summary>Always MatSMTP.</summary>
    MatSmtp = 1,

    /// <summary>Always the own SMTP server.</summary>
    Smtp = 2,

    /// <summary>Always MatCloud (C-05).</summary>
    MatCloud = 3,
}

/// <summary>The way a mail goes right now: the route with what is set up.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailWay>))]
public enum MailWay
{
    /// <summary>Nothing is set up: no mail goes out.</summary>
    None = 0,

    /// <summary>MatSMTP of the platform (<c>MATSMTP_*</c>).</summary>
    MatSmtp = 1,

    /// <summary>The own SMTP server.</summary>
    Smtp = 2,

    /// <summary>MatCloud, from the cloud's sender address with the company's name.</summary>
    MatCloud = 3,
}

/// <summary>How the connection to the own SMTP server is secured (the setting <c>mail.security</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailSecurity>))]
public enum MailSecurity
{
    /// <summary>STARTTLS when the server offers it (port 587).</summary>
    Auto = 0,

    /// <summary>Always STARTTLS.</summary>
    StartTls = 1,

    /// <summary>TLS from the first byte (port 465).</summary>
    SslOnConnect = 2,

    /// <summary>No encryption (only inside a trusted network).</summary>
    None = 3,
}

/// <summary>Where a mail stands.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailDeliveryState>))]
public enum MailDeliveryState
{
    /// <summary>Waiting for its (next) attempt.</summary>
    Pending = 0,

    /// <summary>Handed to the mail server.</summary>
    Sent = 1,

    /// <summary>Every attempt failed; it can be sent again by hand.</summary>
    Failed = 2,
}

/// <summary>Whether mail can go out in the actor's company, and how (<c>GET /api/apps/v1/mail</c>).</summary>
/// <param name="Available">Whether there is a way at all.</param>
/// <param name="Way">The way mails go now.</param>
/// <param name="FromAddress">The sender address on that way (MatCloud: the address of the cloud); null when it is not known or there is no way.</param>
/// <param name="FixedByPlatform">Whether MatSMTP of the platform decides the way (<c>MATSMTP_HOST</c>): the server fields are fixed then.</param>
public sealed record MailStatusDto(bool Available, MailWay Way, string? FromAddress, bool FixedByPlatform)
{
    /// <summary>The text key of one sentence: why there is no way (the connection with MatCloud is lost), or why mails wait (its limit is reached); null for nothing to say.</summary>
    public string? MessageKey { get; init; }

    /// <summary>Until when MatCloud takes no mail: the mails wait and go out by themselves afterwards, in every company (C-05); null for no pause.</summary>
    public DateTimeOffset? PausedUntil { get; init; }

    /// <summary>Whether mails go through the own server although MatCloud could send them, too: the own server goes first (C-05).</summary>
    public bool OwnServerFirst { get; init; }
}

/// <summary>A file that goes with a mail.</summary>
/// <param name="FileName">The name the recipient sees.</param>
/// <param name="ContentType">The MIME type (<c>application/pdf</c>).</param>
/// <param name="Content">The bytes.</param>
public sealed record MailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>A mail a module wants to send (<c>IMail.QueueAsync</c>).</summary>
/// <param name="To">The recipients, separated by comma or semicolon.</param>
/// <param name="Cc">The copies; null for none.</param>
/// <param name="Subject">The subject (up to 300 characters).</param>
/// <param name="Body">The text (plain text; the company's signature is added).</param>
/// <param name="Attachments">The files; null for none.</param>
/// <param name="TemplateKey">The template it was made from (<c>invoicing.invoice</c>); null for none.</param>
/// <param name="Record">The record it belongs to (its log shows on the record).</param>
/// <param name="DedupKey">
/// A key that makes it unique in the company (up to 200 characters; the id of an event, for a mail queued by a handler): a second request
/// with the same key queues nothing and gets the first mail.
/// </param>
/// <param name="Language">The language it is written in (<c>de</c>, <c>en</c>); null for the company's.</param>
public sealed record MailRequest(
    string To,
    string? Cc,
    string Subject,
    string Body,
    IReadOnlyList<MailAttachment>? Attachments = null,
    string? TemplateKey = null,
    RecordRef? Record = null,
    string? DedupKey = null,
    string? Language = null)
{
    /// <summary>Until when it makes sense (a link in it expires): one that still waits by then fails instead of going out. Null for no end.</summary>
    public DateTimeOffset? ValidUntil { get; init; }
}

/// <summary>A mail in the log of the company.</summary>
/// <param name="Id">Its id.</param>
/// <param name="TemplateKey">The template it was made from.</param>
/// <param name="Record">The record it belongs to.</param>
/// <param name="To">The recipients.</param>
/// <param name="Cc">The copies.</param>
/// <param name="Bcc">The blind copies (the company's archive).</param>
/// <param name="Subject">The subject.</param>
/// <param name="Way">The way of its last attempt (or the way it was queued for).</param>
/// <param name="State">Where it stands.</param>
/// <param name="Attempts">How often it was tried.</param>
/// <param name="NextAttemptUtc">When it is tried next; null for no further attempt.</param>
/// <param name="LastAttemptUtc">When it was last tried.</param>
/// <param name="SentUtc">When it went out.</param>
/// <param name="Error">The reason of the last failure in words.</param>
/// <param name="AttachmentNames">The names of its attachments.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="CanRetry">Whether it can be sent again by hand (failed, and its content is still there).</param>
/// <param name="CreatedUtc">When it was queued.</param>
public sealed record MailDeliveryDto(
    Guid Id,
    string? TemplateKey,
    RecordRef? Record,
    string To,
    string? Cc,
    string? Bcc,
    string Subject,
    MailWay Way,
    MailDeliveryState State,
    int Attempts,
    DateTimeOffset? NextAttemptUtc,
    DateTimeOffset? LastAttemptUtc,
    DateTimeOffset? SentUtc,
    string? Error,
    IReadOnlyList<string> AttachmentNames,
    long Size,
    bool CanRetry,
    DateTimeOffset CreatedUtc);

/// <summary>A page of the mail log.</summary>
/// <param name="State">Only mails in this state; null for all.</param>
/// <param name="Search">Only mails whose recipient or subject contains this.</param>
/// <param name="Page">The page, from 1.</param>
/// <param name="PageSize">Its size.</param>
public sealed record MailLogQuery(MailDeliveryState? State = null, string? Search = null, int Page = 1, int PageSize = 50);

/// <summary>A placeholder of a template and the value the preview shows for it.</summary>
/// <param name="Name">The name, written <c>{Name}</c> in the template.</param>
/// <param name="Example">The value of the preview.</param>
public sealed record MailPlaceholderDto(string Name, string Example);

/// <summary>A template a module declared, for the list of the company.</summary>
/// <param name="Key">Its key (<c>invoicing.invoice</c>).</param>
/// <param name="Module">The module that declared it.</param>
/// <param name="Name">Its name in the language of the actor.</param>
/// <param name="Placeholders">What it may use.</param>
/// <param name="CustomizedLanguages">The languages the company changed it in ("angepasst").</param>
public sealed record MailTemplateDto(string Key, string Module, string Name, IReadOnlyList<MailPlaceholderDto> Placeholders, IReadOnlyList<string> CustomizedLanguages);

/// <summary>The text of a template in one language, as it holds in the company.</summary>
/// <param name="Key">The template.</param>
/// <param name="Language">The language.</param>
/// <param name="Name">Its name in the language of the actor.</param>
/// <param name="Subject">The subject (the company's, else the default).</param>
/// <param name="Body">The text (the company's, else the default).</param>
/// <param name="Customized">Whether the company changed it.</param>
/// <param name="Revision">The revision of the company's text (0 while it has none).</param>
/// <param name="Placeholders">What it may use.</param>
/// <param name="Unknown">The placeholders in subject or text that the template does not know: they stay as they are.</param>
public sealed record MailTemplateTextDto(
    string Key,
    string Language,
    string Name,
    string Subject,
    string Body,
    bool Customized,
    long Revision,
    IReadOnlyList<MailPlaceholderDto> Placeholders,
    IReadOnlyList<string> Unknown);

/// <summary>A template with its values put in.</summary>
/// <param name="Subject">The subject.</param>
/// <param name="Body">The text.</param>
public sealed record RenderedMail(string Subject, string Body);

/// <summary>The settings of the server (the installation; only administrators).</summary>
/// <param name="Route">Which way mails should go.</param>
/// <param name="Host">The SMTP server.</param>
/// <param name="Port">Its port.</param>
/// <param name="Security">How the connection is secured.</param>
/// <param name="UserName">The user to sign in with; null for none.</param>
/// <param name="PasswordSet">Whether a password is stored (it is never given back).</param>
/// <param name="FromAddress">The sender address.</param>
/// <param name="Revision">The revision of these settings.</param>
public sealed record MailServerDto(MailRoute Route, string? Host, int Port, MailSecurity Security, string? UserName, bool PasswordSet, string? FromAddress, long Revision);

/// <summary>A change of the settings of the server.</summary>
/// <param name="Route">Which way mails should go.</param>
/// <param name="Host">The SMTP server.</param>
/// <param name="Port">Its port; null for 587.</param>
/// <param name="Security">How the connection is secured.</param>
/// <param name="UserName">The user to sign in with.</param>
/// <param name="Password">A new password; empty keeps the stored one.</param>
/// <param name="ClearPassword">Removes the stored password.</param>
/// <param name="FromAddress">The sender address.</param>
/// <param name="Revision">The revision the caller saw; null to not check.</param>
public sealed record MailServerInput(
    MailRoute Route,
    string? Host,
    int? Port,
    MailSecurity Security,
    string? UserName,
    string? Password,
    bool ClearPassword,
    string? FromAddress,
    long? Revision = null);

/// <summary>The sender settings of the company.</summary>
/// <param name="FromName">The sender name; null for the name of the company.</param>
/// <param name="ReplyTo">Where answers go; null for the e-mail of the company.</param>
/// <param name="Bcc">Blind copies of every mail (the own archive).</param>
/// <param name="Signature">Added below every text.</param>
/// <param name="CompanyName">The name of the company (the default sender name).</param>
/// <param name="CompanyEmail">The e-mail of the company (the default address for answers).</param>
/// <param name="Revision">The revision of these settings.</param>
public sealed record MailCompanyDto(string? FromName, string? ReplyTo, string? Bcc, string? Signature, string CompanyName, string? CompanyEmail, long Revision);

/// <summary>A change of the sender settings of the company.</summary>
/// <param name="FromName">The sender name; empty for the name of the company.</param>
/// <param name="ReplyTo">Where answers go; empty for the e-mail of the company.</param>
/// <param name="Bcc">Blind copies of every mail.</param>
/// <param name="Signature">Added below every text.</param>
/// <param name="Revision">The revision the caller saw; null to not check.</param>
public sealed record MailCompanyInput(string? FromName, string? ReplyTo, string? Bcc, string? Signature, long? Revision = null);

/// <summary>What the page "Mail" shows.</summary>
/// <param name="Status">The way mails go now.</param>
/// <param name="Server">The settings of the server; null when the actor may not see them (no administrator).</param>
/// <param name="Company">The sender settings of the company; null without a company or the right.</param>
/// <param name="Routes">The routes that can be chosen (MatCloud only while MatBiz is connected with it, C-05).</param>
/// <param name="PlatformHost">Where MatSMTP is (<c>host:port</c>) when it decides the way; null otherwise.</param>
public sealed record MailSettingsDto(MailStatusDto Status, MailServerDto? Server, MailCompanyDto? Company, IReadOnlyList<MailRoute> Routes, string? PlatformHost);

/// <summary>What the page of MatCloud shows about mail (C-05).</summary>
/// <param name="UseCloud">Whether mails may go through MatCloud (the switch).</param>
/// <param name="Status">The way mails go now, as far as it is known.</param>
public sealed record MailCloudDto(bool UseCloud, MailStatusDto Status);

/// <summary>The events of the mail service (payload <see cref="MailEvent"/>).</summary>
public static class MailEvents
{
    /// <summary>A mail went out.</summary>
    public const string Sent = "kernel.mail.sent";

    /// <summary>A mail failed for good (after its last automatic attempt, or after an attempt by hand).</summary>
    public const string Failed = "kernel.mail.failed";

    /// <summary>The version of the payload.</summary>
    public const int Version = 1;
}

/// <summary>The payload of <see cref="MailEvents"/>: never the text or an attachment.</summary>
/// <param name="Delivery">The mail.</param>
/// <param name="Template">The template it was made from.</param>
/// <param name="Record">The record it belongs to.</param>
/// <param name="To">The recipients.</param>
/// <param name="Attempt">The number of the attempt.</param>
/// <param name="Error">The reason in words (failed only).</param>
public sealed record MailEvent(Guid Delivery, string? Template, RecordRef? Record, IReadOnlyList<string> To, int Attempt, string? Error)
{
    /// <summary>Failed only: nobody can say whether the mail went out (C-05). Who sent it for a purpose shows that and does not send it once more by itself (V-10).</summary>
    public bool Unclear { get; init; }
}
