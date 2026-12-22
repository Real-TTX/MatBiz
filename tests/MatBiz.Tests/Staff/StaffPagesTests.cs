using System.Globalization;
using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Home;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Staff.Data;
using MatBiz.Tests.Support;
using MatBiz.Web.Areas.Staff;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Personnel;

/// <summary>What the pages of the staff look like: days and hours in the language of the page, the month of the absences, the words of the tile.</summary>
[Collection(AppCollection.Name)]
public sealed class StaffPagesTests(BizFactory app) : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentUICulture;

    public void Dispose() => CultureInfo.CurrentUICulture = _before;

    [Fact]
    public void Days_and_hours_follow_the_language_of_the_page()
    {
        // the culture of the thread stays invariant, as in the app
        var day = new DateOnly(2027, 1, 11);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        Assert.Equal(("11.01.2027", "Mo, 11.01.2027", "Januar 2027"), (StaffPaths.Day(day), StaffPaths.DayLong(day), StaffPaths.Month(day)));
        Assert.Equal("11.01.2027 \u2013 13.01.2027", StaffPaths.Span(day, day.AddDays(2)));
        Assert.Equal(("7,50", "+1,25", "2,5"), (StaffPaths.Hours(7.5m), StaffPaths.Hours(1.25m, sign: true), StaffPaths.Days(2.5m)));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.Equal(("11/01/2027", "Mon, 11/01/2027", "January 2027"), (StaffPaths.Day(day), StaffPaths.DayLong(day), StaffPaths.Month(day)));
        Assert.Equal(("7.50", "2.5"), (StaffPaths.Hours(7.5m), StaffPaths.Days(2.5m)));

        // the fields of a form stay as the browser reads them
        Assert.Equal("2027-01-11", StaffPaths.DateValue(day));
    }

    [DatabaseFact]
    public async Task The_calendar_shows_the_whole_month_with_its_absences_and_holidays()
    {
        var company = await app.CompanyAsync("Personal Kalender");
        var employee = await app.EmployeeAsync(company, "Kalender");
        var actor = TestActors.Admin(company.Id);
        await app.AsAsync(actor, sp => sp.GetRequiredService<HolidayService>().SaveAsync(new HolidayInput { Date = new DateOnly(2027, 1, 1), Name = "Neujahr" }));
        var asked = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            employee.Id, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = new DateOnly(2027, 1, 27), ToDate = new DateOnly(2027, 2, 2) }));
        var client = app.ClientAs(actor);

        // the weeks of the month from Monday to Sunday, the entries in the page; the page has no table of days any more
        var page = await client.AssertPageAsync("/staff/Absences?view=calendar&month=2027-01", "Abwesenheiten");
        Assert.Contains("id=\"staff-calendar\"", page, StringComparison.Ordinal);
        Assert.Contains("data-date=\"2027-01-01\"", page, StringComparison.Ordinal);
        Assert.Contains("data-from=\"2026-12-28\" data-to=\"2027-01-31\"", page, StringComparison.Ordinal);
        Assert.Contains("Neujahr", page, StringComparison.Ordinal);
        Assert.Contains(StaffPaths.Absence(asked.Id), page, StringComparison.Ordinal);
        Assert.Contains("/js/staff.js", page, StringComparison.Ordinal);

        // another month comes as data: the same vacation reaches into February, the holiday does not
        var february = await client.GetJsonAsync<JsonElement>("/staff/Absences?handler=Entries&from=2027-02-01&to=2027-02-28");
        var entry = Assert.Single(february.EnumerateArray());
        Assert.Equal(("Test Kalender \u00b7 Urlaub", "2027-01-27", "2027-02-02", "warn", "Beantragt"), (Text("title"), Text("start"), Text("end"), Text("tone"), Text("status")));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(client, "/staff/Absences?handler=Entries&from=2027-01-01&to=2027-12-31"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(client, "/staff/Absences?handler=Entries&from=2027-02-01&to=2027-01-01"));

        // who only decides requests sees no calendar and gets no entries
        var approver = app.ClientAs(TestActors.Person(company.Id, StaffModule.Approve) with { PersonId = 999_011 });
        Assert.DoesNotContain("id=\"staff-calendar\"", await approver.AssertPageAsync("/staff/Absences?view=calendar"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(approver, "/staff/Absences?handler=Entries&from=2027-01-01&to=2027-01-31"));

        string? Text(string name) => entry.GetProperty(name).GetString();
    }

    [DatabaseFact]
    public async Task The_tile_says_the_open_requests_once_and_one_as_one()
    {
        var company = await app.CompanyAsync("Personal Kachel");
        var employee = await app.EmployeeAsync(company, "Kachel");
        var actor = TestActors.Admin(company.Id);
        Assert.Equal((null, "keine offenen Antr\u00e4ge"), await WordsAsync());

        await AskAsync(new DateOnly(2027, 3, 1));
        Assert.Equal(("1 offener Antrag", null), await WordsAsync());

        await AskAsync(new DateOnly(2027, 3, 8));
        Assert.Equal(("2 offene Antr\u00e4ge", null), await WordsAsync());

        Task AskAsync(DateOnly day) => app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            employee.Id, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = day, ToDate = day }));

        async Task<(string? Pill, string? Note)> WordsAsync()
        {
            var today = new DateOnly(2027, 3, 1);
            var tile = await app.AsAsync(actor, sp => new StaffTile(sp.GetRequiredService<StaffDbContext>()).LoadAsync(new TileContext(HomePeriod.Month, today, today, today), default));
            return (tile!.Kpi!.Pill, tile.Kpi.Note);
        }
    }

    [DatabaseFact]
    public async Task A_person_without_the_list_goes_back_to_their_own_time()
    {
        var company = await app.CompanyAsync("Personal Weg");
        var (anna, actor) = await app.PersonAsync(company);
        await app.EmployeeAsync(company, "Weg", anna.PersonId);

        var own = await app.ClientAs(actor).AssertPageAsync("/staff/Absences/Edit", "Abwesenheit beantragen");
        Assert.DoesNotContain("href=\"/staff/Absences\"", own, StringComparison.Ordinal);
        Assert.Contains("href=\"/staff/Absences\"", await app.ClientAs(TestActors.Admin(company.Id)).AssertPageAsync("/staff/Absences/Edit"), StringComparison.Ordinal);
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));
        return response.StatusCode;
    }
}
