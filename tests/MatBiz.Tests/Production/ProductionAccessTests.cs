using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Modules;
using MatBiz.Production;
using MatBiz.Production.Business;
using MatBiz.Tests.Filing;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using static MatBiz.Tests.Sales.DeliveryKit;

namespace MatBiz.Tests.Production;

/// <summary>Rights, companies, the module switched off, the API, the pages and the demo of the production (E-08).</summary>
[Collection(ProductionCollection.Name)]
public sealed class ProductionAccessTests(ProductionFactory app)
{
    private const string Api = ProductionFactory.Api;

    [DatabaseFact]
    public async Task Costs_are_shown_only_with_the_right_and_reading_is_not_writing()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var worker = TestActors.Person(company.Id, "items.read", "stock.read", ProductionModule.Read, ProductionModule.Write);
        var order = await app.CompleteAsync(worker, await app.StartedAsync(worker, made, 2m));
        Assert.Equal((null, null), (order.UnitCost, order.Outputs[0].UnitCost));
        Assert.Null((await app.BomsAsync(worker, b => b.FindAsync(made.Id)))!.UnitCost);

        // whoever made it does not see what it cost, but it is known
        Assert.Equal(2m, (await app.NowAsync(admin, order)).UnitCost);
        Assert.Equal(2m, (await app.LevelAsync(admin, made)).AverageCost);
        Assert.Equal("forbidden", await CodeAsync(() => app.BomAsync(worker, made, (part, 2m))));

        var reader = TestActors.Person(company.Id, "items.read", ProductionModule.Read);
        Assert.NotNull(await app.OrdersAsync(reader, o => o.FindAsync(order.Id)));
        Assert.Equal("forbidden", await CodeAsync(() => app.PlannedAsync(reader, made, 1m)));
        Assert.Equal("forbidden", await CodeAsync(() => app.OrdersAsync(reader, o => o.ReverseAsync(order.Id, order.Outputs[0].Id, "x"))));
        Assert.Equal("forbidden", await CodeAsync(() => app.OrdersAsync(TestActors.Person(company.Id, "items.read"), o => o.FindAsync(order.Id))));

