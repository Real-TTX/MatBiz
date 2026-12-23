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

    /// <summary>
    /// What the route makes of what is there without MatSMTP, written out (C-05): nothing set up, only MatCloud, only the own server, both. Every
    /// combination with MatSMTP set and with the three things that make MatCloud available (connected, switched on, not known to send nothing) is run.
    /// </summary>
    [Theory]
    [InlineData(MailRoute.Auto, MailWay.None, MailWay.MatCloud, MailWay.Smtp, MailWay.Smtp)]
    [InlineData(MailRoute.MatSmtp, MailWay.None, MailWay.None, MailWay.None, MailWay.None)]
    [InlineData(MailRoute.Smtp, MailWay.None, MailWay.None, MailWay.Smtp, MailWay.Smtp)]
    [InlineData(MailRoute.MatCloud, MailWay.None, MailWay.MatCloud, MailWay.None, MailWay.MatCloud)]
    public void The_way_follows_the_route_matsmtp_the_own_server_and_the_cloud(MailRoute route, MailWay nothing, MailWay onlyCloud, MailWay onlyOwn, MailWay both)
    {
        bool[] either = [false, true];
        bool?[] offers = [null, false, true];
        var seen = 0;
        foreach (var matSmtp in either)
        {
            foreach (var own in either)
            {
                foreach (var connected in either)
                {
                    foreach (var offered in offers)
                    {
                        foreach (var useCloud in either)
                        {
                            var cloud = (connected, offered, useCloud) is (true, null or true, true);
                            var expected = matSmtp ? MailWay.MatSmtp : (own, cloud) switch
                            {
                                (false, false) => nothing,
                                (false, true) => onlyCloud,
                                (true, false) => onlyOwn,
                                (true, true) => both,
                            };
                            var way = MailWays.WayOf(route, matSmtp, own, MailWays.CloudAvailable(connected, offered, useCloud));
                            Assert.True(expected == way, $"{route}, MatSMTP {matSmtp}, own {own}, connected {connected}, offered {offered}, switch {useCloud}: {way} instead of {expected}");
                            seen++;
                        }
                    }
                }
            }
        }

        Assert.Equal(48, seen);
    }

    [Fact]
    public void The_table_of_ways_knows_every_route() => Assert.Equal(4, Enum.GetValues<MailRoute>().Length);

    [Fact]
    public void MatCloud_is_a_way_while_connected_switched_on_and_not_known_to_send_nothing()
    {
        Assert.True(MailWays.CloudAvailable(connected: true, offered: true, useCloud: true));

        // nobody asked yet: the mail itself finds out
        Assert.True(MailWays.CloudAvailable(connected: true, offered: null, useCloud: true));
        Assert.False(MailWays.CloudAvailable(connected: true, offered: false, useCloud: true));
        Assert.False(MailWays.CloudAvailable(connected: true, offered: true, useCloud: false));
        Assert.False(MailWays.CloudAvailable(connected: false, offered: true, useCloud: true));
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
