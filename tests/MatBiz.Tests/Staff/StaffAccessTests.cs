using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Staff;
using MatBiz.Domain.Staff;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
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

        // nor does a missing decider give the sick leave away: a vacation somebody approved looks the same
        var vacation = await app.AsAsync(annaActor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(
            null, new AbsenceInput { Kind = AbsenceKind.Vacation, FromDate = monday, ToDate = monday }));
        var (_, bossActor) = await app.PersonAsync(company, "manager");
        await app.AsAsync(bossActor, sp => sp.GetRequiredService<AbsenceService>().DecideAsync(vacation.Id, approve: true));
        var vacationSeen = await app.ClientAs(approver).GetJsonAsync<JsonElement>($"{Api}/absences/{vacation.Id}");
        Assert.Equal("Approved", vacationSeen.GetProperty("status").GetString());
        foreach (var field in new[] { "kind", "decidedBy", "decidedDate" })
        {
            Assert.Equal(approved.GetProperty(field).ValueKind, vacationSeen.GetProperty(field).ValueKind);
        }

        // nor does the revision: sick leave is the only one approved in its first
        Assert.Equal(vacationSeen.GetProperty("revision").GetInt64(), approved.GetProperty("revision").GetInt64());

        var mine = await anna1.GetJsonAsync<JsonElement>($"{Api}/absences/{vacation.Id}");
        Assert.Equal((JsonValueKind.String, JsonValueKind.String), (mine.GetProperty("decidedBy").ValueKind, mine.GetProperty("decidedDate").ValueKind));
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<AbsenceService>().WithdrawAsync(vacation.Id));
        var listed = (await app.ClientAs(approver).GetJsonAsync<JsonElement>($"{Api}/absences")).GetProperty("items");
        Assert.Equal(2, listed.GetArrayLength());
        Assert.All(listed.EnumerateArray(), a => Assert.Equal((JsonValueKind.Null, 0L), (a.GetProperty("kind").ValueKind, a.GetProperty("revision").GetInt64())));
        Assert.DoesNotContain("Grippe", listed.GetRawText(), StringComparison.Ordinal);

        // the readers see the kind and the note
        var reader = TestActors.Person(company.Id, StaffModule.Read) with { PersonId = 999_002 };
        var read = await app.ClientAs(reader).GetJsonAsync<JsonElement>($"{Api}/absences/{benSick.Id}");
        Assert.Equal(("Sick", "Grippe", 1L), (read.GetProperty("kind").GetString(), read.GetProperty("note").GetString(), read.GetProperty("revision").GetInt64()));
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
    public async Task The_audit_log_names_no_sickness_and_no_note()
    {
        var company = await app.CompanyAsync("Personal Protokoll");
        var (person, actor) = await app.PersonAsync(company);
        var employee = await app.EmployeeAsync(company, "Protokoll", person.PersonId);
        var today = await app.AsAsync(actor, sp => sp.GetRequiredService<EmployeeService>().TodayAsync());
        var monday = new DateOnly(2026, 11, 2);
        var sick = await app.AsAsync(actor, sp => sp.GetRequiredService<AbsenceService>().RequestAsync(null, new AbsenceInput { Kind = AbsenceKind.Sick, FromDate = monday, ToDate = monday }));
        await app.AsAsync(actor, sp => sp.GetRequiredService<WorkTimeService>().AddSessionAsync(
            new WorkSessionInput { WorkDate = today.AddDays(-1), Start = new TimeOnly(8, 0), End = new TimeOnly(12, 0), Note = "Arzttermin" }));

        // a row written before the kind was protected still holds it: reading leaves it out
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var kernel = sp.GetRequiredService<KernelDbContext>();
            kernel.Add(new AuditLog
            {
                OccurredDate = app.Clock.GetUtcNow().UtcDateTime, CompanyId = company.Id, Source = "staff", Action = "created", RecordType = StaffModule.AbsenceType, RecordId = sick.Id,
                RootType = StaffModule.EmployeeType, RootId = employee.Id, Changes = """[{"field":"Kind","old":null,"new":"Sick"},{"field":"Days","old":null,"new":"1"}]""",
            });
            return await kernel.SaveChangesAsync();
        });

        var auditor = app.ClientAs(TestActors.Person(company.Id, KernelRights.AuditRead));
        foreach (var url in new[] { "/api/apps/v1/audit?source=staff", $"/api/apps/v1/audit/records/{StaffModule.EmployeeType}/{employee.Id}" })
        {
            var log = (await auditor.GetJsonAsync<JsonElement>(url)).GetRawText();
            Assert.Contains("WorkDate", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Sick", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Kind", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Arzttermin", log, StringComparison.Ordinal);

            // sick leave is approved the moment it is reported: the status would say it too
            Assert.DoesNotContain("Approved", log, StringComparison.Ordinal);
        }

        // who may read the absences sees the status in the log, the kind there nobody
        var reader = app.ClientAs(TestActors.Person(company.Id, KernelRights.AuditRead, StaffModule.Read));
        var whole = (await reader.GetJsonAsync<JsonElement>("/api/apps/v1/audit?source=staff")).GetRawText();
        Assert.Contains("Approved", whole, StringComparison.Ordinal);
        Assert.DoesNotContain("Sick", whole, StringComparison.Ordinal);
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
