using System.Net;
using System.Text.Json;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Service;
using MatBiz.Domain.Service;
using MatBiz.Kernel.Demo;
using MatBiz.Service;
using MatBiz.Service.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Service;

/// <summary>The module switched off with records in it, for somebody without the right to invoices, and the demo (E-09).</summary>
[Collection(ServiceCollection.Name)]
public sealed class ServiceModuleTests(ServiceFactory app)
{
    [DatabaseFact]
    public async Task Switching_off_hides_everything_and_keeps_the_data()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var asset = await app.AssetAsync(admin);
        var order = await app.PlanAsync(admin, asset);
        await app.HoursAsync(admin, order, 2m);
        await app.StatusAsync(admin, order, ServiceOrderStatus.Done, "Gewartet");
        var invoice = (await app.BillAsync(admin, order)).InvoiceId;
        using var client = app.ClientAs(admin);
        var (contact, bill) = ($"/contacts/Details?id={asset.ContactId}", $"/invoicing/Invoices/Details?id={invoice}");
        Assert.Contains("href=\"/service/Orders", await client.TextAsync("/"), StringComparison.Ordinal);
        Assert.Contains("/service/Orders/Contact?id=", await client.TextAsync(contact), StringComparison.Ordinal);
        Assert.Contains("/service/Orders/Invoice?id=", await client.TextAsync(bill), StringComparison.Ordinal);
        Assert.Contains(ServiceModule.OrdersFeature, await FeaturesAsync(client));

        await app.SwitchAsync(company, ModuleIds.Service, false);
        foreach (var page in new[]
                 {
                     "/service/Orders", $"/service/Orders/Details?id={order.Id}", "/service/Orders/Edit", $"/service/Orders/Item?id={order.Id}", $"/service/Orders/Contact?id={asset.ContactId}",
                     $"/service/Orders/Invoice?id={invoice}", "/service/Assets", $"/service/Assets/Details?id={asset.Id}", $"/service/Assets/Contact?id={asset.ContactId}",
                 })
        {
            using var gone = await client.GetAsync(new Uri(page, UriKind.Relative));
            Assert.Equal((page, HttpStatusCode.NotFound), (page, gone.StatusCode));
        }

        foreach (var page in new[] { "/", contact, bill })
        {
            Assert.DoesNotContain("/service/", await client.AssertPageAsync(page), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(ServiceModule.OrdersFeature, await FeaturesAsync(client));
        await app.SwitchAsync(company, ModuleIds.Service, true);
        Assert.Equal((2m, invoice), ((await app.NowAsync(admin, order)).Hours, (await app.NowAsync(admin, order)).InvoiceId));
    }

    [DatabaseFact]
    public async Task Without_the_right_to_invoices_orders_go_on()
    {
        var (company, admin) = await app.ServiceCompanyAsync();
        var order = await app.DoneAsync(admin);
        var page = $"/service/Orders/Details?id={order.Id}";
        using var office = app.ClientAs(admin);
        Assert.Contains("data-order-bill", await office.TextAsync(page), StringComparison.Ordinal);
        using var technician = app.ClientAs(TestActors.Person(company, ServiceModule.Read, ServiceModule.Write, ServiceModule.Bill));
        Assert.DoesNotContain("data-order-bill", await technician.AssertPageAsync(page), StringComparison.Ordinal);

        // billed, the order says so, and says nothing about the invoice
        await app.BillAsync(admin, order);
        Assert.Contains("/Open/invoicing.invoice/", await office.AssertPageAsync(page), StringComparison.Ordinal);
        Assert.DoesNotContain("/Open/invoicing.invoice/", await technician.AssertPageAsync(page), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_demo_has_orders_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var admin = TestActors.Admin(context.CompanyId);
        var first = await ListAsync();
        Assert.Contains(first, o => o is { Status: ServiceOrderStatus.Done, Amount: 249.80m, ContactId: not null });
        Assert.Contains(first, o => o.Status == ServiceOrderStatus.InProgress);
        Assert.Contains((await demo.AsAsync(admin, sp => sp.GetRequiredService<AssetService>().ListAsync(ListRequest.Default))).Items, a => a.IsOverdue);
        await seeder.RunAsync();
        Assert.Equal(first.Select(o => (o.Id, o.Revision)), (await ListAsync()).Select(o => (o.Id, o.Revision)));

        async Task<IReadOnlyList<ServiceOrderDto>> ListAsync() => (await demo.AsAsync(admin, sp => sp.GetRequiredService<ServiceOrderService>().ListAsync(ListRequest.Default))).Items;
    }

    private static async Task<List<string?>> FeaturesAsync(HttpClient client) =>
        [.. (await client.GetJsonAsync<JsonElement>("/api/apps/v1/me")).GetProperty("features").EnumerateArray().Select(f => f.GetString())];
}
