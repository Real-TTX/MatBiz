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

/// <summary>Articles for retail (Phase 4c, H1): condition, serial number, single piece and the margin scheme (§ 25a UStG) on documents.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class RetailTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task Articles_from_a_spreadsheet_bring_their_condition_and_margin_scheme()
    {
        var tenant = await app.CreateTenantAsync("Handel Import");
        var (bad, good) = await app.AsAdminInAsync(tenant, async sp =>
        {
            var target = sp.GetServices<MatBiz.Sdk.Contracts.IImportTarget>().Single(t => t.Type == "products.products");
            var bad = await target.ValidateAsync(new Dictionary<string, string?> { ["name"] = "Marantz 2270", ["condition"] = "fast neu" }, CancellationToken.None);
            var good = await target.ImportAsync(new Dictionary<string, string?>
            {
                ["name"] = "Marantz 2270", ["condition"] = "Gebraucht", ["isUnique"] = "ja", ["marginScheme"] = "x", ["manufacturer"] = "Marantz",
                ["serialNumber"] = "2270-1", ["salesPrice"] = "899,00",
            }, CancellationToken.None);
            return (bad, good);
        });

        Assert.True(bad.Errors.ContainsKey("condition"));
        Assert.Empty(good.Errors);
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, ProductsModule.Permissions.Read));
        var product = await client.GetFromJsonAsync<JsonElement>($"/api/v1/products/products/{good.Id}", Json);
        Assert.Equal("gebraucht", product.GetProperty("condition").GetString());
        Assert.True(product.GetProperty("isUnique").GetBoolean());
        Assert.True(product.GetProperty("marginScheme").GetBoolean());
        Assert.Equal("Marantz", product.GetProperty("manufacturer").GetString());
    }

    [DatabaseFact]
    public async Task A_used_single_piece_keeps_its_condition_and_is_sold_under_the_margin_scheme()
    {
        var tenant = await app.CreateTenantAsync("Handel A");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write, ProductsModule.Permissions.Write, SalesModule.Permissions.Read,
            SalesModule.Permissions.Write, InvoicingModule.Permissions.Read, InvoicingModule.Permissions.Write));

        // An unknown condition is refused; margin scheme only for goods.
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Plattenspieler", condition = "wie-neu-ish" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Einmessen", kind = "Service", marginScheme = true })).StatusCode);

        var created = await client.PostAsJsonAsync("/api/v1/products/products", new
        {
            name = "Thorens TD 160", salesPrice = 449m, vatRate = 19m, condition = "gebraucht", serialNumber = "TD-160-4711", isUnique = true, marginScheme = true,
            conditionNote = "Haube mit leichten Kratzern, Tonarm einwandfrei.",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var product = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("gebraucht", product.GetProperty("condition").GetString());
        Assert.Equal("TD-160-4711", product.GetProperty("serialNumber").GetString());
        Assert.True(product.GetProperty("isUnique").GetBoolean());
        Assert.True(product.GetProperty("marginScheme").GetBoolean());

        var customer = await (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Klangfreund", city = "Bremen" }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        var quote = await (await client.PostAsJsonAsync("/api/v1/sales/quotes", new { customerId = customer.GetProperty("id").GetInt64() }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);
        var quoteId = quote.GetProperty("id").GetInt64();
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{quoteId}/lines", new { productId = product.GetProperty("id").GetInt64() });
        var withLines = await (await client.PostAsJsonAsync($"/api/v1/sales/documents/{quoteId}/lines", new { description = "Versand", unitPrice = 10m, vatRate = 19m }))
            .Content.ReadFromJsonAsync<JsonElement>(Json);

        // The used piece: the final price, no VAT; the shipping line keeps its 19 %.
        var line = withLines.GetProperty("lines")[0];
        Assert.True(line.GetProperty("marginScheme").GetBoolean());
        Assert.Equal(0m, line.GetProperty("vatRate").GetDecimal());
        Assert.Equal(459m, withLines.GetProperty("netTotal").GetDecimal());
        Assert.Equal(1.90m, withLines.GetProperty("vatTotal").GetDecimal());
        Assert.Equal(460.90m, withLines.GetProperty("grossTotal").GetDecimal());

        // The order and its invoice keep the margin scheme.
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{quoteId}/status", new { status = "Sent" })).StatusCode);
        var order = await (await client.PostAsync($"/api/v1/sales/quotes/{quoteId}/order", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(order.GetProperty("lines")[0].GetProperty("marginScheme").GetBoolean());
        var orderId = order.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/sales/documents/{orderId}/status", new { status = "Confirmed" })).StatusCode);
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        var invoiceResponse = await client.PostAsJsonAsync("/api/v1/invoicing/invoices", new { orderId });
        Assert.Equal(HttpStatusCode.Created, invoiceResponse.StatusCode);
        var invoice = await invoiceResponse.Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.True(invoice.GetProperty("lines")[0].GetProperty("marginScheme").GetBoolean());
        Assert.Equal(460.90m, invoice.GetProperty("grossTotal").GetDecimal());
    }
}
