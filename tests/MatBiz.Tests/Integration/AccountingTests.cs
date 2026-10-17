using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Accounting;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Invoicing;
using MatBiz.Sdk.Contracts;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// The books against a real PostgreSQL: invoices, credit notes and payments of invoicing are booked from their events (each once), entries by hand
/// must balance, a reversal undoes an entry, the report shows profit and VAT.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class AccountingTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Json);

    [DatabaseFact]
    public async Task Invoices_and_payments_are_booked_and_the_report_shows_profit_and_vat()
    {
        var tenant = await app.CreateTenantAsync("Buchhaltung A");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, InvoicingModule.Permissions.Write, InvoicingModule.Permissions.Issue, InvoicingModule.Permissions.Payments,
            AccountingModule.Permissions.Read, AccountingModule.Permissions.Book);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        async Task DispatchAsync()
        {
            while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
            {
            }
        }

        var customer = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Fischhalle Nord" }))).GetProperty("id").GetInt64();
        await DispatchAsync();
        async Task<long> InvoiceAsync()
        {
            var id = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { customerId = customer }))).GetProperty("id").GetInt64();
            await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/lines", new { description = "Beratung", quantity = 1m, unitPrice = 1000m, vatRate = 19m });
            await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/lines", new { description = "Fachbuch", quantity = 1m, unitPrice = 100m, vatRate = 7m });
            await client.PostAsync($"/api/v1/invoicing/invoices/{id}/issue", null);
            return id;
        }

        var paidInvoice = await InvoiceAsync();
        var cancelledInvoice = await InvoiceAsync();
        await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{paidInvoice}/payments", new { amount = 1297m });
        await client.PostAsync($"/api/v1/invoicing/invoices/{cancelledInvoice}/cancel", null);
        await DispatchAsync();

        // Two invoices, one credit note, one payment; delivered again they are not booked twice.
        await app.AsAdminInAsync(tenant, sp => sp.GetRequiredService<IEventReplay>().ReplayAsync(AccountingModule.ModuleId, AccountingModule.SourceEvents));
        var entries = await client.GetFromJsonAsync<JsonElement>("/api/v1/accounting/entries", Json);
        Assert.Equal(4, entries.GetArrayLength());
        var invoiceEntry = entries.EnumerateArray().Last();
        Assert.Equal(1, invoiceEntry.GetProperty("number").GetInt64());
        var lines = invoiceEntry.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("account").GetString()!, l => (l.GetProperty("debit").GetDecimal(), l.GetProperty("credit").GetDecimal()));
        Assert.Equal((1297m, 0m), lines["1400"]);
        Assert.Equal((0m, 1000m), lines["8400"]);
        Assert.Equal((0m, 190m), lines["1776"]);
        Assert.Equal((0m, 100m), lines["8300"]);
        Assert.Equal((0m, 7m), lines["1771"]);

        var report = await client.GetFromJsonAsync<JsonElement>("/api/v1/accounting/report", Json);
        Assert.Equal(1100m, report.GetProperty("revenue").GetDecimal());
        Assert.Equal(1100m, report.GetProperty("profit").GetDecimal());
        Assert.Equal(197m, report.GetProperty("vatPayable").GetDecimal());
        var receivables = report.GetProperty("balances").EnumerateArray().Single(b => b.GetProperty("account").GetString() == "1400");
        Assert.Equal(0m, receivables.GetProperty("balance").GetDecimal());
    }

    [DatabaseFact]
    public async Task An_entry_by_hand_must_balance_and_is_undone_by_a_reversal()
    {
        var tenant = await app.CreateTenantAsync("Buchhaltung B");
        var key = await app.CreateKeyAsync(tenant, AccountingModule.Permissions.Read, AccountingModule.Permissions.Book);
        var client = app.ApiClient(key);

        var unbalanced = await client.PostAsJsonAsync("/api/v1/accounting/entries", new
        {
            text = "Miete Oktober", lines = new[] { new { account = "4210", debit = 800m, credit = 0m }, new { account = "1200", debit = 0m, credit = 700m } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, unbalanced.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/accounting/entries", new
        {
            text = "Unbekannt", lines = new[] { new { account = "9999", debit = 1m, credit = 0m }, new { account = "1200", debit = 0m, credit = 1m } },
        })).StatusCode);

        var rent = await ReadAsync(await client.PostAsJsonAsync("/api/v1/accounting/entries", new
        {
            text = "Miete Oktober", lines = new[] { new { account = "4210", debit = 800m, credit = 0m }, new { account = "1200", debit = 0m, credit = 800m } },
        }));
        Assert.Equal(1, rent.GetProperty("number").GetInt64());
        Assert.Equal(-800m, (await client.GetFromJsonAsync<JsonElement>("/api/v1/accounting/report", Json)).GetProperty("profit").GetDecimal());

        var reversal = await ReadAsync(await client.PostAsync($"/api/v1/accounting/entries/{rent.GetProperty("id").GetInt64()}/reverse", null));
        Assert.Equal(2, reversal.GetProperty("number").GetInt64());
        Assert.Equal(0m, (await client.GetFromJsonAsync<JsonElement>("/api/v1/accounting/report", Json)).GetProperty("profit").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/accounting/entries/{rent.GetProperty("id").GetInt64()}/reverse", null)).StatusCode);
    }
}
