using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Production;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Todos;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Items.Business;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Todos;
using MatBiz.Production.Business;
using MatBiz.Reports.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>The industry "Produktion" (B-04): its file, its area "Fertigung", an order booked with its settings, and its sample company. And the three sample companies of B-04 side by side.</summary>
[Collection(AppCollection.Name)]
public sealed class EditionProduktionTests(BizFactory app) : EditionTestBase(app)
{
    private const string Id = ProduktionDemo.Edition;

    private static EditionFile File() => FileOf(Id);

    [DatabaseFact]
    public async Task Every_module_list_record_type_range_setting_and_tile_named_exists()
    {
        var file = File();
        Assert.Equal((Id, 1, "wrench", 4, "regalwerk"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));
        await FileFitsAsync(file);
        WordsFit(file);
    }

    [DatabaseFact]
    public Task Applying_switches_on_and_never_off_and_twice_changes_nothing() => AppliesOnceAsync(File(), HandwerkDemo.Edition);

    [DatabaseFact]
    public async Task The_menu_has_the_area_Fertigung_with_orders_and_bills_right_after_Verkauf()
    {
        var company = await App.CreateCompanyAsync("Werk " + Tag(), Id);
        var menu = await MenuAsync(TestActors.Admin(company.Id));
        Assert.Equal(["Verkauf", "Fertigung", "Ware", "Finanzen"], menu.Groups.Select(g => g.Title));
        Assert.Equal((ModuleArea.Operations, "Fertigungsauftr\u00e4ge", "St\u00fccklisten"), (menu.Groups[1].Area, menu.Groups[1].Items[0].Title, menu.Groups[1].Items[1].Title));
        Assert.Equal(2, menu.Groups[1].Items.Count);
        Assert.DoesNotContain(menu.Groups[2].Items, i => i.Key.StartsWith("production.", StringComparison.Ordinal));

        // the recommended module staff comes behind them
        await App.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var more = (await MenuAsync(TestActors.Admin(company.Id))).Groups[1].Items;
        Assert.True(more.Count > 2);
        Assert.Equal(["production.Menu.Orders", "production.Menu.Boms"], more.Take(2).Select(i => i.Key));
        Assert.Equal("Production", (await MenuAsync(TestActors.Admin(company.Id) with { Language = "en" })).Groups[1].Title);

        // the preview says where they go
        var bare = await BareCompanyAsync();
        var change = (await EditionsAsync(TestActors.Admin(bare.Id), e => e.PreviewAsync(Id))).Changes.Single(c => c.Key == "move:operations");
        Assert.Equal((EditionChangeKind.Set, "Fertigungsauftr\u00e4ge, St\u00fccklisten"), (change.Kind, change.Value));

        // in another industry they stay with the goods
        var other = await App.CreateCompanyAsync("Werk daneben " + Tag(), GrosshandelDemo.Edition);
        await App.AsAsync(TestActors.Admin(other.Id), sp => sp.GetRequiredService<Kernel.Modules.ModuleSwitchService>().EnableAsync(ModuleIds.Production, withRequirements: true));
        Assert.Contains((await MenuAsync(TestActors.Admin(other.Id))).Groups.Single(g => g.Area == ModuleArea.Goods).Items, i => i.Key == "production.Menu.Orders");
    }

