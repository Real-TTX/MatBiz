using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Rights;
using MatBiz.Projects;
using MatBiz.Projects.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Invoicing.InvoicingFactory;

namespace MatBiz.Tests.Projects;

/// <summary>What is there when the module, or the invoices it bills with, are switched off (E-05), and the demo.</summary>
[Collection(ProjectsCollection.Name)]
public sealed class ProjectsModuleTests(ProjectsFactory app)
{
    [DatabaseFact]
    public async Task Module_off_everything_gone_data_stays()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 2m);
        using var client = app.ClientAs(admin);
        var contact = $"/contacts/Details?id={project.ContactId}";
        Assert.Contains("href=\"/projects", await client.TextAsync("/"), StringComparison.Ordinal);
        Assert.Contains("/projects/Contact?id=", await client.TextAsync(contact), StringComparison.Ordinal);
        Assert.Contains(ProjectsModule.ProjectsFeature, await FeaturesAsync(client));

        await SwitchAsync(company, ModuleIds.Projects, false);
        foreach (var page in new[] { "/projects", $"/projects/Details?id={project.Id}", "/projects/Times", "/projects/Times/All", $"/projects/Bill?id={project.Id}", $"/projects/Contact?id={project.ContactId}" })
        {
            using var gone = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }

        Assert.DoesNotContain("href=\"/projects", await client.TextAsync("/"), StringComparison.Ordinal);
        Assert.DoesNotContain("/projects/Contact?id=", await client.TextAsync(contact), StringComparison.Ordinal);
        Assert.DoesNotContain(ProjectsModule.ProjectsFeature, await FeaturesAsync(client));

        await SwitchAsync(company, ModuleIds.Projects, true);
        Assert.Equal(2m, (await app.StoredAsync(admin, project.Id)).BookedHours);
    }

    [DatabaseFact]
    public async Task Invoicing_off_billing_gone_times_go_on()
    {
        var company = await app.ProjectCompanyAsync();
        var admin = TestActors.Admin(company);
        var project = await app.ProjectAsync(admin);
        await app.BookAsync(admin, project.Id, 2m);
        using var client = app.ClientAs(admin);
        var details = $"/projects/Details?id={project.Id}";
        Assert.Contains("tab=billing", await client.TextAsync(details), StringComparison.Ordinal);
        Assert.Contains(ProjectsModule.BillingFeature, await FeaturesAsync(client));
        Assert.Contains(ProjectsModule.Bill, await RightsAsync());

        await app.WhileOffAsync(company, ModuleIds.Invoicing, async () =>
        {
            Assert.DoesNotContain("tab=billing", await client.TextAsync(details), StringComparison.Ordinal);
            Assert.DoesNotContain("data-project-bill", await client.TextAsync(details + "&tab=billing"), StringComparison.Ordinal);
            var features = await FeaturesAsync(client);
            Assert.Contains(ProjectsModule.ProjectsFeature, features);
            Assert.DoesNotContain(ProjectsModule.BillingFeature, features);
            Assert.DoesNotContain(ProjectsModule.Bill, await RightsAsync());
            using var refused = await client.GetAsync(new Uri($"/projects/Bill?id={project.Id}", UriKind.Relative));
            Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
            await app.BookAsync(admin, project.Id, 1m);
            Assert.Contains("Umbau", await client.AssertPageAsync("/projects/Times"), StringComparison.Ordinal);
        });
        Assert.Contains(ProjectsModule.Bill, await RightsAsync());
        Assert.Equal(3m, (await app.StoredAsync(admin, project.Id)).UnbilledHours);

        Task<List<string>> RightsAsync() => app.AsAsync(admin, sp => Task.FromResult(sp.GetRequiredService<IModules>().RightsOf(company).Select(r => r.Key).ToList()));
    }

    [DatabaseFact]
    public async Task The_demo_has_projects_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = await ListAsync();
        Assert.True(first.Count >= 3);
        Assert.Contains(first, p => p.UnbilledHours > 0m && p.UsedPercent > 0);
        await seeder.RunAsync();
        Assert.Equal(first.Select(p => (p.Id, p.Revision, p.BookedHours)), (await ListAsync()).Select(p => (p.Id, p.Revision, p.BookedHours)));

        async Task<IReadOnlyList<ProjectDto>> ListAsync() =>
            (await demo.AsAsync(admin, sp => sp.GetRequiredService<ProjectService>().ListAsync(Contracts.Lists.ListRequest.Default))).Items;
    }

    private static async Task<List<string?>> FeaturesAsync(HttpClient client) =>
        [.. (await client.GetJsonAsync<JsonElement>("/api/apps/v1/me")).GetProperty("features").EnumerateArray().Select(f => f.GetString())];

    private Task SwitchAsync(long company, string module, bool on) => app.AsAsync(TestActors.Admin(company), sp =>
        on ? sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module, withRequirements: true) : sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));
}
