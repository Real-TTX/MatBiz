using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pos;
using MatBiz.Contracts.Stock;
using MatBiz.Contracts.Todos;
using MatBiz.Contracts.Tracking;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Pos;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatBiz.Kernel.Todos;
using MatBiz.Pos.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Notifications;
using MatBiz.Tests.Support;
using MatBiz.Tracking.Business;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>The industry "Gastronomie" (B-04): its file, its words, food at 7 % and drinks at 19 %, batches that run out, the word about the unsigned till, and its sample company.</summary>
[Collection(AppCollection.Name)]
public sealed class EditionGastronomieTests(BizFactory app) : EditionTestBase(app)
{
    private const string Id = GastronomieDemo.Edition;

    private static readonly string[] Allergens =
    [
        "Glutenhaltiges Getreide", "Krebstiere", "Eier", "Fische", "Erdn\u00fcsse", "Sojabohnen", "Milch", "Schalenfr\u00fcchte", "Sellerie", "Senf", "Sesamsamen", "Schwefeldioxid und Sulphite", "Lupinen",
        "Weichtiere",
    ];

    private static EditionFile File() => FileOf(Id);

    [DatabaseFact]
    public async Task Every_module_list_record_type_range_setting_and_tile_named_exists()
    {
        var file = File();
        Assert.Equal((Id, 1, "grid", 5, "elbblick"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));
        await FileFitsAsync(file);
        WordsFit(file);
        Assert.Contains(ModuleIds.Sales, file.Modules.Recommended);

        // no page of the café speaks of customers beside its guests: a key that says "Kunde" has a term
        var words = new[] { "contacts.", "pos.", "payments.", "invoicing.", "reports.", "tracking.", "sales.", "bank." };
        var forgotten = TextCatalog.Keys.Where(k => words.Any(w => k.StartsWith(w, StringComparison.Ordinal)) && !k.Contains(".Demo.", StringComparison.Ordinal) && !file.Terms["de"].ContainsKey(k)
            && TextCatalog.FindInCatalog(k, "de")!.Split(' ', '.', ',', ':').Any(w => w is "Kunde" or "Kunden"));
        Assert.Empty(forgotten);

        // in English a "customer number" and a "business customer" stay, as "Kundennummer" does
        string[] stay =
        [
            "contacts.Field.IsBusiness", "contacts.Group.A", "contacts.Group.B", "contacts.Group.C", "contacts.Group.EndCustomer", "contacts.Source.Existing", "payments.Column.ContactNumber",
            "payments.Letter.Customer", "tracking.Recipients.ContactNumber",
        ];
        var english = TextCatalog.Keys.Where(k => words.Any(w => k.StartsWith(w, StringComparison.Ordinal)) && !k.Contains(".Demo.", StringComparison.Ordinal) && !stay.Contains(k) && !file.Terms["en"].ContainsKey(k)
            && TextCatalog.FindInCatalog(k, "en")!.Split(' ', '.', ',', ':').Any(w => w.ToUpperInvariant() is "CUSTOMER" or "CUSTOMERS"));
        Assert.Empty(english);
    }

    [DatabaseFact]
    public Task Applying_switches_on_and_never_off_and_twice_changes_nothing() => AppliesOnceAsync(File(), HandwerkDemo.Edition);

    [DatabaseFact]
    public async Task The_menu_has_guests_food_and_the_till_and_no_quotes()
    {
        var company = await App.CreateCompanyAsync("Karte " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);
        var menu = await MenuAsync(admin);
        Assert.Equal(["Verkauf", "Ware", "Finanzen"], menu.Groups.Select(g => g.Title));
        var titles = menu.AllItems.Select(i => i.Title).ToList();
        Assert.Empty(new[] { "G\u00e4ste", "Speisen & Getr\u00e4nke", "Kasse", "Warenlager" }.Except(titles));
        Assert.Empty(titles.Intersect(["Kunden", "Artikel", "Lager", "Angebote", "Auftr\u00e4ge"]));

        var english = (await MenuAsync(admin with { Language = "en" })).AllItems.Select(i => i.Title).ToList();
        Assert.Empty(new[] { "Guests", "Food & drinks", "Stores" }.Except(english));
        await Client(admin).AssertPageAsync("/contacts?role=customer", "G\u00e4ste");
        await Client(admin).AssertPageAsync("/items", "Speisen & Getr\u00e4nke");
    }

