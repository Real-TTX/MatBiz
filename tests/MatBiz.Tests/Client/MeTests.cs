using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Client;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Modules;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Client;

/// <summary><c>GET me</c> (K-16) with a real key of a device, in the company of <c>X-MatBiz-Company</c>.</summary>
[Collection(ClientCollection.Name)]
public sealed class MeTests(ClientFactory app)
{
    [DatabaseFact]
    public async Task Me_names_only_modules_that_are_on_and_allowed()
    {
        var company = await app.CreateCompanyAsync("Module");
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync("beta", withRequirements: true));
        var viewer = await app.CreatePersonAsync(company.Id, "viewer");
        var staff = await app.CreatePersonAsync(company.Id, "staff");

        var seen = await MeAsync(viewer, company.AppId);
        Assert.Contains("alpha", Modules(seen));
        Assert.DoesNotContain("beta", Modules(seen));
        Assert.Contains(AlphaModule.Read, Strings(seen, "rights"));
        Assert.DoesNotContain(BetaModule.Write, Strings(seen, "rights"));
        Assert.Contains("alpha.basic", Strings(seen, "features"));
        Assert.DoesNotContain("beta.extra", Strings(seen, "features"));

        var full = await MeAsync(staff, company.AppId);
        Assert.Contains("beta", Modules(full));
        Assert.Contains("beta.extra", Strings(full, "features"));
        Assert.Equal(company.AppId, full.GetProperty("company").GetProperty("id").GetGuid());
        Assert.Equal("Module", full.GetProperty("company").GetProperty("name").GetString());
        Assert.Equal("DE", full.GetProperty("company").GetProperty("country").GetString());
        Assert.Equal("EUR", full.GetProperty("company").GetProperty("currency").GetString());
        Assert.Equal("MatBiz", full.GetProperty("server").GetProperty("name").GetString());
        var alpha = full.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("id").GetString() == "alpha");
        Assert.Equal(("operations", "layers"), (alpha.GetProperty("area").GetString(), alpha.GetProperty("icon").GetString()));
    }

    [DatabaseFact]
    public async Task Switching_a_module_off_removes_it_and_its_features()
    {
        var company = await app.CreateCompanyAsync("Schalter");
        var person = await app.CreatePersonAsync(company.Id, "manager");
        Assert.Contains("alpha.basic", Strings(await MeAsync(person, company.AppId), "features"));

        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync("alpha"));
        var after = await MeAsync(person, company.AppId);
        Assert.DoesNotContain("alpha", Modules(after));
        Assert.DoesNotContain("alpha.basic", Strings(after, "features"));
        Assert.DoesNotContain(AlphaModule.Read, Strings(after, "rights"));
    }

    [DatabaseFact]
    public async Task Rights_follow_the_company_of_the_request()
    {
        var reading = await app.CreateCompanyAsync("Lesen");
        var leading = await app.CreateCompanyAsync("Leiten");
        var person = await app.CreatePersonAsync(reading.Id, "viewer");
        await app.AsAsync(TestActors.Admin(leading.Id), sp => sp.GetRequiredService<Kernel.Rights.PeopleService>().AddByEmailAsync(person.Email, null));
        await app.AsAsync(TestActors.Admin(leading.Id), async sp =>
        {
            var roles = await sp.GetRequiredService<Kernel.Rights.RoleService>().ListAsync();
            var people = sp.GetRequiredService<Kernel.Rights.PeopleService>();
            await people.SetRolesAsync(person.PersonId, [roles.Single(r => r.Key == "manager").Id]);
        });
        var token = await app.DeviceTokenAsync(person, "LISA-PC");

        var asReader = await app.Bearer(token, reading.AppId).JsonAsync(ClientKit.Api + "me");
        var asManager = await app.Bearer(token, leading.AppId).JsonAsync(ClientKit.Api + "me");
        Assert.Equal(reading.AppId, asReader.GetProperty("company").GetProperty("id").GetGuid());
        Assert.Equal(leading.AppId, asManager.GetProperty("company").GetProperty("id").GetGuid());
        Assert.Equal(2, asReader.GetProperty("companies").GetArrayLength());
        Assert.True(Strings(asManager, "rights").Count > Strings(asReader, "rights").Count);
        Assert.Contains("kernel.roles.manage", Strings(asManager, "rights"));
        Assert.DoesNotContain("kernel.roles.manage", Strings(asReader, "rights"));
    }

    [DatabaseFact]
    public async Task A_company_of_somebody_else_is_forbidden()
    {
        var mine = await app.CreateCompanyAsync("Meine");
        var foreign = await app.CreateCompanyAsync("Fremde");
        var person = await app.CreatePersonAsync(mine.Id);
        var token = await app.DeviceTokenAsync(person, "OTTO-PC");

        using (var refused = await app.Bearer(token, foreign.AppId).GetAsync(new Uri(ClientKit.Api + "me", UriKind.Relative)))
        {
            await refused.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.CompanyForbidden);
        }

        var client = app.Bearer(token);
        client.DefaultRequestHeaders.Add(ApiHeaders.Company, "no-company");
        using (var nonsense = await client.GetAsync(new Uri(ClientKit.Api + "changes", UriKind.Relative)))
        {
            await nonsense.ProblemAsync(HttpStatusCode.Forbidden, ApiCodes.CompanyForbidden);
        }

        // without the header the only company of the person
        var own = await app.Bearer(token).JsonAsync(ClientKit.Api + "me");
        Assert.Equal(mine.AppId, own.GetProperty("company").GetProperty("id").GetGuid());
    }

    [DatabaseFact]
    public async Task A_feature_follows_its_check()
    {
        var company = await app.CreateCompanyAsync("Bedingung");
        var person = await app.CreatePersonAsync(company.Id, "viewer");
        var token = await app.DeviceTokenAsync(person, "PIA-PC");
        try
        {
            app.Probe.Condition = false;
            Assert.DoesNotContain("alpha.maybe", Strings(await app.Bearer(token, company.AppId).JsonAsync(ClientKit.Api + "me"), "features"));
            app.Probe.Condition = true;
            Assert.Contains("alpha.maybe", Strings(await app.Bearer(token, company.AppId).JsonAsync(ClientKit.Api + "me"), "features"));
        }
        finally
        {
            app.Probe.Condition = false;
        }
    }

    private async Task<JsonElement> MeAsync(TestAccount person, Guid company) =>
        await app.Bearer(await app.DeviceTokenAsync(person, "PC-" + Guid.NewGuid().ToString("N")[..6]), company).JsonAsync(ClientKit.Api + "me");

    private static List<string> Modules(JsonElement me) =>
        [.. me.GetProperty("modules").EnumerateArray().Select(m => m.GetProperty("id").GetString()!)];

    private static List<string> Strings(JsonElement me, string name) =>
        [.. me.GetProperty(name).EnumerateArray().Select(m => m.GetString()!)];
}
