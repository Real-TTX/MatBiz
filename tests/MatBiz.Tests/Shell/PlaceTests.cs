using System.Globalization;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Texts;
using MatBiz.Tests.Support;
using MatBiz.Web.Hosting;
using MatBiz.Web.Texts;
using MatUi.Razor;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Shell;

/// <summary>The lists of countries, currencies and time zones of the forms, and the zone of the times on the pages.</summary>
[Collection(AppCollection.Name)]
public sealed class PlaceTests : IDisposable
{
    private readonly BizFactory _app;
    private readonly CultureInfo _before = CultureInfo.CurrentUICulture;

    public PlaceTests(BizFactory app)
    {
        _app = app;
        TextCatalog.AddSource(typeof(MatBizWeb).Assembly);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
    }

    public void Dispose() => CultureInfo.CurrentUICulture = _before;

    [Fact]
    public void Countries_are_chosen_by_name_the_usual_ones_first()
    {
        var countries = PlaceChoices.Countries("DE");
        Assert.Equal(249, countries.Count);
        Assert.Equal([("DE", "Deutschland"), ("AT", "\u00d6sterreich"), ("CH", "Schweiz")], countries.Take(3).Select(c => (c.Value, c.Label)));
        Assert.Equal(countries.Count, countries.Select(c => c.Label).Distinct(StringComparer.Ordinal).Count());

        // the rest by name as a German reads it: Aegypten with its umlaut comes before Albanien, not after Zypern
        Assert.True(IndexOf(countries, "EG") < IndexOf(countries, "AL"));
        Assert.True(IndexOf(countries, "AL") < IndexOf(countries, "CY"));
    }

    [Fact]
    public void A_stored_value_no_list_knows_is_offered_too()
    {
        Assert.Contains(PlaceChoices.Countries("XK"), c => c is { Value: "XK", Label: "XK" });
        Assert.Contains(PlaceChoices.TimeZones("America/Porto_Velho"), c => c is { Value: "America/Porto_Velho", Label: "Porto Velho" });
        Assert.DoesNotContain(PlaceChoices.Currencies(null), c => c.Value.Length != 3);
    }

    [Fact]
    public void Every_time_zone_of_the_list_exists()
    {
        var zones = PlaceChoices.TimeZones("Europe/Berlin");
        Assert.Equal(["Berlin", "Wien", "Z\u00fcrich"], zones.Take(3).Select(z => z.Label));
        Assert.All(zones, z => Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(z.Value, out _), z.Value));
        Assert.Equal(TextCatalog.Keys.Count(k => k.StartsWith("places.Zone.", StringComparison.Ordinal)), zones.Count);
    }

    [DatabaseFact]
    public void Times_on_the_pages_are_in_the_zone_of_the_backup_plans()
    {
        Assert.Equal(_app.Services.GetRequiredService<BackupOptions>().Zone, UiDates.Zone);

        // a plan at half past two in summer runs at 00:30 UTC, and the page says so
        Assert.Contains("02:30", UiDates.Stamp(new DateTime(2026, 7, 1, 0, 30, 0, DateTimeKind.Utc)), StringComparison.Ordinal);
    }

    private static int IndexOf(IReadOnlyList<Choice> choices, string value) => choices.ToList().FindIndex(c => c.Value == value);
}
