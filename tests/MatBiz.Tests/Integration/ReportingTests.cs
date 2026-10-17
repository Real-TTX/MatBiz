using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Invoicing;
using MatBiz.Modules.Reporting;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The key figures against a real PostgreSQL: revenue (credit notes count against it), payments, the best customers; each event counts once.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class ReportingTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Revenue_payments_and_the_best_customers_of_a_year()
    {
        var tenant = await app.CreateTenantAsync("Reporting A");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, InvoicingModule.Permissions.Write, InvoicingModule.Permissions.Issue, InvoicingModule.Permissions.Payments,
            ReportingModule.Permissions.Read);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        async Task DispatchAsync()
        {
            while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
            {
            }
        }

        async Task<long> CustomerAsync(string name)
            => (await (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

        var big = await CustomerAsync("Großkunde Nord");
        var small = await CustomerAsync("Kleinkunde Süd");
        await DispatchAsync();

        async Task<long> InvoiceAsync(long customer, decimal net)
        {
            var id = (await (await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { customerId = customer })).Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();
            await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/lines", new { description = "Leistung", quantity = 1m, unitPrice = net, vatRate = 19m });
            await client.PostAsync($"/api/v1/invoicing/invoices/{id}/issue", null);
            return id;
        }

        var first = await InvoiceAsync(big, 3000m);
        await InvoiceAsync(big, 1000m);
        var cancelled = await InvoiceAsync(small, 500m);
        await client.PostAsync($"/api/v1/invoicing/invoices/{cancelled}/cancel", null);
        await InvoiceAsync(small, 1000m);
        await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{first}/payments", new { amount = 3570m });
        await DispatchAsync();
        await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<IEventReplay>().ReplayAsync(ReportingModule.ModuleId, ReportingModule.SourceEvents));

        var year = DateTime.UtcNow.Year;
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/v1/reporting/years/{year}", Json);
        Assert.Equal(5000m, report.GetProperty("revenue").GetDecimal());
        Assert.Equal(3570m, report.GetProperty("payments").GetDecimal());
        Assert.Equal(4, report.GetProperty("invoices").GetInt32());
        var top = report.GetProperty("topCustomers");
        Assert.Equal("Großkunde Nord", top[0].GetProperty("customerName").GetString());
        Assert.Equal(80m, top[0].GetProperty("share").GetDecimal());
        Assert.Equal(1000m, top[1].GetProperty("revenue").GetDecimal());
    }
}
