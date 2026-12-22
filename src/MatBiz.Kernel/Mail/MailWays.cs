using MatBiz.Contracts.Mail;

namespace MatBiz.Kernel.Mail;

/// <summary>
/// Which way a mail goes (port of MatBill's <c>MailService.WayOf</c>, with MatSMTP first; ARCHITECTURE 8 point 1): with <c>MATSMTP_HOST</c> set
/// always MatSMTP; <see cref="MailRoute.Auto"/> takes the own server when it is set up, else MatCloud when its way is there; a fixed route that
/// is not set up sends nothing.
/// </summary>
public static class MailWays
{
    /// <summary>The way for <paramref name="route"/> with what is set up.</summary>
    /// <param name="route">The route of the settings.</param>
    /// <param name="matSmtpSet">Whether MatSMTP of the platform is set (<c>MATSMTP_HOST</c>).</param>
    /// <param name="smtpConfigured">Whether the own server is set up (server and sender address).</param>
    /// <param name="cloudAvailable">Whether the way through MatCloud is there and connected (C-05).</param>
    public static MailWay WayOf(MailRoute route, bool matSmtpSet, bool smtpConfigured, bool cloudAvailable)
    {
        if (matSmtpSet)
        {
            return MailWay.MatSmtp;
        }

        return route switch
        {
            MailRoute.MatSmtp => MailWay.None,
            MailRoute.Smtp => smtpConfigured ? MailWay.Smtp : MailWay.None,
            MailRoute.MatCloud => cloudAvailable ? MailWay.MatCloud : MailWay.None,
            _ => smtpConfigured ? MailWay.Smtp : cloudAvailable ? MailWay.MatCloud : MailWay.None,
        };
    }
}
