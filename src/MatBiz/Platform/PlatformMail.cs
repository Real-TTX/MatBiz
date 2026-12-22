using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Mail;
using MatPlatform;

namespace MatBiz.Host.Platform;

/// <summary>
/// MatSMTP of the platform for the kernel's mail service (K-20): MatPlatform reads the six <c>MATSMTP_*</c> variables (<see cref="MatSmtpSettings"/>),
/// the kernel gets them as <see cref="PlatformSmtp"/>. Without <c>MATSMTP_HOST</c> MatSMTP stays off.
/// </summary>
public static class PlatformMail
{
    /// <summary>The kernel's picture of MatSMTP from the configuration of the host (read once at the start).</summary>
    public static PlatformSmtp From(IConfiguration configuration) => From(MatSmtpSettings.From(configuration));

    /// <summary>The kernel's picture of <paramref name="settings"/>.</summary>
    public static PlatformSmtp From(MatSmtpSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.IsConfigured
            ? new PlatformSmtp(
                settings.Host,
                settings.Port,
                settings.Username,
                settings.Password,
                settings.FromAddress,
                settings.Tls switch
                {
                    MatSmtpTls.StartTls => MailSecurity.StartTls,
                    MatSmtpTls.Tls => MailSecurity.SslOnConnect,
                    _ => MailSecurity.None,
                })
            : PlatformSmtp.None;
    }
}
