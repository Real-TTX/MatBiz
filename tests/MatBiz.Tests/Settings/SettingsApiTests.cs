using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Rights;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Settings;

/// <summary>The endpoints of <see cref="SettingsApi"/> (mounted by <see cref="SettingsFactory"/> as K-16 will in the product).</summary>
[Collection(SettingsCollection.Name)]
public sealed class SettingsApiTests(SettingsFactory app)
{
    [Fact]
    public void The_api_maps_every_endpoint_of_the_package()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddScoped<SettingsService>(_ => throw new InvalidOperationException());
        using var web = builder.Build();
        SettingsApi.Map(web.MapGroup("/api/apps/v1"));

        var routes = ((IEndpointRouteBuilder)web).DataSources
            .SelectMany(d => d.Endpoints)
            .OfType<RouteEndpoint>()
            .SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(["GET /api/apps/v1/settings", "GET /api/apps/v1/settings/{module}", "PUT /api/apps/v1/settings/{module}"], routes);
    }

    [DatabaseFact]
    public async Task A_client_reads_and_saves_and_an_old_revision_is_a_conflict()
    {
        var (_, manager) = await app.CompanyAsync("Api");
        using var client = app.ClientAs(manager);

        var modules = await client.GetJsonAsync<List<SettingsModuleDto>>("/api/apps/v1/settings");
        Assert.Contains(modules, m => m is { Id: "kernel", Company: true, Global: false });
        Assert.Contains(modules, m => m is { Id: ModuleIds.Sample, Company: true, Global: false });

        var form = await client.GetJsonAsync<SettingsFormDto>("/api/apps/v1/settings/sample?level=company");
        using (var saved = await client.PutAsJsonAsync(
                   new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative),
                   new SettingsInput(new Dictionary<string, string?> { [SampleModule.Layout] = "table" }, null, form.Revision),
                   PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            var after = await saved.Content.ReadFromJsonAsync<SettingsFormDto>(PageKit.Json);
            Assert.Equal("table", after!.Values.Single(v => v.Key == SampleModule.Layout).Value);
            Assert.True(after.Revision > form.Revision);
        }

        // the revision it read before is old now
        using (var stale = await client.PutAsJsonAsync(
                   new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative),
                   new SettingsInput(new Dictionary<string, string?> { [SampleModule.Layout] = "cards" }, null, form.Revision),
                   PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            Assert.Equal("conflict", await CodeAsync(stale));
        }

        // a wrong value: 400 with the errors by key
        using (var wrong = await client.PutAsJsonAsync(
                   new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative),
                   new SettingsInput(new Dictionary<string, string?> { [SampleModule.Layout] = "grid", ["sample.nothing"] = "x" }),
                   PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
            using var problem = JsonDocument.Parse(await wrong.Content.ReadAsStringAsync());
            var errors = problem.RootElement.GetProperty("errors");
            Assert.Equal(SettingRules.NotOption, errors.GetProperty(SampleModule.Layout).GetProperty("textKey").GetString());
            Assert.Equal(SettingRules.Unknown, errors.GetProperty("sample.nothing").GetProperty("textKey").GetString());
        }
    }

    [DatabaseFact]
    public async Task Without_the_right_403_and_for_a_module_that_is_off_404_module_off()
    {
        var (company, _) = await app.CompanyAsync("Rechte");
        var input = new SettingsInput(new Dictionary<string, string?> { [SampleModule.Layout] = "table" });

        // a person without kernel.settings.manage, and a manager on the level of the installation
        using (var reader = app.ClientAs(TestActors.Person(company.Id, KernelRights.AuditRead)))
        using (var put = await reader.PutAsJsonAsync(new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative), input, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
            Assert.Equal("forbidden", await CodeAsync(put));
        }

        using (var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.SettingsManage)))
        using (var global = await manager.PutAsJsonAsync(new Uri("/api/apps/v1/settings/sample?level=global", UriKind.Relative), input, PageKit.Json))
        {
            Assert.Equal(HttpStatusCode.Forbidden, global.StatusCode);
        }

        // the module switched off in the company
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));
        using (var manager = app.ClientAs(TestActors.Person(company.Id, KernelRights.SettingsManage)))
        {
            using var off = await manager.PutAsJsonAsync(new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative), input, PageKit.Json);
            Assert.Equal(HttpStatusCode.NotFound, off.StatusCode);
            Assert.Equal("module_off", await CodeAsync(off));

            var modules = await manager.GetJsonAsync<List<SettingsModuleDto>>("/api/apps/v1/settings");
            Assert.DoesNotContain(modules, m => m.Id == ModuleIds.Sample);

            using var unknown = await manager.GetAsync(new Uri("/api/apps/v1/settings/nothing", UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("code").GetString();
    }
}
