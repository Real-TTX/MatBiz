using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Sample;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Modules;

/// <summary>The lock of the modules (port of <c>A_module_switched_off_answers_404_and_comes_back</c>) and the API of switching.</summary>
public sealed class GuardTests
{
    [DatabaseFact]
    public async Task A_module_switched_off_answers_404_and_comes_back()
    {
        await using var app = BizFactory.With(services => services.AddSingleton<IStartupFilter, ModulesApiEndpoints>());
        var company = await app.CreateCompanyAsync("Sperre");
        var admin = app.ClientAs(TestActors.Admin(company.Id));

        await admin.AssertPageAsync("/sample");
        Assert.Empty(await admin.GetJsonAsync<List<SampleNoteDto>>("/api/apps/v1/sample/notes"));

        using (var off = await admin.PostJsonAsync("/api/apps/v1/modules/sample/disable", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            Assert.False((await off.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("isOn").GetBoolean());
        }

        using (var page = await admin.GetAsync(new Uri("/sample/Edit", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        }

        using (var api = await admin.GetAsync(new Uri("/api/apps/v1/sample/notes", UriKind.Relative)))
        {
            Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
            var problem = await api.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(("module_off", "sample"), (problem.GetProperty("code").GetString(), problem.GetProperty("module").GetString()));
        }

        // another company is not touched
        var other = await app.CreateCompanyAsync("Andere");
        await app.ClientAs(TestActors.Admin(other.Id)).AssertPageAsync("/sample");

        using (var on = await admin.PostJsonAsync("/api/apps/v1/modules/sample/enable", new ModuleEnableInput(WithRequirements: false)))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        await admin.AssertPageAsync("/sample");
        Assert.Empty(await admin.GetJsonAsync<List<SampleNoteDto>>("/api/apps/v1/sample/notes"));
    }

    [DatabaseFact]
    public async Task The_api_lists_for_every_member_and_switches_only_with_the_right()
    {
        await using var app = BizFactory.With(services => services.AddSingleton<IStartupFilter, ModulesApiEndpoints>());
        var company = await app.CreateCompanyAsync("Liste");
        var member = app.ClientAs(TestActors.Person(company.Id));

        var list = await member.GetJsonAsync<List<JsonElement>>("/api/apps/v1/modules");
        var sample = Assert.Single(list);
        Assert.Equal(("sample", "Beispielmodul", true), (sample.GetProperty("id").GetString(), sample.GetProperty("name").GetString(), sample.GetProperty("isOn").GetBoolean()));

        using (var forbidden = await member.PostJsonAsync("/api/apps/v1/modules/sample/disable", new { }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.ModulesManage));
        using (var unknown = await manager.PostJsonAsync("/api/apps/v1/modules/nothing/enable", new ModuleEnableInput(true)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal("module_unknown", (await unknown.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        using var off = await manager.PostJsonAsync("/api/apps/v1/modules/sample/disable", new { });
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
    }

    /// <summary>Mounts <see cref="ModulesApi"/> in front of the app, as K-16 will in its group.</summary>
    private sealed class ModulesApiEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.MapWhen(
                c => c.Request.Path.StartsWithSegments("/api/apps/v1/modules", StringComparison.Ordinal),
                branch =>
                {
                    branch.UseRouting();
                    branch.UseEndpoints(e => ModulesApi.Map(e.MapGroup("/api/apps/v1")));
                });
            next(app);
        };
    }
}
