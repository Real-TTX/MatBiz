using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Staff;
using MatBiz.Staff.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Personnel.StaffKit;

namespace MatBiz.Tests.Personnel;

/// <summary>
/// Who sees what (E-13): with <c>staff.self</c> a person sees only themselves; somebody else's times and absences answer 403; the kind "sick
/// leave" and the notes reach only the person and <c>staff.read</c>.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class StaffAccessTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_person_sees_only_themselves_and_sickness_stays_with_the_readers()
    {
        var company = await app.CompanyAsync("Personal Zugriff");
        var (anna, annaActor) = await app.PersonAsync(company);
        var (ben, benActor) = await app.PersonAsync(company);
        var annaEmployee = await app.EmployeeAsync(company, "Anna", anna.PersonId);
        var benEmployee = await app.EmployeeAsync(company, "Ben", ben.PersonId);
        Assert.True(annaActor.Has(StaffModule.Self) && !annaActor.Has(StaffModule.Read));

        // Ben reports sick leave with a note; Anna enters a time of her own
        var monday = new DateOnly(2026, 11, 2);
        var benSick = await app.AsAsync(benActor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Sick, FromDate = monday, ToDate = monday, Note = "Grippe" }));
        var anna1 = app.ClientAs(annaActor);
        var today = await app.AsAsync(annaActor, sp => sp.GetRequiredService<EmployeeService>().TodayAsync());
        using (var own = await anna1.PostJsonAsync($"{Api}/sessions", new { workDate = today.AddDays(-1), start = "08:00:00", end = "12:00:00" }))
        {
            Assert.Equal(HttpStatusCode.Created, own.StatusCode);
        }

        // Anna: herself yes, Ben no
        Assert.Equal(annaEmployee.Id, (await anna1.GetJsonAsync<JsonElement>($"{Api}/me")).GetProperty("employee").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await anna1.GetAsync(new Uri($"{Api}/employees/{annaEmployee.Id}/sessions", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/employees", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/employees/{benEmployee.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/employees/{benEmployee.Id}/sessions", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/employees/{benEmployee.Id}/years/2026", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/absences/{benSick.Id}", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri($"{Api}/calendar/2026/11", UriKind.Relative))).StatusCode);
        using (var foreign = await anna1.PostJsonAsync($"{Api}/employees/{benEmployee.Id}/sessions", new { workDate = today.AddDays(-1), start = "08:00:00", end = "12:00:00" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        }

        Assert.Equal(0, (await anna1.GetJsonAsync<JsonElement>($"{Api}/absences")).GetProperty("total").GetInt32());

        // Ben sees his own sick leave with its note
        var benOwn = await app.ClientAs(benActor).GetJsonAsync<JsonElement>($"{Api}/absences/{benSick.Id}");
        Assert.Equal(("Sick", "Grippe"), (benOwn.GetProperty("kind").GetString(), benOwn.GetProperty("note").GetString()));

        // one who only approves sees Ben absent, but not why
        var approver = TestActors.Person(company.Id, StaffModule.Approve) with { PersonId = 999_001 };
        var approved = await app.ClientAs(approver).GetJsonAsync<JsonElement>($"{Api}/absences/{benSick.Id}");
        Assert.Equal(JsonValueKind.Null, approved.GetProperty("kind").ValueKind);
        Assert.Equal(JsonValueKind.Null, approved.GetProperty("note").ValueKind);
        var listed = (await app.ClientAs(approver).GetJsonAsync<JsonElement>($"{Api}/absences")).GetProperty("items");
        Assert.All(listed.EnumerateArray(), a => Assert.Equal(JsonValueKind.Null, a.GetProperty("kind").ValueKind));
        Assert.DoesNotContain("Grippe", listed.GetRawText(), StringComparison.Ordinal);

        // the readers see the kind and the note
        var reader = TestActors.Person(company.Id, StaffModule.Read) with { PersonId = 999_002 };
        var read = await app.ClientAs(reader).GetJsonAsync<JsonElement>($"{Api}/absences/{benSick.Id}");
        Assert.Equal(("Sick", "Grippe"), (read.GetProperty("kind").GetString(), read.GetProperty("note").GetString()));
        var calendar = await app.ClientAs(reader).GetJsonAsync<JsonElement>($"{Api}/calendar/2026/11");
        Assert.Contains(calendar.GetProperty("rows").EnumerateArray(), r => r.GetProperty("cells").GetArrayLength() == 1);

        Assert.Equal(HttpStatusCode.OK, (await app.ClientAs(reader).GetAsync(new Uri($"{Api}/years/2026", UriKind.Relative))).StatusCode);

        // the tile says only how many are absent on the day of Ben's sick leave
        var tile = await app.AsAsync(reader, sp => new StaffTile(sp.GetRequiredService<MatBiz.Staff.Data.StaffDbContext>())
            .LoadAsync(new MatBiz.Kernel.Home.TileContext(MatBiz.Contracts.Home.HomePeriod.Month, monday, monday, monday), default));
        Assert.Equal(1m, tile!.Kpi!.RawValue);
        Assert.DoesNotContain("Krank", System.Text.Json.JsonSerializer.Serialize(tile), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_pages_follow_the_rights()
    {
        var company = await app.CompanyAsync("Personal Seiten");
        var (anna, annaActor) = await app.PersonAsync(company);
        var annaEmployee = await app.EmployeeAsync(company, "Annaseite", anna.PersonId);
        var anna1 = app.ClientAs(annaActor);

        var mine = await anna1.AssertPageAsync("/staff", "Meine Zeit");
        Assert.Contains("id=\"staff-clock-in\"", mine, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri("/staff/Employees", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri("/staff/Absences", UriKind.Relative))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await anna1.GetAsync(new Uri(MatBiz.Web.Areas.Staff.StaffPaths.Details(annaEmployee.Id), UriKind.Relative))).StatusCode);
        await anna1.AssertPageAsync("/staff/Absences/Edit", "Abwesenheit beantragen");

        var admin = app.ClientAs(TestActors.Admin(company.Id));
        foreach (var page in new[]
                 {
                     "/staff/Employees", "/staff/Employees/Edit", MatBiz.Web.Areas.Staff.StaffPaths.Details(annaEmployee.Id),
                     MatBiz.Web.Areas.Staff.StaffPaths.Details(annaEmployee.Id, "absences"), MatBiz.Web.Areas.Staff.StaffPaths.Details(annaEmployee.Id, "year"),
                     MatBiz.Web.Areas.Staff.StaffPaths.EditEmployee(annaEmployee.Id), "/staff/Absences", "/staff/Absences?view=calendar",
                     "/staff/Absences?view=year", "/staff/Holidays", "/staff",
                 })
        {
            await admin.AssertPageAsync(page);
        }
    }
}
