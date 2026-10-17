using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Invoicing;
using MatBiz.Modules.Products;
using MatBiz.Modules.Sales;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>Invoices against a real PostgreSQL: from an order, numbered on issue without gaps, fixed after that, paid in parts, cancelled by a credit note.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class InvoicingTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Json);

    [DatabaseFact]
    public async Task An_order_becomes_an_invoice_that_is_issued_paid_in_parts_and_never_changed()
    {
        var tenant = await app.CreateTenantAsync("Rechnungen A");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, ProductsModule.Permissions.Write, SalesModule.Permissions.Write,
            InvoicingModule.Permissions.Read, InvoicingModule.Permissions.Write, InvoicingModule.Permissions.Issue, InvoicingModule.Permissions.Payments);
        var client = app.ApiClient(key);
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();

        var customer = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Segelschule Wind", street = "Strand 1", postalCode = "24159", city = "Kiel" }))).GetProperty("id").GetInt64();
        var product = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Segelkurs", kind = "Service", unit = "Stunde", salesPrice = 40m, vatRate = 19m }))).GetProperty("id").GetInt64();
        await dispatcher.DispatchOnceAsync(CancellationToken.None);
        var order = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/sales/orders", new { customerId = customer, customerReference = "Kurs Juni" }))).GetProperty("id").GetInt64();
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{order}/lines", new { productId = product, quantity = 10m });
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{order}/lines", new { description = "Buch zum Kurs", quantity = 1m, unitPrice = 20m, vatRate = 7m });
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{order}/status", new { status = "Confirmed" });
        await dispatcher.DispatchOnceAsync(CancellationToken.None);

        var draft = await ReadAsync(await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { orderId = order }));
        var id = draft.GetProperty("id").GetInt64();
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("number").ValueKind);
        Assert.Equal(2, draft.GetProperty("lines").GetArrayLength());
        Assert.Equal(420m, draft.GetProperty("netTotal").GetDecimal());
        Assert.Equal(497.40m, draft.GetProperty("grossTotal").GetDecimal()); // 400 + 76 (19 %) + 20 + 1.40 (7 %)
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { orderId = order })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/payments", new { amount = 10m })).StatusCode);

        var issued = await ReadAsync(await client.PostAsync($"/api/v1/invoicing/invoices/{id}/issue", null));
        Assert.Equal("RE-00001", issued.GetProperty("number").GetString());
        Assert.Equal("Issued", issued.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, issued.GetProperty("dueDate").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/lines", new { description = "Nachträglich", unitPrice = 1m })).StatusCode);

        var part = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/payments", new { amount = 200m, method = "Überweisung" }));
        Assert.Equal("PartiallyPaid", part.GetProperty("status").GetString());
        Assert.Equal(297.40m, part.GetProperty("openAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/payments", new { amount = 300m })).StatusCode);
        var paid = await ReadAsync(await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/payments", new { amount = 297.40m }));
        Assert.Equal("Paid", paid.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/invoicing/invoices/{id}/cancel", null)).StatusCode);
    }

    [DatabaseFact]
    public async Task A_credit_note_cancels_an_invoice_and_numbers_never_have_gaps()
    {
        var tenant = await app.CreateTenantAsync("Rechnungen B");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, InvoicingModule.Permissions.Read, InvoicingModule.Permissions.Write, InvoicingModule.Permissions.Issue);
        var client = app.ApiClient(key);
        var customer = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Hafenkneipe" }))).GetProperty("id").GetInt64();
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        async Task<long> DraftAsync()
        {
            var id = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { customerId = customer }))).GetProperty("id").GetInt64();
            await client.PostAsJsonAsync($"/api/v1/invoicing/invoices/{id}/lines", new { description = "Catering", quantity = 1m, unitPrice = 500m, vatRate = 19m });
            return id;
        }

        // Two drafts, the second issued first: numbers follow the order of issue; an empty draft is never issued.
        var first = await DraftAsync();
        var second = await DraftAsync();
        var empty = (await ReadAsync(await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { customerId = customer }))).GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync($"/api/v1/invoicing/invoices/{empty}/issue", null)).StatusCode);
        Assert.Equal("RE-00001", (await ReadAsync(await client.PostAsync($"/api/v1/invoicing/invoices/{second}/issue", null))).GetProperty("number").GetString());
        Assert.Equal("RE-00002", (await ReadAsync(await client.PostAsync($"/api/v1/invoicing/invoices/{first}/issue", null))).GetProperty("number").GetString());

        var credit = await ReadAsync(await client.PostAsync($"/api/v1/invoicing/invoices/{first}/cancel", null));
        Assert.Equal("CreditNote", credit.GetProperty("kind").GetString());
        Assert.Equal("GS-00001", credit.GetProperty("number").GetString());
        Assert.Equal(first, credit.GetProperty("cancelsId").GetInt64());
        Assert.Equal(-595m, credit.GetProperty("grossTotal").GetDecimal());
        Assert.Equal("Cancelled", (await client.GetFromJsonAsync<JsonElement>($"/api/v1/invoicing/invoices/{first}", Json)).GetProperty("status").GetString());
    }
}
