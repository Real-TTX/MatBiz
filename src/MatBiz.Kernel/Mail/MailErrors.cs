using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
using MatBiz.Contracts;
using MatBiz.Kernel.Texts;
using MimeKit;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// Why a mail did not go out, in words a person can act on, not a stack trace (port of MatBill's <c>MailService.Describe</c>). A transport
/// of another way (MatCloud, C-05) throws <see cref="MailTransportException"/> with its own sentence.
/// </summary>
public static class MailErrors
{
    /// <summary>The longest reason the log keeps.</summary>
    public const int Length = 500;

    /// <summary>The reason of <paramref name="ex"/> in <paramref name="language"/>, at most <see cref="Length"/> characters.</summary>
    public static string Describe(Exception ex, string language)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var text = ex switch
        {
            MailTransportException { InnerException: BizException reason } => Words(reason, language),
            MailDeferredException { InnerException: BizException reason } => Words(reason, language),
            BizException reason => Words(reason, language),
            MailTransportException or MailDeferredException => ex.Message,
            AuthenticationException => Text.In(language, "mail.Error.AuthFailed"),
            SmtpCommandException smtp => Text.In(language, "mail.Error.Refused", smtp.Message),
            SmtpProtocolException => Text.In(language, "mail.Error.Unexpected"),
            SocketException => Text.In(language, "mail.Error.Unreachable"),
            SslHandshakeException => Text.In(language, "mail.Error.TlsFailed"),
            ParseException => Text.In(language, "mail.Error.BadAddress"),
            TimeoutException or OperationCanceledException => Text.In(language, "mail.Error.Timeout"),
            _ => Text.In(language, "mail.Error.Other", ex.Message),
        };
        return text.Length > Length ? text[..Length] : text;
    }

    /// <summary>
    /// Why a check of a mail server failed (C-10) as a key of the text catalogue, one sentence that says what to look at: never the words of the server,
    /// which may name a user.
    /// </summary>
    public static string KeyOf(Exception ex) => ex switch
    {
        AuthenticationException => "mail.Error.AuthFailed",
        SslHandshakeException => "mail.Error.TlsFailed",
        SocketException => "mail.Error.Unreachable",
        TimeoutException or OperationCanceledException => "mail.Error.Timeout",

        // a command was refused, or the server offers no STARTTLS or no sign-in at all
        SmtpCommandException or NotSupportedException => "mail.Error.NotAccepted",
        _ => "mail.Error.Unexpected",
    };

    private static string Words(BizException reason, string language) => Text.In(language, reason.TextKey, [.. reason.Args]);
}

/// <summary>A way said no with a sentence for people (MatCloud: "the limit of 200 mails a day is reached").</summary>
public sealed class MailTransportException : Exception
{
    public MailTransportException()
    {
    }

    public MailTransportException(string message)
        : base(message)
    {
    }

    public MailTransportException(string message, Exception inner)
        : base(message, inner)
    {
    }

    /// <summary>The reason as a text of the catalogue: the log of the company gets it in its language.</summary>
    public MailTransportException(BizException reason)
        : base(reason?.Code, reason)
    {
    }

    /// <summary>
    /// Trying again by itself is no use or a danger (C-05): the mail never fits, or it may have gone out already. It stays failed at once; a person
    /// can still send it again.
    /// </summary>
    public bool IsFinal { get; init; }

    /// <summary>Nobody can say whether the mail went out (C-05): its event says so (V-10), and who sent it for a purpose does not send it once more by itself.</summary>
    public bool MayHaveArrived { get; init; }
}

/// <summary>
/// A way takes no mail for a while (C-05: the daily limit of MatCloud is reached): no failed attempt, the mail waits until <see cref="Until"/>, and no
/// other mail goes over this way in the same pass.
/// </summary>
public sealed class MailDeferredException : Exception
{
    public MailDeferredException(DateTimeOffset until, string message)
        : base(message) => Until = until;

    /// <summary>The reason as a text of the catalogue: the log of the company gets it in its language.</summary>
    public MailDeferredException(DateTimeOffset until, BizException reason)
        : base(reason?.Code, reason) => Until = until;

    /// <summary>When the way may be tried again.</summary>
    public DateTimeOffset Until { get; }
}