        using var client = app.ClientAs(worker);
        Assert.DoesNotContain("data-unit-cost", await client.AssertPageAsync($"/production/Details?id={order.Id}"), StringComparison.Ordinal);
        using var refused = await client.GetAsync(new Uri($"/production/Boms/Edit?id={made.Id}", UriKind.Relative));
        Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
    }

    [DatabaseFact]
    public async Task Another_company_sees_and_changes_nothing()
    {
        var ((_, admin), (_, other)) = (await app.CompanyAsync(), await app.CompanyAsync());
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var order = await app.StartedAsync(admin, made, 2m);
        Assert.Null(await app.OrdersAsync(other, o => o.FindAsync(order.Id)));
        Assert.Null(await app.BomsAsync(other, b => b.FindAsync(made.Id)));
        Assert.Equal(0, (await app.OrdersAsync(other, o => o.ListAsync(ListRequest.Default))).Total);
        Assert.Equal("not_found", await CodeAsync(() => app.CompleteAsync(other, order)));
        Assert.Equal("unknown_item", await CodeAsync(() => app.BomAsync(other, made, (part, 1m))));
        Assert.Equal("unknown_item", await CodeAsync(async () => await app.BomAsync(other, await app.ItemAsync(other, "Bank"), (part, 1m))));
    }

    [DatabaseFact]
    public async Task Switched_off_nothing_is_held_and_switched_on_again_it_is()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        await app.BomAsync(admin, made, (part, 1m));
        var order = await app.StartedAsync(admin, made, 2m);
        using var client = app.ClientAs(admin);
        Assert.Contains("/production", await client.AssertPageAsync("/"), StringComparison.Ordinal);
        Assert.Equal("module_required_by", await CodeAsync(() => app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Stock))));

        await app.SwitchOffAsync(admin, ModuleIds.Production);
        await app.DispatchAsync();
        Assert.Equal(0m, (await app.LevelAsync(admin, part)).Reserved);
        using (var answer = await client.GetAsync(new Uri(Api + "orders", UriKind.Relative)))
        {
            Assert.Equal((HttpStatusCode.NotFound, "module_off"), (answer.StatusCode, (await DocumentsKit.ProblemAsync(answer)).GetProperty("code").GetString()));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri("/production", UriKind.Relative))).StatusCode);
        Assert.DoesNotContain("/production", await client.AssertPageAsync($"/items/Details?id={made.Id}"), StringComparison.Ordinal);

        await app.EnableAsync(admin);
        Assert.Equal(2m, (await app.LevelAsync(admin, part)).Reserved);
        Assert.Equal(ProductionStatus.Completed, (await app.CompleteAsync(admin, order)).Status);
    }

    [DatabaseFact]
    public async Task The_api_does_what_the_pages_do()
    {
        var (company, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        using var client = app.ClientAs(admin);
        using (var set = await client.PutAsJsonAsync(Api + $"boms/{made.Id}", new { notes = "Erst leimen", lines = new[] { new { componentId = part.Id, quantity = 2 } } }))
        {
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        Assert.Equal(made.Id, Assert.Single(await client.GetJsonAsync<List<BomUseDto>>(Api + $"boms/where-used/{part.Id}")).ItemId);
        Assert.Equal("Erst leimen", (await client.GetJsonAsync<BomDto>(Api + $"boms/{made.Id}")).Notes);
        var id = Guid.CreateVersion7();
        for (var i = 0; i < 2; i++)
        {
            using var created = await client.PostJsonAsync(Api + "orders", new { id, itemId = made.Id, quantity = 3, dueDate = "2026-06-20" });
            Assert.True(created.IsSuccessStatusCode, created.StatusCode.ToString());
        }

        var order = Assert.Single((await client.GetJsonAsync<PageResult<ProductionOrderDto>>(Api + "orders?status=open")).Items);
        Assert.Equal((id, "FA-00001"), (order.Id, order.Number));
        order = await client.PostJsonAsync<object, ProductionOrderDto>(Api + $"orders/{id}/start?revision={order.Revision}", new { });
        using (var old = await client.PostJsonAsync(Api + $"orders/{id}/complete?revision={order.Revision - 1}", new { }))
        {
            Assert.Equal((HttpStatusCode.Conflict, "conflict"), (old.StatusCode, (await DocumentsKit.ProblemAsync(old)).GetProperty("code").GetString()));
        }

        order = await client.PostJsonAsync<object, ProductionOrderDto>(Api + $"orders/{id}/complete?revision={order.Revision}", new { requestId = Guid.CreateVersion7(), quantity = 1, isFinal = false });
        Assert.Equal(1m, order.CompletedQuantity);
        order = await client.PostJsonAsync<object, ProductionOrderDto>(Api + $"orders/{id}/outputs/{order.Outputs[0].Id}/reverse", new { reason = "falsch" });
        Assert.Equal((0m, ProductionStatus.Started), (order.CompletedQuantity, order.Status));
        using (var reason = await client.PostJsonAsync(Api + $"orders/{id}/cancel", new { }))
        {
            Assert.Equal(((HttpStatusCode)422, "reason_required"), (reason.StatusCode, (await DocumentsKit.ProblemAsync(reason)).GetProperty("code").GetString()));
        }

        using var reader = app.ClientAs(TestActors.Person(company.Id, "items.read", ProductionModule.Read));
        using var forbidden = await reader.PostJsonAsync(Api + $"orders/{id}/complete", new { });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [DatabaseFact]
    public async Task Every_page_draws_and_the_forms_do_what_they_say()
    {
        var (_, admin) = await app.CompanyAsync();
        var (made, part) = (await app.ItemAsync(admin, "Bank"), await app.ItemAsync(admin, "Bein", 10m, 2m));
        using var client = app.ClientAs(admin);
        await client.AssertPageAsync("/production", "Fertigungsauftr\u00e4ge");
        await client.AssertPageAsync("/production/Boms", "St\u00fccklisten");
        await client.AssertPageAsync("/production/Boms/Edit");
        await client.AssertPageAsync($"/production/Boms/Edit?id={made.Id}", made.Name);

        var line = $"/production/Boms/Line?id={made.Id}";
        await RedirectsAsync(client.PostFormAsync(line, new Dictionary<string, string> { ["Id"] = made.Id.ToString(), ["ComponentId"] = part.Id.ToString(), ["Quantity"] = "1,5", ["next"] = "true" }));
        await client.AssertPageAsync($"{line}&component={part.Id}");
        Assert.Contains("1,5", await client.AssertPageAsync($"/production/ItemBom?id={made.Id}"), StringComparison.Ordinal);
        Assert.Contains(made.Name, await client.AssertPageAsync($"/production/ItemBom?id={part.Id}"), StringComparison.Ordinal);
        await client.AssertPageAsync($"/production/Edit?item={made.Id}");
        await RedirectsAsync(client.PostFormAsync("/production/Edit", new Dictionary<string, string> { ["Key"] = Guid.CreateVersion7().ToString(), ["ItemId"] = made.Id.ToString(), ["Quantity"] = "2" }));
        var order = Assert.Single((await app.OrdersAsync(admin, o => o.ListAsync(ListRequest.Default))).Items);
        var page = $"/production/Details?id={order.Id}";
        Assert.Contains("data-production-start", await client.AssertPageAsync(page, order.Number), StringComparison.Ordinal);
        await client.AssertPageAsync($"/production/Edit?id={order.Id}");
        await RedirectsAsync(client.PostFormAsync(page, new Dictionary<string, string> { ["Id"] = order.Id.ToString() }, page + "&handler=Start"));
        await client.AssertPageAsync($"/production/Component?id={order.Id}&component={part.Id}");
        var complete = $"/production/Complete?id={order.Id}";
        await client.AssertPageAsync(complete);
        var fields = new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Key"] = Guid.CreateVersion7().ToString(), ["Quantity"] = "1", ["IsFinal"] = "false" };
        await RedirectsAsync(client.PostFormAsync(complete, fields));
        await RedirectsAsync(client.PostFormAsync(complete, fields));
        var now = await app.NowAsync(admin, order);
        Assert.Equal(1m, now.CompletedQuantity);
        Assert.Contains("data-output=\"Booked\"", await client.AssertPageAsync(page), StringComparison.Ordinal);
        await client.AssertPageAsync($"/production/ItemOrders?id={made.Id}");
        await client.AssertPageAsync($"/production/Cancel?id={order.Id}");
        var back = $"/production/Cancel?id={order.Id}&output={now.Outputs[0].Id}";
        await RedirectsAsync(client.PostFormAsync(back, new Dictionary<string, string> { ["Id"] = order.Id.ToString(), ["Output"] = now.Outputs[0].Id.ToString(), ["Reason"] = "falsch" }));
        Assert.Contains("data-output=\"Reversed\"", await client.AssertPageAsync(page), StringComparison.Ordinal);
        Assert.Contains(order.Number, await client.AssertPageAsync("/production?status=open"), StringComparison.Ordinal);

        static async Task RedirectsAsync(Task<HttpResponseMessage> post)
        {
            using var answer = await post;
            Assert.True(answer.StatusCode == HttpStatusCode.Redirect, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync()}");
        }
    }

    [DatabaseFact]
    public async Task The_demo_makes_its_subwoofer_and_a_second_run_changes_nothing()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var admin = TestActors.Admin((await seeder.RunAsync()).CompanyId);
        var first = await OrdersAsync();
        Assert.Equal([ProductionStatus.Planned, ProductionStatus.Started], first.Select(o => o.Status).Order());
        Assert.All(first, o => Assert.Equal(ProductionDemo.Made, o.ItemNumber));
        var bom = Assert.Single((await demo.AsAsync(admin, sp => sp.GetRequiredService<BomService>().ListAsync(ListRequest.Default))).Items);
        Assert.Equal(ProductionDemo.Parts.Length, bom.Components);
        await seeder.RunAsync();
        Assert.Equal(first.Select(o => (o.Id, o.Revision)), (await OrdersAsync()).Select(o => (o.Id, o.Revision)));

        async Task<IReadOnlyList<ProductionOrderDto>> OrdersAsync() => (await demo.AsAsync(admin, sp => sp.GetRequiredService<ProductionOrderService>().ListAsync(ListRequest.Default))).Items;
    }
}
