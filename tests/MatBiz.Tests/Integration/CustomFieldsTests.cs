using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// Value lists and custom fields against a real PostgreSQL: a list starts with the values of its module, a choice must come from the list, required fields,
/// numbers and dates are checked, a reference keeps id and name, values left out of an update stay, and the search for references finds records.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class CustomFieldsTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Keys_come_from_labels()
    {
        Assert.Equal("gross-und-aussenhandel", Lookups.KeyOf("Groß- und Außenhandel"));
        Assert.Matches(Lookups.KeyPattern(), Lookups.KeyOf("IT & Software"));
    }

    [DatabaseFact]
    public async Task Custom_fields_are_checked_and_kept()
    {
        var tenant = await app.CreateTenantAsync("Felder A");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write, PlatformCoreModule.Permissions.Search);
        var client = app.ApiClient(key);

        // The list of the module, seeded on first use in the tenant.
        var industries = await client.GetFromJsonAsync<JsonElement>("/api/v1/platform/lookups/crm.industry", Json);
        Assert.Contains(industries.EnumerateArray(), v => v.GetProperty("key").GetString() == "logistik");

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            db.CustomField.AddRange(
                new CustomField { RecordType = "crm.customer", Key = "industry", Label = "Branche", Type = CustomFieldType.Select, LookupKey = "crm.industry", Required = true, SortOrder = 10 },
                new CustomField { RecordType = "crm.customer", Key = "employees", Label = "Mitarbeiter", Type = CustomFieldType.Number, Section = "Größe", SortOrder = 20 },
                new CustomField { RecordType = "crm.customer", Key = "since", Label = "Kunde seit", Type = CustomFieldType.Date, SortOrder = 30 },
                new CustomField { RecordType = "crm.customer", Key = "newsletter", Label = "Newsletter", Type = CustomFieldType.Bool, SortOrder = 40 },
                new CustomField { RecordType = "crm.customer", Key = "partner", Label = "Vertriebspartner", Type = CustomFieldType.Reference, ReferenceType = "crm.customer", SortOrder = 50 });
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Ohne Branche" })).StatusCode);
        var wrong = await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Falsche Branche", customFields = new { industry = "raumfahrt", employees = "viele" } });
        var problem = await wrong.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(problem.GetProperty("errors").TryGetProperty("cf.industry", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("cf.employees", out _));

        var partner = (await (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Hafenkontor Partner GmbH", customFields = new { industry = "handel" } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
        var created = await (await client.PostAsJsonAsync("/api/v1/crm/customers", new
            {
                name = "Kranwerk Nord", customFields = new { industry = "logistik", employees = 120, since = "2024-03-01", newsletter = true, partner = new { id = partner, label = "Hafenkontor Partner GmbH" } },
            }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = created.GetProperty("id").GetInt64();
        var fields = created.GetProperty("customFields");
        Assert.Equal("logistik", fields.GetProperty("industry").GetString());
        Assert.Equal(120m, fields.GetProperty("employees").GetDecimal());
        Assert.Equal(partner, fields.GetProperty("partner").GetProperty("id").GetInt64());

        // An update without customFields keeps them; one with a field changes only that field.
        await client.PutAsJsonAsync($"/api/v1/crm/customers/{id}", new { name = "Kranwerk Nord GmbH" });
        var updated = await (await client.PutAsJsonAsync($"/api/v1/crm/customers/{id}", new { name = "Kranwerk Nord GmbH", customFields = new { employees = 130 } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(130m, updated.GetProperty("customFields").GetProperty("employees").GetDecimal());
        Assert.Equal("logistik", updated.GetProperty("customFields").GetProperty("industry").GetString());

        var shown = await app.AsAdminInAsync(tenant, async sp =>
        {
            var values = sp.GetRequiredService<ICustomFields>();
            return await values.DisplayAsync("crm.customer", JsonSerializer.Serialize(updated.GetProperty("customFields"), Json));
        });
        Assert.Contains(shown, v => v.Label == "Branche" && v.Text == "Logistik");
        Assert.Contains(shown, v => v.Label == "Kunde seit" && v.Text == "01.03.2024");
        Assert.Contains(shown, v => v.Label == "Vertriebspartner" && v.Href == $"/crm/Customers/Details?id={partner}");

        var found = await client.GetFromJsonAsync<JsonElement>("/api/v1/platform/records?type=crm.customer&q=Hafenkontor", Json);
        Assert.Contains(found.EnumerateArray(), h => h.GetProperty("id").GetInt64() == partner);

        // The choices and yes/no fields are filters of the list, in the database.
        var counts = await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<MatBiz.Modules.Crm.Data.CrmDbContext>();
            var filters = await MatBiz.Sdk.Ui.CustomFieldFilters.ForAsync<MatBiz.Modules.Crm.Data.Customer>("crm.customer", c => c.CustomValues,
                sp.GetRequiredService<ICustomFields>(), sp.GetRequiredService<ILookups>());
            var industry = filters.Single(f => f.Name == "cf-industry");
            var newsletter = filters.Single(f => f.Name == "cf-newsletter");
            return (Logistics: industry.Apply(db.Customer, "logistik").Count(), Trade: industry.Apply(db.Customer, "handel").Count(),
                Yes: newsletter.Apply(db.Customer, "true").Count(), No: newsletter.Apply(db.Customer, "false").Count());
        });
        Assert.Equal((1, 1, 1, 1), (counts.Logistics, counts.Trade, counts.Yes, counts.No));

        // The global search finds a customer by a custom value.
        var hits = await app.AsAdminInAsync(tenant, async sp =>
            await sp.GetRequiredService<MatBiz.Modules.Crm.Services.CustomerSearch>().SearchAsync("Hafenkontor Partner", 10, CancellationToken.None));
        Assert.Contains(hits, h => h.Title == "Kranwerk Nord GmbH");
    }

    [DatabaseFact]
    public async Task Other_modules_carry_custom_fields_too()
    {
        var tenant = await app.CreateTenantAsync("Felder B");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, MatBiz.Modules.Projects.ProjectsModule.Permissions.Read, MatBiz.Modules.Projects.ProjectsModule.Permissions.Write,
            MatBiz.Modules.Service.ServiceModule.Permissions.Read, MatBiz.Modules.Service.ServiceModule.Permissions.Write));
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            db.CustomField.AddRange(
                new CustomField { RecordType = "projects.project", Key = "contract", Label = "Vertragsnummer", Type = CustomFieldType.Text, Required = true },
                new CustomField { RecordType = "service.ticket", Key = "warranty", Label = "Garantiefall", Type = CustomFieldType.Bool });
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/projects/projects", new { name = "Ohne Vertrag" })).StatusCode);
        var project = await (await client.PostAsJsonAsync("/api/v1/projects/projects", new { name = "Mit Vertrag", customFields = new { contract = "RV-2027-04" } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("RV-2027-04", project.GetProperty("customFields").GetProperty("contract").GetString());
        var ticket = await (await client.PostAsJsonAsync("/api/v1/service/tickets", new { title = "Pumpe defekt", customFields = new { warranty = true } }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/service/tickets/{ticket.GetProperty("id").GetInt64()}")).StatusCode);
    }
}