    [DatabaseFact]
    public async Task Produktion_completing_an_order_books_components_out_and_the_product_in_with_the_edition_settings()
    {
        var company = await App.CreateCompanyAsync("Fertig " + Tag(), Id);
        await App.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var stock = sp.GetRequiredService<StockService>();
            var orders = sp.GetRequiredService<ProductionOrderService>();
            var part = await items.CreateAsync(new ItemInput { Name = "Rohr", Unit = "stueck", SalesPrice = 5m, TracksStock = true });
            var made = await items.CreateAsync(new ItemInput
            {
                Name = "Gestell", Unit = "stueck", SalesPrice = 90m, TracksStock = true, CustomFields = Values(("zeichnungsnummer", "Z-1"), ("aenderungsstand", "A"), ("werkstoff", "aluminium")),
            });
            Assert.Equal(PriceMode.Net, made.PriceMode);
            await stock.BookAsync(new BookingInput { ItemId = part.Id, Quantity = 10m, UnitCost = 2m });
            await sp.GetRequiredService<BomService>().SaveAsync(made.Id, new BomInput { Lines = [new BomLineInput(part.Id, 4m)] });

            var order = await orders.CreateAsync(new ProductionOrderInput { ItemId = made.Id, Quantity = 2m });
            Assert.Equal("FA-00001", order.Number);
            await orders.StartAsync(order.Id);
            await orders.CompleteAsync(order.Id, new CompleteInput { Quantity = 2m });
            Assert.Equal((2m, 2m), ((await stock.LevelAsync(part.Id))!.OnHand, (await stock.LevelAsync(made.Id))!.OnHand));

            // the setting requireComponents: two are left, four are needed
            var next = await orders.CreateAsync(new ProductionOrderInput { ItemId = made.Id, Quantity = 1m });
            await orders.StartAsync(next.Id);
            Assert.Equal("component_missing", (await Assert.ThrowsAsync<BizException>(() => orders.CompleteAsync(next.Id, new CompleteInput { Quantity = 1m }))).Code);
            Assert.Equal((2m, 2m), ((await stock.LevelAsync(part.Id))!.OnHand, (await stock.LevelAsync(made.Id))!.OnHand));

            Assert.Equal(["Stahl", "Edelstahl", "Aluminium", "Kunststoff", "Holz"], (await sp.GetRequiredService<LookupService>().ValuesAsync("custom.werkstoff")).Select(v => v.Label));
            Assert.Empty(new[] { "g", "Satz", "Karton" }.Except((await sp.GetRequiredService<LookupService>().ValuesAsync("items.unit")).Select(v => v.Label)));
        });
        Assert.Equal(["production.open", "stock.value", "reports.revenue", "invoicing.receivables"], TilesOf(await Client(TestActors.Admin(company.Id)).AssertPageAsync("/")).Take(4));
    }

    [DatabaseFact]
    public async Task The_demo_company_finished_one_order_and_waits_with_the_other_on_any_day()
    {
        foreach (var day in HardDays)
        {
            var (demo, company) = await SeededAsync<ProduktionDemo>(day, ProduktionDemo.CompanyKey);
            await using (demo)
            {
                await demo.AsAsync(TestActors.Admin(company), async sp =>
                {
                    var orders = (await sp.GetRequiredService<ProductionOrderService>().ListAsync(ListRequest.Default)).Items.OrderBy(o => o.Number, StringComparer.Ordinal).ToList();
                    Assert.Equal([("FA-00001", ProductionStatus.Completed, 10m, false), ("FA-00002", ProductionStatus.Started, 8m, true)], orders.Select(o => (o.Number, o.Status, o.Quantity, o.IsOverdue)));

                    var low = await LevelsAsync(sp, low: true);
                    Assert.Equal([(ProduktionDemo.Screws, 4m)], low);
                    Assert.Contains((ProduktionDemo.Shelf, 12m), await LevelsAsync(sp, low: false));
                });

                var invoices = await InvoicesAsync(demo, company);
                Assert.Equal(5, invoices.Count(i => i.Phase == DocumentPhase.Issued));
                Assert.Equal(invoices.OrderBy(i => i.DocumentDate).Select(i => i.Id), invoices.OrderBy(i => i.DocumentDate.Year).ThenBy(i => i.Number, StringComparer.Ordinal).Select(i => i.Id));

                // why the order waits stands under "Zu erledigen": the screw sets are late, and an invoice is
                await demo.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
                var todos = (await demo.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items;
                Assert.Contains(todos, t => t.Module == ModuleIds.Purchasing);
                Assert.Contains(todos, t => t.Module == ModuleIds.Invoicing || t.Module == ModuleIds.Payments);
            }
        }

        static async Task<List<(string, decimal)>> LevelsAsync(IServiceProvider sp, bool low) =>
            [.. (await sp.GetRequiredService<StockService>().ListAsync(ListRequest.Default)).Items.Where(r => !low || r.IsLow).Select(r => (r.ItemName, r.OnHand))];
    }

    [DatabaseFact]
    public async Task The_three_demo_companies_exist_side_by_side_and_do_not_see_each_other()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var companies = new[]
        {
            (Id: context.Get(ProduktionDemo.CompanyKey), File: FileOf(ProduktionDemo.Edition), Own: ProduktionDemo.Shelf),
            (Id: context.Get(GastronomieDemo.CompanyKey), File: FileOf(GastronomieDemo.Edition), Own: GastronomieDemo.Cake),
            (Id: context.Get(GrosshandelDemo.CompanyKey), File: FileOf(GrosshandelDemo.Edition), Own: GrosshandelDemo.Headphones),
        };
        Assert.Equal(4, companies.Select(c => c.Id).Append(context.CompanyId).Distinct().Count());
        foreach (var (id, file, own) in companies)
        {
            await demo.AsAsync(TestActors.Admin(id), async sp =>
            {
                Assert.Equal(file.Id, (await sp.GetRequiredService<EditionService>().CurrentAsync())!.Id);
                var items = sp.GetRequiredService<ItemService>();
                foreach (var name in companies.Select(c => c.Own))
                {
                    Assert.Equal(name == own ? 1 : 0, (await items.ListAsync(new ItemQuery(Search: name))).Items.Count);
                }

                // the figures are collected in the background of the app; here by hand
                await sp.GetRequiredService<ReportService>().RebuildAsync();
            });
            var wanted = file.Section(EditionRules.Home)!.Value.EnumerateArray().Select(t => t.GetString()).ToList();
            Assert.Equal(wanted, TilesOf(await demo.ClientAs(TestActors.Admin(id)).AssertPageAsync("/")).Take(wanted.Count));
        }

        // once more: nothing is added in any company
        var before = await AllAsync();
        var again = await seeder.RunAsync();
        Assert.Equal(companies.Select(c => c.Id), [again.Get(ProduktionDemo.CompanyKey), again.Get(GastronomieDemo.CompanyKey), again.Get(GrosshandelDemo.CompanyKey)]);
        Assert.Equal(before, await AllAsync());

        async Task<List<string>> AllAsync()
        {
            var all = new List<string>();
            foreach (var id in companies.Select(c => c.Id).Append(context.CompanyId))
            {
                all.AddRange((await RowsAsync(demo, id)).Select(r => $"{id} {r.Key} {r.Value}"));
            }

            return all;
        }
    }
}
