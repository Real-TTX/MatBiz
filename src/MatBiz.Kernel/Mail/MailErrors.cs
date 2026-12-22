using System.Net.Sockets;
using MailKit.Net.Smtp;
using MailKit.Security;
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
            MailTransportException transport => transport.Message,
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
}
