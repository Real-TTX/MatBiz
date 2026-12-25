using MatBiz.Contracts;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Sample;
using MatBiz.Tests.Companies;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Rights;

/// <summary>The roles of a company (K-04): the three default roles, their rights by level, differences as rows, what cannot be deleted.</summary>
[Collection(AppCollection.Name)]
public sealed class RoleTests(BizFactory app)
{
    [DatabaseFact]
    public async Task A_new_company_has_the_three_standard_roles()
    {
        var company = await app.CreateCompanyAsync("Rollen " + CompanyTests.Tag());
        var roles = await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).ListAsync());
        Assert.Equal([RoleRules.Viewer, RoleRules.Staff, RoleRules.Manager], roles.Select(r => r.Key));
        Assert.Equal(["Lesen", "Mitarbeit", "Leitung"], roles.Select(r => r.Name));
        Assert.All(roles, r => Assert.True(r.IsStandard));
        Assert.Equal([RightLevel.Viewer, RightLevel.Staff, RightLevel.Manager], roles.Select(r => r.Level!.Value));

        // a company that lacks one (an older database) gets it back at the start
        await app.AsAsync(TestActors.System(company.Id), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            db.Remove(await db.Set<Role>().FirstAsync(r => r.Key == RoleRules.Viewer));
            await db.SaveChangesAsync();
        });
        Assert.DoesNotContain(await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).ListAsync()), r => r.Key == RoleRules.Viewer);
        await app.Services.GetRequiredService<RoleStartup>().PrepareAsync();
        Assert.Equal(3, (await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).ListAsync())).Count);
    }

    [Fact]
    public void A_right_brings_along_what_it_includes_and_nothing_that_is_gone()
    {
        RightDefinition Right(string key, params string[] includes) => new(key, "x", RightLevel.Manager, null, "sample") { Includes = includes };
        var catalog = new[] { Right("a.read"), Right("a.write", "a.read", "b.read"), Right("a.all", "a.write", "a.all"), Right("a.book") };
        Assert.Equal(["a.read", "a.write"], RoleRules.WithIncluded(["a.write"], catalog).Order(StringComparer.Ordinal));
        Assert.Equal(["a.all", "a.read", "a.write"], RoleRules.WithIncluded(["a.all"], catalog).Order(StringComparer.Ordinal));
        Assert.Equal(["a.book"], RoleRules.WithIncluded(["a.book"], catalog));
        Assert.Empty(RoleRules.WithIncluded([], catalog));
    }

    [DatabaseFact]
    public async Task A_standard_role_has_every_right_up_to_its_level()
    {
        var company = await app.CreateCompanyAsync("Stufen " + CompanyTests.Tag());
        var roles = await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).ListAsync());
        var catalog = app.Services.GetRequiredService<IModules>().RightsOf(company.Id);
        foreach (var role in roles)
        {
            Assert.Equal(catalog.Where(r => r.Level <= role.Level).Select(r => r.Key).Order(StringComparer.Ordinal), role.Rights);
        }

        var viewer = roles.Single(r => r.Key == RoleRules.Viewer).Rights;
        var staff = roles.Single(r => r.Key == RoleRules.Staff).Rights;
        var manager = roles.Single(r => r.Key == RoleRules.Manager).Rights;
        Assert.Contains(SampleModule.NotesRead, viewer);
        Assert.DoesNotContain(SampleModule.NotesWrite, viewer);
        Assert.Contains(SampleModule.NotesWrite, staff);
        Assert.DoesNotContain(KernelRights.RolesManage, staff);
        Assert.Contains(KernelRights.RolesManage, manager);
        Assert.Contains(KernelRights.ApiKeysManage, manager);

        // a custom role starts without any right
        var own = await app.AsAsync(TestActors.Admin(company.Id), sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Lager" }, null));
        Assert.Equal(("lager", false, (RightLevel?)null), (own.Key, own.IsStandard, own.Level));
        Assert.Empty(own.Rights);
    }

    [DatabaseFact]
    public async Task A_change_that_equals_the_default_leaves_no_row()
    {
        var company = await app.CreateCompanyAsync("Zeilen " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var staff = await RightsKit.RoleAsync(app, company.Id, RoleRules.Staff);

        // taking a right is one row; the matrix marks it as changed
        var taken = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [.. staff.Rights.Where(r => r != SampleModule.NotesRead)], staff.Revision));
        Assert.DoesNotContain(SampleModule.NotesRead, taken.Rights);
        Assert.Equal(staff.Revision + 1, taken.Revision);
        Assert.Equal([(SampleModule.NotesRead, false)], await RowsAsync(company.Id, staff.Id));
        var matrix = await app.AsAsync(admin, sp => RightsKit.Roles(sp).MatrixAsync());
        var column = matrix.Roles.ToList().FindIndex(r => r.Id == staff.Id);
        var cell = matrix.Groups.SelectMany(g => g.Rows).Single(r => r.Right.Key == SampleModule.NotesRead).Cells[column];
        Assert.Equal((false, false), (cell.Granted, cell.IsDefault));

        // giving it back equals the default: no row any more
        var back = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [.. taken.Rights, SampleModule.NotesRead], taken.Revision));
        Assert.Equal(staff.Rights, back.Rights);
        Assert.Empty(await RowsAsync(company.Id, staff.Id));

        // a change and "back to the default"
        var given = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [.. staff.Rights, KernelRights.AuditRead], null));
        Assert.Equal([(KernelRights.AuditRead, true)], await RowsAsync(company.Id, staff.Id));
        var reset = await app.AsAsync(admin, sp => RightsKit.Roles(sp).ResetAsync(staff.Id));
        Assert.Equal(staff.Rights, reset.Rights);
        Assert.Empty(await RowsAsync(company.Id, staff.Id));

        // an old revision is a conflict, an unknown right is refused, and without the right nothing goes
        await Assert.ThrowsAsync<BizConflictException>(() => app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [], given.Revision - 1)));
        Assert.Equal("unknown_right", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, ["nothing.at.all"], null)))).Code);
        Assert.Equal("forbidden", (await Assert.ThrowsAnyAsync<BizException>(() =>
            app.AsAsync(TestActors.Person(company.Id), sp => RightsKit.Roles(sp).SetRightsAsync(staff.Id, [], null)))).Code);

        // a role of the company's own: exactly its rows
        var own = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Buchhaltung" }, null));
        await app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(own.Id, [KernelRights.AuditRead], null));
        Assert.Equal([(KernelRights.AuditRead, true)], await RowsAsync(company.Id, own.Id));
        Assert.Equal("role_not_standard", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(admin, sp => RightsKit.Roles(sp).ResetAsync(own.Id)))).Code);
    }

    [DatabaseFact]
    public async Task A_role_with_members_and_a_standard_role_cannot_be_deleted()
    {
        var company = await app.CreateCompanyAsync("Loeschen " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var staff = await RightsKit.RoleAsync(app, company.Id, RoleRules.Staff);
        Assert.Equal("role_standard", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(admin, sp => RightsKit.Roles(sp).DeleteAsync(staff.Id)))).Code);

        await app.AsAsync(admin, sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Lager", Key = "lager" }, null));
        var person = await app.CreatePersonAsync(company.Id, "lager");
        var own = await RightsKit.RoleAsync(app, company.Id, "lager");
        Assert.Equal(1, own.MemberCount);
        Assert.Equal("role_has_members", (await Assert.ThrowsAnyAsync<BizException>(() => app.AsAsync(admin, sp => RightsKit.Roles(sp).DeleteAsync(own.Id)))).Code);

        await app.AsAsync(admin, sp => RightsKit.People(sp).SetRolesAsync(person.PersonId, [staff.Id]));
        await app.AsAsync(admin, sp => RightsKit.Roles(sp).DeleteAsync(own.Id));
        Assert.DoesNotContain(await app.AsAsync(admin, sp => RightsKit.Roles(sp).ListAsync()), r => r.Key == "lager");

        // the key of a deleted role is free again
        var again = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Lager", Key = "lager" }, null));
        Assert.Equal("lager", again.Key);
    }

    [DatabaseFact]
    public async Task Saving_the_name_after_refused_rights_keeps_the_rights_and_shows_the_stored_name()
    {
        var company = await app.CreateCompanyAsync("Formular " + CompanyTests.Tag());
        var admin = TestActors.Admin(company.Id);
        var saved = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SaveAsync(new RoleInput { Name = "Lager", Key = "lager", Description = "Halle 2" }, null));
        var role = await app.AsAsync(admin, sp => RightsKit.Roles(sp).SetRightsAsync(saved.Id, [SampleModule.NotesRead], saved.Revision));
        var client = app.ClientAs(admin);
        var page = $"/Company/Roles/Edit?id={role.Id}";
        const string Rights = "/Company/Roles/Edit?handler=Rights";
        var fields = new Dictionary<string, string> { ["Id"] = role.Id.ToString(), ["Revision"] = role.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        string target;
        using (var refused = await client.PostFormAsync(page, new Dictionary<string, string>(fields) { ["Right"] = "gone.module.read" }, Rights))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, refused.StatusCode);
            var html = await refused.Content.ReadAsStringAsync();
            target = PageKit.TargetOf(html, "id=\"role-form\"", Rights);
            Assert.Contains("value=\"Lager\"", html, StringComparison.Ordinal);
            Assert.Contains("Halle 2", html, StringComparison.Ordinal);
        }

        using (var named = await client.PostFormAsync(page, new Dictionary<string, string>(fields) { ["Name"] = "Lager Nord", ["Description"] = "Halle 2" }, target))
        {
            Assert.Equal(System.Net.HttpStatusCode.Redirect, named.StatusCode);
        }

        var after = (await app.AsAsync(admin, sp => RightsKit.Roles(sp).GetAsync(role.Id)))!;
        Assert.Equal(("Lager Nord", "Halle 2"), (after.Name, after.Description));
        Assert.Equal([SampleModule.NotesRead], after.Rights);
    }

    private Task<List<(string Right, bool Granted)>> RowsAsync(long companyId, Guid roleId) => app.AsAsync(TestActors.System(companyId), async sp =>
    {
        var db = sp.GetRequiredService<KernelDbContext>();
        var role = await db.Set<Role>().SingleAsync(r => r.AppId == roleId);
        var rows = await db.Set<RoleRight>().Where(r => r.RoleId == role.Id).OrderBy(r => r.Right).ToListAsync();
        return rows.Select(r => (r.Right, r.IsGranted)).ToList();
    });
}
