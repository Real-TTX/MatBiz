using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Products;
using MatBiz.Modules.Sales;
using MatBiz.Web.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>
/// Staffel- und Gruppenpreise from the article to the offer: the customer has a group, the article a price from 10 pieces and one for the group; a line of
/// the offer gets the lowest price that fits (quantity, group, period), a price typed in wins.
/// </summary>
[Collection(IntegrationCollection.Name)]
public sealed class PriceTiersTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static async Task<long> IdAsync(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonElement>(Json)).GetProperty("id").GetInt64();

    [DatabaseFact]
    public async Task Lines_get_the_price_that_fits()
    {
        var tenant = await app.CreateTenantAsync("Preise A");
        var client = app.ApiClient(await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write, ProductsModule.Permissions.Read,
            ProductsModule.Permissions.Write, SalesModule.Permissions.Read, SalesModule.Permissions.Write));
        var dispatcher = app.Services.GetRequiredService<EventDispatcher>();
        async Task DispatchAsync()
        {
            while (await dispatcher.DispatchOnceAsync(CancellationToken.None) > 0)
            {
            }
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Falsche Gruppe", group = "vip-gold" })).StatusCode);
        var dealer = await IdAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Händler Nord", group = "haendler" }));
        var walkIn = await IdAsync(await client.PostAsJsonAsync("/api/v1/crm/customers", new { name = "Laufkunde" }));
        var foil = await IdAsync(await client.PostAsJsonAsync("/api/v1/products/products", new { name = "Stretchfolie", salesPrice = 15m }));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/products/products/{foil}/prices", new { minQuantity = 10m, price = 13m })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/products/products/{foil}/prices", new { minQuantity = 1m, price = 12m, customerGroup = "haendler" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/products/products/{foil}/prices",
            new { minQuantity = 1m, price = 5m, validFrom = "2020-01-01", validTo = "2020-12-31" })).StatusCode); // long over
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/products/products/{foil}/prices", new { price = 1m, customerGroup = "gibts-nicht" })).StatusCode);
        await DispatchAsync();

        async Task<decimal> PriceAsync(long customer, decimal quantity, decimal? typed = null)
        {
            var quote = await IdAsync(await client.PostAsJsonAsync("/api/v1/sales/quotes", new { customerId = customer }));
            var document = await (await client.PostAsJsonAsync($"/api/v1/sales/documents/{quote}/lines", new { productId = foil, quantity, unitPrice = typed }))
                .Content.ReadFromJsonAsync<JsonElement>(Json);
            return document.GetProperty("lines")[0].GetProperty("unitPrice").GetDecimal();
        }

        Assert.Equal(15m, await PriceAsync(walkIn, 1m));
        Assert.Equal(13m, await PriceAsync(walkIn, 10m));
        Assert.Equal(12m, await PriceAsync(dealer, 1m));
        Assert.Equal(12m, await PriceAsync(dealer, 50m));
        Assert.Equal(9.5m, await PriceAsync(dealer, 1m, 9.5m));

        // Addresses: the default billing and shipping address of the customer go into the offer and on into the order.
        await client.PostAsJsonAsync($"/api/v1/crm/customers/{dealer}/addresses", new { kind = "Billing", name = "Buchhaltung", street = "Kontorweg 1", postalCode = "20095", city = "Hamburg" });
        await client.PostAsJsonAsync($"/api/v1/crm/customers/{dealer}/addresses", new { kind = "Shipping", name = "Lager Süd", street = "Hafenstraße 4", postalCode = "28197", city = "Bremen" });
        await client.PostAsJsonAsync($"/api/v1/crm/customers/{dealer}/contacts", new { firstName = "Jana", lastName = "Wolf", position = "Einkauf", email = "wolf@haendler.example", isPrimary = true });
        await DispatchAsync();
        var quote = await IdAsync(await client.PostAsJsonAsync("/api/v1/sales/quotes", new { customerId = dealer }));
        Assert.Equal("Jana Wolf", (await client.GetFromJsonAsync<JsonElement>($"/api/v1/sales/documents/{quote}", Json)).GetProperty("contactName").GetString());
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{quote}/lines", new { productId = foil, quantity = 1m });
        await client.PostAsJsonAsync($"/api/v1/sales/documents/{quote}/status", new { status = "Sent" });
        var order = await (await client.PostAsync($"/api/v1/sales/quotes/{quote}/order", null)).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Hamburg", order.GetProperty("city").GetString());
        Assert.Equal("Buchhaltung", order.GetProperty("addressAddition").GetString());
        Assert.Equal("Bremen", order.GetProperty("shippingCity").GetString());

        // An invoice goes to the default billing address too.
        var invoicing = app.ApiClient(await app.CreateKeyAsync(tenant, MatBiz.Modules.Invoicing.InvoicingModule.Permissions.Read, MatBiz.Modules.Invoicing.InvoicingModule.Permissions.Write));
        var draft = await (await invoicing.PostAsJsonAsync("/api/v1/invoicing/invoices", new { customerId = dealer })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.Equal("Hamburg", draft.GetProperty("city").GetString());
        Assert.Equal("Buchhaltung", draft.GetProperty("addressAddition").GetString());
    }
}
