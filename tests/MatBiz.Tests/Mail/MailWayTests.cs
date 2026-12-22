using MatBiz.Contracts.Mail;
using MatBiz.Kernel.Mail;

namespace MatBiz.Tests.Mail;

public sealed class MailWayTests
{
    [Fact]
    public void Auto_prefers_matsmtp_then_the_own_server_then_matcloud()
    {
        Assert.Equal(MailWay.MatSmtp, MailWays.WayOf(MailRoute.Auto, matSmtpSet: true, smtpConfigured: true, cloudAvailable: true));
        Assert.Equal(MailWay.Smtp, MailWays.WayOf(MailRoute.Auto, matSmtpSet: false, smtpConfigured: true, cloudAvailable: true));
        Assert.Equal(MailWay.MatCloud, MailWays.WayOf(MailRoute.Auto, matSmtpSet: false, smtpConfigured: false, cloudAvailable: true));
        Assert.Equal(MailWay.None, MailWays.WayOf(MailRoute.Auto, matSmtpSet: false, smtpConfigured: false, cloudAvailable: false));
    }

    [Fact]
    public void With_matsmtp_set_every_route_goes_through_matsmtp()
    {
        foreach (var route in Enum.GetValues<MailRoute>())
        {
            Assert.Equal(MailWay.MatSmtp, MailWays.WayOf(route, matSmtpSet: true, smtpConfigured: true, cloudAvailable: true));
            Assert.Equal(MailWay.MatSmtp, MailWays.WayOf(route, matSmtpSet: true, smtpConfigured: false, cloudAvailable: false));
        }
    }

    [Fact]
    public void A_fixed_route_that_is_not_set_up_sends_nothing()
    {
        Assert.Equal(MailWay.None, MailWays.WayOf(MailRoute.Smtp, matSmtpSet: false, smtpConfigured: false, cloudAvailable: true));
        Assert.Equal(MailWay.None, MailWays.WayOf(MailRoute.MatCloud, matSmtpSet: false, smtpConfigured: true, cloudAvailable: false));
        Assert.Equal(MailWay.None, MailWays.WayOf(MailRoute.MatSmtp, matSmtpSet: false, smtpConfigured: true, cloudAvailable: true));

        // a fixed route that is set up takes its way, even when another one is there too
        Assert.Equal(MailWay.MatCloud, MailWays.WayOf(MailRoute.MatCloud, matSmtpSet: false, smtpConfigured: true, cloudAvailable: true));
        Assert.Equal(MailWay.Smtp, MailWays.WayOf(MailRoute.Smtp, matSmtpSet: false, smtpConfigured: true, cloudAvailable: true));
    }

    [Fact]
    public void A_stored_route_or_security_that_is_unknown_is_auto()
    {
        Assert.Equal(MailRoute.Auto, MailSettings.RouteOf(null));
        Assert.Equal(MailRoute.Auto, MailSettings.RouteOf("Pigeon"));
        Assert.Equal(MailRoute.Auto, MailSettings.RouteOf("7"));
        Assert.Equal(MailRoute.MatCloud, MailSettings.RouteOf("matcloud"));
        Assert.Equal(MailSecurity.Auto, MailSettings.SecurityOf("smoke"));
        Assert.Equal(MailSecurity.SslOnConnect, MailSettings.SecurityOf("SslOnConnect"));
    }
}