    [DatabaseFact]
    public async Task Gastronomie_a_new_item_is_gross_and_restaurant_food_and_a_drink_is_standard()
    {
        var company = await App.CreateCompanyAsync("Steuer " + Tag(), Id);
        await App.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            var soup = await items.CreateAsync(new ItemInput { Name = "Suppe", Unit = "portion", SalesPrice = 10.70m, CustomFields = Values(("allergene", new[] { "milch", "sellerie" }), ("lagerung", "kuehl")) });
            var wine = await items.CreateAsync(new ItemInput { Name = "Wein", Unit = "glas", SalesPrice = 5.95m, RateClass = TaxRateClasses.Standard });
            Assert.Equal((PriceMode.Gross, TaxRateClasses.RestaurantFood), (soup.PriceMode, soup.RateClass));
            Assert.Equal((PriceMode.Gross, TaxRateClasses.Standard), (wine.PriceMode, wine.RateClass));
            Assert.Equal(["milch", "sellerie"], soup.CustomFields!.Value.GetProperty("allergene").EnumerateArray().Select(v => v.GetString()));

            var till = Assert.Single(await sp.GetRequiredService<RegisterService>().ListAsync());
            await sp.GetRequiredService<ShiftService>().OpenAsync(till.Id, new PosOpenInput(50m));
            var sale = await sp.GetRequiredService<SaleService>().CompleteAsync(
                new PosSaleInput
                {
                    RegisterId = till.Id, Total = 16.65m, Lines = [new PosSaleLineInput { ItemId = soup.Id }, new PosSaleLineInput { ItemId = wine.Id }], Payments = [new PosTenderInput(TenderKind.Cash, 20m)],
                },
                "beide");
            Assert.Equal([(7m, 10m, 0.70m, 10.70m), (19m, 5m, 0.95m, 5.95m)], sale.Taxes.OrderBy(t => t.Percent).Select(t => (t.Percent, t.Net, t.Tax, t.Gross)));
            Assert.Equal((3.35m, true), (sale.Change, sale.IsTraining));
            Assert.StartsWith("KB-2026-", sale.Number, StringComparison.Ordinal);
            Assert.False(sp.GetRequiredService<SaleService>().AsksCustomer);
        });
    }

    [DatabaseFact]
    public async Task Gastronomie_an_expired_batch_cannot_be_sold_and_three_days_before_it_shows_on_the_home_page()
    {
        await using var demo = new BizFactory();
        var company = await demo.CreateCompanyAsync("Haltbar " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);
        var (cake, till) = await demo.AsAsync(admin, async sp =>
        {
            var item = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Torte", Unit = "portion", SalesPrice = 4m, TracksStock = true });
            var today = await sp.GetRequiredService<ItemService>().TodayAsync();
            await sp.GetRequiredService<TrackingSetupService>().SetAsync(item.Id, new TrackingSetupInput(TrackingMode.Batch, BestBeforeRequired: true));
            await sp.GetRequiredService<StockService>().BookAsync(new BookingInput { ItemId = item.Id, Quantity = 8m, UnitCost = 1m, Extensions = Batch("T-1", today.AddDays(4)) });
            var register = Assert.Single(await sp.GetRequiredService<RegisterService>().ListAsync());
            await sp.GetRequiredService<ShiftService>().OpenAsync(register.Id, new PosOpenInput(50m));
            return (item.Id, register.Id);
        });

        // the batches follow the stock with its events
        await demo.DispatchAsync();
        Assert.Equal((0, 0), await ExpiringAsync());
        demo.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal((0, 1), await ExpiringAsync());
        var html = await demo.ClientAs(admin).AssertPageAsync("/");
        Assert.Equal(["pos.today", "reports.revenue", "tracking.expiring", "stock.value"], TilesOf(html).Take(4));
        await SellAsync("1");
        await demo.DispatchAsync();

        // the last day is still good, the next one is not
        demo.Clock.Advance(TimeSpan.FromDays(3));
        await SellAsync("2");
        await demo.DispatchAsync();
        demo.Clock.Advance(TimeSpan.FromDays(1));
        var refused = await Assert.ThrowsAnyAsync<BizException>(() => SellAsync("3"));
        Assert.Contains("T-1", Text.In("de", refused.TextKey, [.. refused.Args]), StringComparison.Ordinal);
        Assert.Equal((1, 0), await ExpiringAsync());
        Assert.Equal(6m, await demo.AsAsync(admin, async sp => (await sp.GetRequiredService<StockService>().LevelAsync(cake))!.OnHand));

        Task<PosSaleDto> SellAsync(string key) => demo.AsAsync(admin, sp => sp.GetRequiredService<SaleService>().CompleteAsync(
            new PosSaleInput { RegisterId = till, Total = 4m, Lines = [new PosSaleLineInput { ItemId = cake, Extensions = Batch("T-1") }], Payments = [new PosTenderInput(TenderKind.Cash, 4m)] }, key));

        Task<(int Expired, int Expiring)> ExpiringAsync() => demo.AsAsync(admin, async sp =>
        {
            var summary = await sp.GetRequiredService<BatchService>().SummaryAsync();
            return (summary.Expired, summary.Expiring);
        });
    }

    [DatabaseFact]
    public async Task The_page_Module_and_the_preview_say_that_the_till_is_for_practice()
    {
        const string Practice = "Nur zum \u00dcben";
        var company = await App.CreateCompanyAsync("Signatur " + Tag(), HandwerkDemo.Edition);
        var client = Client(TestActors.Admin(company.Id));
        Assert.Contains(Practice, await client.AssertPageAsync("/Settings/Modules/Edition?id=" + Id), StringComparison.Ordinal);
        Assert.DoesNotContain(Practice, await client.AssertPageAsync("/Settings/Modules/Edition?id=" + GrosshandelDemo.Edition), StringComparison.Ordinal);

        // a new company hears it before it exists: only beside this industry, and not in a country without the duty
        const string Hint = "data-edition-practice";
        var create = await client.AssertPageAsync("/Settings/Companies/Edit");
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(create, Hint));
        Assert.Matches("(?s)data-edition-preview=\"gastronomie\"[^<]*<strong " + Hint + ">" + Practice, create);
        using (var austria = await client.PostFormAsync("/Settings/Companies/Edit", new Dictionary<string, string> { ["Name"] = string.Empty, ["Country"] = "AT", ["Edition"] = Id }))
        {
            Assert.DoesNotContain(Hint, await austria.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var modules = await client.AssertPageAsync("/Settings/Modules");
        Assert.Contains(Practice, modules, StringComparison.Ordinal);

        // the industries in the order of the mock-up, own choice last
        var cards = System.Text.RegularExpressions.Regex.Matches(modules, "data-edition=\"([a-z]*)\"").Select(m => m.Groups[1].Value).Where(id => id is not ("werkstatt" or "muster")).ToList();
        Assert.Equal(["dienstleistung", "handwerk", "produktion", "gastronomie", "grosshandel", string.Empty], cards);
    }

    [DatabaseFact]
    public async Task The_lists_and_the_settings_are_there()
    {
        var company = await App.CreateCompanyAsync("Listen " + Tag(), Id);
        await App.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            Assert.Equal(Allergens, (await lookups.ValuesAsync("custom.allergen")).Select(v => v.Label));
            Assert.Equal(["Trocken", "K\u00fchl", "Tiefk\u00fchl"], (await lookups.ValuesAsync("custom.lagerung")).Select(v => v.Label));
            Assert.Empty(new[] { "Portion", "Glas", "Flasche", "Kiste", "Fass" }.Except((await lookups.ValuesAsync("items.unit")).Select(v => v.Label)));
            var settings = sp.GetRequiredService<SettingsService>();
            foreach (var (key, value) in new[]
                     {
                         ("items.priceMode", "Gross"), ("items.defaultRateClass", "restaurant-food"), ("tracking.warnDays", "3"), ("tracking.blockExpired", "true"), ("pos.askCustomer", "false"),
                     })
            {
                Assert.Equal(value, await settings.ResolveAsync(key.Split('.')[0], key));
            }
        });
        Assert.Contains("Allergene", await Client(TestActors.Admin(company.Id)).AssertPageAsync("/items/Edit"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_demo_company_has_ten_items_two_batches_and_five_training_receipts_on_any_day()
    {
        foreach (var day in HardDays)
        {
            var (demo, company) = await SeededAsync<GastronomieDemo>(day, GastronomieDemo.CompanyKey);
            await using (demo)
            {
                // as the running app does: the batches follow the stock
                await demo.DispatchAsync();
                await demo.AsAsync(TestActors.Admin(company), async sp =>
                {
                    var items = sp.GetRequiredService<ItemService>();
                    var card = (await items.ListAsync(new ItemQuery())).Items;
                    Assert.Equal(10, card.Count);
                    foreach (var one in card)
                    {
                        var item = (await items.GetAsync(one.Id))!;
                        Assert.Equal((PriceMode.Gross, item.Category == "Speisen" ? TaxRateClasses.RestaurantFood : TaxRateClasses.Standard), (item.PriceMode, item.RateClass));
                    }

                    var today = DateOnly.FromDateTime(day.Date);
                    var expiring = Assert.Single(await sp.GetRequiredService<BatchService>().ExpiringAsync());
                    Assert.Equal((GastronomieDemo.CakeBatch, today.AddDays(2), 22m), (expiring.Number, expiring.BestBefore, expiring.OnHand));
                    var bottles = Assert.Single((await sp.GetRequiredService<BatchService>().ListAsync(ListRequest.Default)).Items, b => b.Number == GastronomieDemo.SpritzerBatch);
                    Assert.Equal((71m, false), (bottles.OnHand, bottles.IsExpiring));

                    var sales = (await sp.GetRequiredService<SaleService>().ListAsync(ListRequest.Default)).Items;
                    Assert.Equal(5, sales.Count);
                    Assert.All(sales, s => Assert.True(s.IsTraining));
                    var whole = new List<PosSaleDto>();
                    foreach (var sale in sales)
                    {
                        whole.Add((await sp.GetRequiredService<SaleService>().FindAsync(sale.Id))!);
                    }

                    Assert.Contains(whole, s => s.Taxes.Count == 2);
                    Assert.All(whole, s => Assert.False(s.StockPending));
                    Assert.Equal(6.10m + 12.50m + 7.80m + 16.60m + 6.90m, whole.Sum(s => s.Tendered - s.Change));
                    Assert.True(await sp.GetRequiredService<SaleService>().IsPracticeAsync());
                });

                Assert.Equal(4, (await InvoicesAsync(demo, company)).Count(i => i.Phase == DocumentPhase.Issued && i.Totals.Tax > 0m));

                // the cake that must go is not alone: the next one comes today
                await demo.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
                var todos = (await demo.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items;
                Assert.Contains(todos, t => t.Module == ModuleIds.Purchasing);
                Assert.DoesNotContain(todos, t => t.Module == ModuleIds.Tracking);
            }
        }
    }

    private static Dictionary<string, JsonElement> Batch(string number, DateOnly? bestBefore = null) => new()
    {
        [TrackingNames.Numbers] = JsonSerializer.SerializeToElement(bestBefore is { } day
            ? new Dictionary<string, string> { ["batch1"] = number, ["bestBefore1"] = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }
            : new Dictionary<string, string> { ["batch1"] = number }),
    };
}
