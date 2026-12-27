using MatBiz.Domain.Site;

namespace MatBiz.Domain.Tests.Site;

/// <summary>The states of a construction site, what comes next, and the days an invoice bills (E-07).</summary>
public sealed class SiteRulesTests
{
    [Fact]
    public void A_site_goes_one_step_at_a_time()
    {
        Assert.Equal([SiteStatus.Running], SiteRules.NextStatuses(SiteStatus.Planned));
        Assert.Equal([SiteStatus.Accepted, SiteStatus.Planned], SiteRules.NextStatuses(SiteStatus.Running));
        Assert.False(SiteRules.CanFollow(SiteStatus.Planned, SiteStatus.Accepted));
        Assert.False(SiteRules.CanFollow(SiteStatus.Running, SiteStatus.Closed));
        Assert.True(SiteRules.CanFollow(SiteStatus.Closed, SiteStatus.Accepted));
        Assert.All(Enum.GetValues<SiteStatus>(), s => Assert.False(SiteRules.CanFollow(s, s)));
    }

    [Theory]
    [InlineData(SiteStatus.Planned, false, false, false, false, SiteStep.AddOrder)]
    [InlineData(SiteStatus.Planned, true, false, false, false, SiteStep.Start)]
    [InlineData(SiteStatus.Running, true, false, false, false, SiteStep.Measure)]
    [InlineData(SiteStatus.Running, true, false, true, false, SiteStep.BillProgress)]
    [InlineData(SiteStatus.Running, true, true, true, false, SiteStep.IssueInvoice)]
    [InlineData(SiteStatus.Accepted, true, false, true, false, SiteStep.BillFinal)]
    [InlineData(SiteStatus.Accepted, true, false, false, true, SiteStep.Close)]
    [InlineData(SiteStatus.Closed, true, false, true, false, SiteStep.None)]
    public void The_next_step_follows_from_what_is_there(SiteStatus status, bool orders, bool draft, bool unbilled, bool final, SiteStep step) =>
        Assert.Equal(step, SiteRules.NextStep(status, orders, draft, unbilled, final));

    [Fact]
    public void An_invoice_bills_the_days_of_the_work()
    {
        static DateOnly June(int day) => new(2026, 6, day);
        static DateOnly May(int day) => new(2026, 5, day);

        // from the begin of the site to the last sheet, then from the day after the invoice before
        Assert.Equal((May(4), June(10)), SiteRules.Period([June(3), June(10)], null, May(4), null));
        Assert.Equal((June(11), June(20)), SiteRules.Period([June(20)], June(10), May(4), null));

        // without a begin it starts with the first sheet; a sheet of earlier work that came late belongs to it
        Assert.Equal((June(3), June(10)), SiteRules.Period([June(3), June(10)], null, null, null));
        Assert.Equal((June(8), June(20)), SiteRules.Period([June(8), June(20)], June(10), null, null));

        // the final invoice ends with the acceptance, also when it was measured later
        Assert.Equal((June(11), June(18)), SiteRules.Period([June(20)], June(10), May(4), June(18)));
        Assert.Equal((June(18), June(18)), SiteRules.Period([], June(18), null, June(18)));

        // nobody said when: the caller has to ask
        Assert.Null(SiteRules.Period([], June(10), May(4), null));
    }

    [Fact]
    public void Percents_and_days_have_limits()
    {
        Assert.True(SiteRules.IsRetention(0m) && SiteRules.IsRetention(5.25m) && SiteRules.IsProgress(100m));
        Assert.False(SiteRules.IsRetention(100m) || SiteRules.IsRetention(-1m) || SiteRules.IsRetention(1.234m) || SiteRules.IsProgress(100.01m) || SiteRules.IsProgress(-0.01m));
        var today = new DateOnly(2026, 6, 15);
        Assert.True(SiteRules.IsWorkDay(today, today));
        Assert.False(SiteRules.IsWorkDay(today.AddDays(1), today) || SiteRules.IsWorkDay(new DateOnly(1999, 12, 31), today));
    }
}
