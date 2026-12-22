using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Hosting;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.TestBase;

/// <summary>
/// The fixture's clock: every service that asks <see cref="IBizHost.Clock"/> or <see cref="TimeProvider"/> sees the time the test set. An app
/// of its own: a <c>FakeTimeProvider</c> only goes forward, and the shared one should stay at <see cref="BizFactory.Start"/>.
/// </summary>
public sealed class ClockTests
{
    [DatabaseFact]
    public async Task The_fixture_sets_the_time()
    {
        await using var app = new BizFactory();
        Assert.Equal(BizFactory.Start, await NowAsync(app));

        var moment = new DateTimeOffset(2027, 1, 4, 9, 30, 0, TimeSpan.Zero);
        app.Clock.SetUtcNow(moment);
        var seen = await app.InScopeAsync(sp => Task.FromResult(
            (host: sp.GetRequiredService<IBizHost>().Clock.GetUtcNow(), provider: sp.GetRequiredService<TimeProvider>().GetUtcNow())));

        Assert.Equal(moment, seen.host);
        Assert.Equal(moment, seen.provider);

        app.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(moment.AddDays(1), await NowAsync(app));
    }

    [DatabaseFact]
    public async Task The_demo_day_follows_the_clock_in_hamburg()
    {
        await using var app = new BizFactory();

        // 23:30 UTC on the 31st of December is already the 1st of January in Hamburg
        app.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero));
        var context = await app.Services.GetRequiredService<DemoSeeder>().RunAsync();

        Assert.Equal(new DateOnly(2027, 1, 1), context.Today);
    }

    private static Task<DateTimeOffset> NowAsync(BizFactory app) =>
        app.InScopeAsync(sp => Task.FromResult(sp.GetRequiredService<IBizHost>().Clock.GetUtcNow()));
}
