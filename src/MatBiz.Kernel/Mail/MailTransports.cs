using MailKit.Net.Smtp;
using MailKit.Security;
using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Settings;
using MimeKit;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// A way a mail can go (extension point of K-20): MatSMTP and the own server come with the kernel, MatCloud registers C-05. The mail service
/// asks every registered transport whether it <see cref="IsAvailable"/> and picks the one of the way <see cref="MailWays.WayOf"/> chose; a
/// later registration of the same way wins. Registered scoped: a transport may read the settings of the actor's company.
/// </summary>
public interface IMailTransport
{
    /// <summary>The way this transport is.</summary>
    MailWay Way { get; }

    /// <summary>Whether it is set up (and, for MatCloud, connected) right now.</summary>
    bool IsAvailable { get; }

    /// <summary>The sender address it sends from; null when it is not known (MatCloud before its first answer).</summary>
    string? FromAddress { get; }

    /// <summary>
    /// The text key of one sentence: why the way is closed, or why mails wait although it is open (<see cref="PausedUntil"/>); null for nothing to say.
    /// </summary>
    string? MessageKey => null;

    /// <summary>Until when an open way takes no mail (a limit was reached); null for no pause.</summary>
    DateTimeOffset? PausedUntil => null;

    /// <summary>A closed way that may open again by itself: mails that are queued already wait until then instead of failing; null otherwise.</summary>
    DateTimeOffset? OpensAgainAt => null;

    /// <summary>
    /// Whether a mail may arrive without the way ever saying so (one question over the network that carries the whole mail). The mail service then notes
    /// the attempt before it begins, so that a process that ends in the middle never sends the mail a second time by itself.
    /// </summary>
    bool MayArriveUnheard => false;

    /// <summary>Brings up to date what the properties say; may ask the outside, never throws because of it. Called before a way is chosen.</summary>
    Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Hands <paramref name="message"/> over; throws when that fails (the service puts the reason in words, <see cref="MailErrors"/>). A
    /// <see cref="MailDeferredException"/> is no failure: the mail waits.
    /// </summary>
    Task SendAsync(MimeMessage message, CancellationToken ct);
}

/// <summary>
/// MatSMTP of the platform: the six <c>MATSMTP_*</c> variables, read once by the host from its configuration (MatPlatform's
/// <c>MatSmtpSettings</c>) and handed to the kernel as this record. With <see cref="Host"/> set every mail goes through MatSMTP.
/// </summary>
/// <param name="Host">The address of MatSMTP; null when it is not set.</param>
/// <param name="Port">Its port.</param>
/// <param name="UserName">The relay user; null for none.</param>
/// <param name="Password">Its password.</param>
/// <param name="FromAddress">The sender address of the app; null for the own <c>mail.fromAddress</c>.</param>
/// <param name="Security">How the connection is secured (<c>none</c>, <c>starttls</c>, <c>tls</c>).</param>
public sealed record PlatformSmtp(string? Host, int Port, string? UserName, string? Password, string? FromAddress, MailSecurity Security)
{
    /// <summary>MatSMTP is not set.</summary>
    public static PlatformSmtp None { get; } = new(null, 2025, null, null, null, MailSecurity.None);

    /// <summary>Whether MatSMTP decides the way.</summary>
    public bool IsSet => !string.IsNullOrWhiteSpace(Host);

    /// <summary>Server and port for a sentence (<c>matsmtp:2025</c>), never the password.</summary>
    public string Where => $"{Host}:{Port}";
}

/// <summary>The way through MatSMTP (<see cref="PlatformSmtp"/>); the sender is <c>MATSMTP_FROM</c>, else the own <c>mail.fromAddress</c>.</summary>
public sealed class MatSmtpTransport(PlatformSmtp platform, IKernelSettings settings) : IMailTransport
{
    public MailWay Way => MailWay.MatSmtp;

    public bool IsAvailable => platform.IsSet;

    public string? FromAddress => platform.FromAddress ?? Clean(settings.Get(MailSettings.FromAddress));

    public Task SendAsync(MimeMessage message, CancellationToken ct) =>
        SmtpDelivery.SendAsync(message, platform.Host!, platform.Port, platform.Security, platform.UserName, platform.Password, ct);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The own SMTP server of the installation (settings <c>mail.*</c>, K-09; the password kept encrypted).</summary>
public sealed class SmtpTransport(IKernelSettings settings) : IMailTransport
{
    public MailWay Way => MailWay.Smtp;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(settings.Get(MailSettings.Host)) && !string.IsNullOrWhiteSpace(settings.Get(MailSettings.FromAddress));

    public string? FromAddress => settings.Get(MailSettings.FromAddress)?.Trim();

    public Task SendAsync(MimeMessage message, CancellationToken ct) => SmtpDelivery.SendAsync(
        message,
        settings.Get(MailSettings.Host)?.Trim() ?? string.Empty,
        settings.GetInt(MailSettings.Port, MailSettings.DefaultPort),
        MailSettings.SecurityOf(settings.Get(MailSettings.Security)),
        settings.Get(MailSettings.UserName),
        settings.Get(MailSettings.Password),
        ct);
}

/// <summary>One mail to an SMTP server with MailKit (port of MatBill's <c>DeliverAsync</c>): 30 seconds, sign in when a user is set.</summary>
public static class SmtpDelivery
{
    /// <summary>The time limit of one conversation with the server.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>Connects, signs in, sends and says goodbye.</summary>
    public static async Task SendAsync(MimeMessage message, string host, int port, MailSecurity security, string? userName, string? password, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        await client.ConnectAsync(host, port, Options(security), ct);
        if (!string.IsNullOrWhiteSpace(userName))
        {
            await client.AuthenticateAsync(userName.Trim(), password ?? string.Empty, ct);
        }

        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }

    /// <summary>MailKit's way of securing the connection.</summary>
    public static SecureSocketOptions Options(MailSecurity security) => security switch
    {
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        MailSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        MailSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.Auto,
    };
}
