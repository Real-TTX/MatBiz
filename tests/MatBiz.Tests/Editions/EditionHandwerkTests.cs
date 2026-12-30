using System.Text.Json;
using System.Text.RegularExpressions;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Numbers;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Site;
using MatBiz.Contracts.Staff;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Site;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Projects.Business;
using MatBiz.Reports.Business;
using MatBiz.Site.Business;
using MatBiz.Staff.Business;
using MatBiz.Tests.Architecture;
using MatBiz.Tests.Support;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Editions;

/// <summary>
/// The industry "Handwerk" (B-03): its file against the modules there are, what a company made with it sees, that another industry later leaves what the company entered, and its
/// sample company.
/// </summary>
[Collection(AppCollection.Name)]
public sealed partial class EditionHandwerkTests(BizFactory app)
{
    private const string Id = HandwerkDemo.Edition;

    /// <summary>The menu of a new company: the areas in the order of the industry, by the text keys of their entries. "Projekte" (E-05) stays, last in its area.</summary>
    private static readonly (ModuleArea Area, string Title, string[] Entries)[] TradeMenu =
    [
        (ModuleArea.Sales, "Verkauf", ["contacts.Menu.Customers", "sales.Menu.Quotes", "sales.Menu.Orders", "sales.Menu.Deliveries", "invoicing.Menu.Invoices", "contacts.Menu.Suppliers"]),
        (ModuleArea.Operations, "Baustellen", ["site.Menu.Sites", "site.Menu.Measurements", "projects.Menu.Times", "projects.Menu.Projects"]),
        (ModuleArea.Goods, "Ware", ["items.Menu.Items", "stock.Menu.Stock", "purchasing.Menu.Orders", "purchasing.Menu.Receive", "purchasing.Menu.Invoices", "purchasing.Menu.Payables"]),
        (ModuleArea.Finance, "Finanzen", ["payments.Menu.OpenItems", "payments.Menu.Payments", "payments.Menu.Dunning", "tax.Module.Name", "reports.Module.Name"]),
    ];

    private IModules Modules => app.Services.GetRequiredService<IModules>();

    private static EditionFile File()
    {
        var (name, json) = EditionCatalog.Embedded(development: false).Select(s => (s.Name, s.Json)).Single(s => s.Name == Id + ".json");
        return EditionFile.Read(name, json);
    }

    // ------------------------------------------------------------------------------------------------------------- the file

    [DatabaseFact]
    public async Task Every_module_list_record_type_range_setting_and_tile_named_exists()
    {
        var file = File();
        Assert.Empty(EditionRules.Problems(file, EditionKnown.Catalog));
        Assert.Equal((Id, 1, "ruler", 3, "elektro-brandt"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));
        Assert.All(file.Modules.On.Concat(file.Modules.Recommended), id => Assert.True(Modules.Find(id) is not null, id));

        // what is not there is "not available" in the preview: nothing of this file is
        var company = await BareCompanyAsync();
        var preview = await EditionsAsync(TestActors.Admin(company.Id), e => e.PreviewAsync(Id));
        Assert.All(preview.Sections, s => Assert.True(s.IsApplied, s.Section));
        Assert.Empty(preview.Changes.Where(c => c.Kind == EditionChangeKind.Unavailable).Select(c => c.Section + ": " + c.Key));
        Assert.Equal(file.Sections.Select(s => s.Key).Order(), preview.Sections.Select(s => s.Section).Order());
        var first = preview.Changes.Single(c => c.Section == EditionRules.Menu && c.Key == EditionRules.First);
        Assert.Equal((EditionChangeKind.Set, "Zuerst im Bereich"), (first.Kind, first.Label));

        // what sends data out or costs something is only recommended
        foreach (var id in new[] { ModuleIds.Assistant, ModuleIds.Bank, ModuleIds.Service, ModuleIds.Staff })
        {
            Assert.DoesNotContain(id, file.Modules.On);
            Assert.Contains(id, file.Modules.Recommended);
        }
    }

    [Fact]
    public void The_words_are_the_same_keys_in_both_languages_and_keep_their_placeholders()
    {
        var file = File();
        Assert.Equal(file.Terms["de"].Keys.Order(StringComparer.Ordinal), file.Terms["en"].Keys.Order(StringComparer.Ordinal));
        foreach (var (language, terms) in file.Terms)
        {
            foreach (var (key, term) in terms)
            {
                var general = TextCatalog.FindInCatalog(key, language)!;
                Assert.True(general != term, $"{key} ({language}) says what the catalogue says");
                Assert.Equal(Placeholder().Matches(general).Select(m => m.Value).Order(), Placeholder().Matches(term).Select(m => m.Value).Order());
            }
        }

        // no word of the projects is left: neither in the terms nor in a text of the module the industry forgot
        Assert.DoesNotContain(file.Terms["de"], t => ProjectWords().IsMatch(t.Value));
        var texts = TextCatalog.Keys.Where(k => k.StartsWith("projects.", StringComparison.Ordinal) && ProjectWords().IsMatch(TextCatalog.FindInCatalog(k, "de")!) && !k.StartsWith("projects.Demo.", StringComparison.Ordinal));
        Assert.Empty(texts.Except(file.Terms["de"].Keys));

        // an entry the menu puts first is one a module has
        var entries = Layers.Modules.SelectMany(a => a.GetTypes()).Where(t => typeof(IBizModule).IsAssignableFrom(t) && !t.IsAbstract)
            .Select(t => ModuleManifest.Describe((IBizModule)Activator.CreateInstance(t)!)).SelectMany(m => m.Of<MenuEntry>()).Select(e => e.TitleKey).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(["site.Menu.Sites", "site.Menu.Measurements", "projects.Menu.Times"], file.MenuFirst);
        Assert.All(file.MenuFirst, key => Assert.Contains(key, entries));
    }

    // ------------------------------------------------------------------------------------------------------------- applying it

    [DatabaseFact]
    public async Task Applying_gives_the_area_Baustellen_right_after_Verkauf()
    {
        var company = await app.CreateCompanyAsync("Bau " + Tag(), Id);
        var menu = await MenuAsync(TestActors.Admin(company.Id));

        Assert.Equal(TradeMenu.Select(a => (a.Area, a.Title)), menu.Groups.Select(g => (g.Area, g.Title)));
        foreach (var (group, area) in menu.Groups.Zip(TradeMenu))
        {
            Assert.Equal(area.Entries, group.Items.Select(i => i.Key));
        }

        Assert.Equal(["Baustellen", "Aufma\u00df", "Zeiten", "Bauvorhaben intern"], menu.Groups[1].Items.Select(i => i.Title));
        Assert.Equal("Artikel & Leistungen", menu.Groups[2].Items[0].Title);
    }

    [DatabaseFact]
    public async Task The_terms_hold_for_this_company_only()
    {
        var company = await app.CreateCompanyAsync("Worte " + Tag(), Id);
        foreach (var (language, area, items, times, projects) in new[]
                 {
                     ("de", "Baustellen", "Artikel & Leistungen", "Zeiten", "Bauvorhaben intern"),
                     ("en", "Sites", "Items & services", "Time", "Internal projects"),
                 })
        {
            var admin = TestActors.Admin(company.Id) with { Language = language };
            var menu = await MenuAsync(admin);
            Assert.Equal(area, menu.Groups.Single(g => g.Area == ModuleArea.Operations).Title);
            Assert.Equal((items, times, projects), (Title(menu, "items.Menu.Items"), Title(menu, "projects.Menu.Times"), Title(menu, "projects.Menu.Projects")));
            await Client(admin).AssertPageAsync("/items", items);
            await Client(admin).AssertPageAsync("/projects", projects);
        }

        // the company beside it, of another industry, keeps the general words and the order of the modules
        var other = await app.CreateCompanyAsync("Worte daneben " + Tag(), DienstleistungDemo.Edition);
        var general = await MenuAsync(TestActors.Admin(other.Id));
        Assert.Equal("Betrieb", general.Groups.Single(g => g.Area == ModuleArea.Operations).Title);
        Assert.Equal(("Projekte", "Meine Stunden"), (Title(general, "projects.Menu.Projects"), Title(general, "projects.Menu.Times")));
        var plain = await app.CreateCompanyAsync("Worte ohne " + Tag());
        Assert.Equal("Artikel", Title(await MenuAsync(TestActors.Admin(plain.Id)), "items.Menu.Items"));

        static string Title(MenuDto menu, string key) => menu.AllItems.Single(i => i.Key == key).Title;
    }

    [DatabaseFact]
    public async Task Applying_switches_on_and_never_off_and_twice_changes_nothing()
    {
        var company = await app.CreateCompanyAsync("Neu " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);
        Assert.Equal(File().Modules.On.Order(StringComparer.Ordinal), On(company.Id));

        var again = await EditionsAsync(admin, e => e.PreviewAsync(Id));
        Assert.True(again.IsCurrent);
        Assert.Empty(again.Changes.Where(c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set).Select(c => c.Section + ": " + c.Key));
        var before = await RowsAsync(app, company.Id);
        var second = await EditionsAsync(admin, e => e.ApplyAsync(Id));
        Assert.True(second.Succeeded);
        Assert.Empty(second.Changes);
        Assert.Equal(before.Where(NoLog), (await RowsAsync(app, company.Id)).Where(NoLog));

        // a company that has more keeps it
        var other = await app.CreateCompanyAsync("Mehr " + Tag(), DienstleistungDemo.Edition);
        Assert.True((await EditionsAsync(TestActors.Admin(other.Id), e => e.ApplyAsync(Id))).Succeeded);
        Assert.Contains(ModuleIds.Subscriptions, On(other.Id));
        Assert.Empty(File().Modules.On.Except(On(other.Id)));

        static bool NoLog(KeyValuePair<string, long> table) => !table.Key.Contains("Audit", StringComparison.OrdinalIgnoreCase) && !table.Key.Contains("Event", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The company works with the industry and makes it its own; then it takes another one and comes back. Nothing it entered is lost.</summary>
    [DatabaseFact]
    public async Task Another_industry_later_leaves_what_the_company_entered()
    {
        var company = await app.CreateCompanyAsync("Wechsel " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);
        var site = await app.AsAsync(admin, async sp =>
        {
            await sp.GetRequiredService<LookupService>().SaveValueAsync("custom.gewerk", new LookupValueInput("elektro", "Starkstrom"));
            await sp.GetRequiredService<SettingsService>().SaveAsync(
                ModuleIds.Site, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { ["site.retentionPercent"] = "5", ["site.labourNote"] = "false" }));
            await sp.GetRequiredService<NumberRangeService>().SaveAsync("site.site", new NumberRangeInput("B-{NNNN}"));
            await sp.GetRequiredService<HomeLayoutService>().SetAsync([new HomeTileSetting("site.running", 1), new HomeTileSetting("kernel.todos", 2)]);
            return await sp.GetRequiredService<SiteService>().SaveAsync(new SiteInput { Name = "Dachboden", CustomFields = JsonSerializer.SerializeToElement(new { gewerk = "elektro", zugang = "Klingel 3" }) });
        });
        Assert.Equal("B-0001", site.Number);
        var (rows, on) = (await RowsAsync(app, company.Id), On(company.Id));

        foreach (var industry in new[] { DienstleistungDemo.Edition, Id })
        {
            Assert.True((await EditionsAsync(admin, e => e.ApplyAsync(industry))).Succeeded);
            Assert.Empty(on.Except(On(company.Id)));
            await app.AsAsync(admin, async sp =>
            {
                var kept = (await sp.GetRequiredService<SiteService>().FindAsync(site.Id))!;
                Assert.Equal(("B-0001", "Dachboden", 5m), (kept.Number, kept.Name, kept.RetentionPercent));
                Assert.Equal(("elektro", "Klingel 3"), (kept.CustomFields!.Value.GetProperty("gewerk").GetString(), kept.CustomFields!.Value.GetProperty("zugang").GetString()));
                Assert.Equal("Starkstrom", await sp.GetRequiredService<LookupService>().LabelAsync("custom.gewerk", "elektro"));
                var settings = sp.GetRequiredService<SettingsService>();
                Assert.Equal(("5", "false"), (await settings.ResolveAsync(ModuleIds.Site, "site.retentionPercent"), await settings.ResolveAsync(ModuleIds.Site, "site.labourNote")));
                Assert.Equal("B-{NNNN}", (await sp.GetRequiredService<NumberRangeService>().GetAsync("site.site"))!.Pattern);
                Assert.Equal(["site.running", "kernel.todos"], (await sp.GetRequiredService<HomeLayoutService>().GetAsync()).Where(t => !t.Hidden).OrderBy(t => t.SortOrder).Select(t => t.TileId).Take(2));
            });
        }

        // rows are only added
        var after = await RowsAsync(app, company.Id);
        Assert.Empty(rows.Where(r => after[r.Key] < r.Value).Select(r => r.Key));
    }

    [DatabaseFact]
    public async Task The_lists_the_fields_and_the_settings_are_there()
    {
        var company = await app.CreateCompanyAsync("Werte " + Tag(), Id);
        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            async Task<List<string>> Labels(string list) => [.. (await lookups.ValuesAsync(list)).Select(v => v.Label)];
            var units = await Labels("items.unit");
            Assert.Empty(new[] { "Stunde", "Pauschale", "m\u00b3", "lfm", "Satz", "t" }.Except(units));
            Assert.Equal(units.Count, units.Distinct().Count());
            Assert.Empty(new[] { "Empfehlung", "Bestandskunde", "Ausschreibung", "Architekt", "Notdienst" }.Except(await Labels("contacts.source")));
            Assert.Empty(new[] { "Privatkunde", "Gewerbe", "Bauunternehmen", "Hausverwaltung", "\u00d6ffentliche Hand", "Subunternehmer" }.Except(await Labels("contacts.group")));
            Assert.Equal(["Elektro", "Sanit\u00e4r", "Heizung", "Trockenbau", "Maler", "Tischler", "Dach"], await Labels("custom.gewerk"));

            var fields = sp.GetRequiredService<CustomFieldService>();
            foreach (var (record, key) in new[]
                     {
                         ("site.site", "gewerk"), ("site.site", "bauleiter"), ("site.site", "zugang"), ("contacts.contact", "freistellung-bis"), ("contacts.contact", "steuernummer-bau"),
                     })
            {
                Assert.True(await fields.FindAsync(record, key) is not null, record + ":" + key);
            }

            var settings = sp.GetRequiredService<SettingsService>();
            foreach (var (key, value) in new[]
                     {
                         ("items.priceMode", "Net"), ("items.defaultRateClass", "standard"), ("site.defaultBasis", "Measured"), ("site.labourNote", "true"), ("site.retentionPercent", "0"),
                         ("stock.issueOn", "delivery"),
                     })
            {
                Assert.Equal(value, await settings.ResolveAsync(key.Split('.')[0], key));
            }
        });

        // both forms show them
        var client = Client(TestActors.Admin(company.Id));
        Assert.Contains("Bauleitung vor Ort", await client.AssertPageAsync("/site/Edit"), StringComparison.Ordinal);
        Assert.Contains("Freistellungsbescheinigung", await client.AssertPageAsync("/contacts/Edit"), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------- words, tiles and the first records

    [DatabaseFact]
    public async Task No_page_of_the_daily_work_speaks_of_projects()
    {
        var person = await app.CreateAccountAsync();
        var company = await app.CreateCompanyAsync("Spuren " + Tag(), Id, person.PersonId);
        var admin = TestActors.Admin(company.Id);
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Staff, withRequirements: true));
        var project = await app.AsAsync(admin, sp => sp.GetRequiredService<ProjectService>().SaveAsync(new ProjectInput { Name = "Halle", HourlyRate = 58m }));
        var client = Client(admin);
        var found = new List<string>();
        foreach (var page in new[]
                 {
                     "/", "/site", "/site/Edit", "/site/Measurements", "/projects", "/projects/Edit", $"/projects/Details?id={project.Id}", "/projects/Times", "/staff", "/items", "/contacts?role=customer",
                     "/contacts/Edit", "/invoicing/Invoices", "/reports", "/Settings/Module?id=projects", "/Settings/Numbers",
                 })
        {
            found.AddRange(ProjectWords().Matches(Visible(await client.AssertPageAsync(page))).Select(m => m.Value).Distinct().Select(w => page + ": " + w));
        }

        Assert.Empty(found);
    }

    [DatabaseFact]
    public async Task The_home_page_starts_with_revenue_receivables_running_sites_and_hours()
    {
        var company = await app.CreateCompanyAsync("Heute " + Tag(), Id);
        var html = await Client(TestActors.Admin(company.Id)).AssertPageAsync("/");
        var tiles = Tile().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["reports.revenue", "invoicing.receivables", "site.running", "projects.hours"], tiles.Take(4));

        // the chart of the months comes with the first invoice (the sample company has it)
        Assert.Equal(["kernel.todos", "sales.openQuotes"], tiles.Skip(4).Take(2));
    }

    [DatabaseFact]
    public async Task The_first_site_of_the_year_is_BV_2026_001_and_prices_are_net()
    {
        var company = await app.CreateCompanyAsync("Erste " + Tag(), Id);
        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var item = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Kind = ItemKind.Goods, Name = "Leitung", Unit = "lfm", SalesPrice = 2.40m });
            var service = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Kind = ItemKind.Service, Name = "Monteurstunde", Unit = "stunde", SalesPrice = 58m });
            Assert.Equal((PriceMode.Net, TaxRateClasses.Standard, "A-00001", "L-00001"), (item.PriceMode, item.RateClass, item.Number, service.Number));
            var customer = await sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput { Name = "Hansebau", IsCustomer = true, Group = "bauunternehmen" });
            Assert.Equal("K-00001", customer.Number);

            // the industry keeps nothing back and puts nobody under reverse charge by itself
            var site = await sp.GetRequiredService<SiteService>().SaveAsync(new SiteInput { Name = "Kita", ContactId = customer.Id });
            Assert.Equal(("BV-2026-001", 0m, false), (site.Number, site.RetentionPercent, site.ReverseCharge));
        });
    }

    // ------------------------------------------------------------------------------------------------------------- the sample company

    [DatabaseFact]
    public async Task The_demo_company_has_six_sites_and_an_invoice_under_reverse_charge_without_tax()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var brandt = context.Get(HandwerkDemo.CompanyKey);
        Assert.NotEqual(context.CompanyId, brandt);
        var admin = TestActors.Admin(brandt);
        await demo.AsAsync(admin, async sp =>
        {
            var company = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            Assert.Equal((HandwerkDemo.CompanyName, "Hamburg", false), (company.Name, company.City, company.SmallBusiness));
            Assert.Equal(Id, (await sp.GetRequiredService<EditionService>().CurrentAsync())!.Id);

            // six that are open, and the finished one of the private customer
            var sites = (await sp.GetRequiredService<SiteService>().ListAsync(ListRequest.Default)).Items;
            Assert.Equal(
                [
                    ("Beleuchtung Gastraum", SiteStatus.Planned, 9600m, 0m), ("Neubau Kita Sonnenweg", SiteStatus.Running, 92000m, 18400m), ("Praxisumbau", SiteStatus.Accepted, 28000m, 21000m),
                    ("Sanierung Westfl\u00fcgel", SiteStatus.Running, 42000m, 12600m), ("Wallboxen Tiefgarage", SiteStatus.Running, 16800m, 0m), ("Wohnanlage Elbterrassen", SiteStatus.Running, 64000m, 51200m),
                ],
                sites.Where(s => s.Status != SiteStatus.Closed).OrderBy(s => s.Name, StringComparer.Ordinal).Select(s => (s.Name, s.Status, s.OrderNet!.Value, s.BilledNet ?? 0m)));
            Assert.Equal(("Wallbox Rosenweg", true), (sites.Single(s => s.Status == SiteStatus.Closed).Name, sites.Single(s => s.Status == SiteStatus.Closed).PrivateCustomer));
            Assert.All(sites, s => Assert.Matches("^BV-2026-00[1-7]$", s.Number));
            foreach (var one in sites)
            {
                var whole = (await sp.GetRequiredService<SiteService>().FindAsync(one.Id))!;
                Assert.Equal("elektro", whole.CustomFields!.Value.GetProperty("gewerk").GetString());
            }

            Assert.Equal(SiteStep.BillFinal, sites.Single(s => s.Name == "Praxisumbau").NextStep);
            Assert.Equal(SiteStep.IssueInvoice, sites.Single(s => s.Name.StartsWith("Sanierung", StringComparison.Ordinal)).NextStep);
            Assert.True(sites.Single(s => s.Name == "Beleuchtung Gastraum").StartDate > context.Today);

            // the certificate of the subcontractor, the four persons with their hours of this week
            var contacts = sp.GetRequiredService<ContactService>();
            var wulf = (await contacts.GetAsync((await contacts.PickAsync(HandwerkDemo.Subcontractor))[0].Id))!;
            Assert.Equal("2026-12-31", wulf.CustomFields!.Value.GetProperty("freistellung-bis").GetString());
            string[] team = ["Jonas Petersen", "Lea Hoffmann", "Mehmet Arslan", "Tim Schr\u00f6der"];
            var hours = (await sp.GetRequiredService<TimeService>().ListAsync(ListRequest.Default)).Items;
            Assert.Equal(team, hours.Select(h => h.PersonName).Distinct().Order(StringComparer.Ordinal));
            Assert.All(hours, h => Assert.InRange(h.WorkDate, context.Today.AddDays(-6), context.Today));
            Assert.Equal(team, (await sp.GetRequiredService<EmployeeService>().ListAsync(new EmployeeQuery())).Select(e => e.FirstName + " " + e.LastName).Order(StringComparer.Ordinal));
        });

        var invoices = await InvoicesAsync(demo, brandt);
        Assert.Equal(7, invoices.Count);
        Assert.Equal(HandwerkDemo.Hotel, Assert.Single(invoices, i => i.Phase == DocumentPhase.Draft).Contact!.Name);
        var issued = invoices.Where(i => i.Phase == DocumentPhase.Issued).ToList();
        Assert.Equal(issued.OrderBy(i => i.Number, StringComparer.Ordinal).Select(i => i.Id), issued.OrderBy(i => i.DocumentDate).Select(i => i.Id));

        // to the builders: no tax, and the paper says who owes it; to everybody else with tax
        foreach (var invoice in issued)
        {
            var builder = invoice.Contact!.Name is HandwerkDemo.Builder or HandwerkDemo.SecondBuilder;
            Assert.Equal((builder ? TaxCaseKeys.ReverseCharge : TaxCaseKeys.Taxable, builder), (invoice.TaxCase, invoice.Totals.Tax == 0m));
            Assert.Equal(builder, invoice.Notes.Any(n => n.Text.Contains("Steuerschuldnerschaft", StringComparison.Ordinal)));
            Assert.Equal(invoice.DocumentDate.AddDays(14), invoice.DueDate);
        }

        // to the private customer: the share of labour, 6 x 58 + 2 x 75 + 50 = 548 net
        var house = issued.Single(i => i.Contact!.Name == HandwerkDemo.Private);
        Assert.Equal(1788m, house.Totals.Net);
        Assert.Contains("652,12", Visible(await demo.ClientAs(admin).AssertPageAsync($"/invoicing/Invoices/Details?id={house.Id}")), StringComparison.Ordinal);

        // the figures are collected in the background of the app; here by hand
        await demo.AsAsync(admin, sp => sp.GetRequiredService<ReportService>().RebuildAsync());
        var tiles = Tile().Matches(await demo.ClientAs(admin).AssertPageAsync("/")).Select(m => m.Groups[1].Value);
        Assert.Equal(File().Section(EditionRules.Home)!.Value.EnumerateArray().Select(t => t.GetString()), tiles.Take(7));

        // once more: nothing is added in any company
        var (own, first) = (await RowsAsync(demo, brandt), await RowsAsync(demo, context.CompanyId));
        var again = await seeder.RunAsync();
        Assert.Equal((context.CompanyId, brandt), (again.CompanyId, again.Get(HandwerkDemo.CompanyKey)));
        Assert.Equal(own, await RowsAsync(demo, brandt));
        Assert.Equal(first, await RowsAsync(demo, context.CompanyId));
    }

    /// <summary>The 31st, a Sunday in the first days of a year, a Monday: the dates of the sample company fit whatever the day is.</summary>
    [DatabaseFact]
    public async Task The_demo_company_can_be_made_on_any_day()
    {
        foreach (var day in new[] { new DateTimeOffset(2027, 1, 3, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 7, 31, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 8, 31, 9, 0, 0, TimeSpan.Zero) })
        {
            await using var demo = new BizFactory();
            demo.Clock.SetUtcNow(day);
            await using var seeders = demo.Services.CreateAsyncScope();
            var context = new DemoContext(DateOnly.FromDateTime(day.Date));
            using (seeders.ServiceProvider.GetRequiredService<IBizHost>().RunAs(TestActors.System(DemoContext.DefaultCompanyId)))
            {
                await seeders.ServiceProvider.GetServices<IDemoData>().Single(d => d is HandwerkDemo).SeedAsync(context, CancellationToken.None);
            }

            var brandt = context.Get(HandwerkDemo.CompanyKey);
            var sites = await demo.AsAsync(TestActors.Admin(brandt), async sp => (await sp.GetRequiredService<SiteService>().ListAsync(ListRequest.Default)).Items);
            Assert.Equal(7, sites.Count);
            Assert.Equal(sites.Select(s => $"BV-{day.Year}-{s.Number[^3..]}"), sites.Select(s => s.Number));
            Assert.Equal(6, (await InvoicesAsync(demo, brandt)).Count(i => i.Phase == DocumentPhase.Issued));
        }
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private HttpClient Client(BizActor actor)
    {
        var client = app.ClientAs(actor);
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(actor.Language);
        return client;
    }

    private Task<MenuDto> MenuAsync(BizActor actor) => app.AsAsync(actor, sp => sp.GetRequiredService<MenuService>().BuildAsync());

    private Task<T> EditionsAsync<T>(BizActor actor, Func<EditionService, Task<T>> action) => app.AsAsync(actor, sp => action(sp.GetRequiredService<EditionService>()));

    private List<string> On(long company) => [.. Modules.On(company).Select(m => m.Id).Order(StringComparer.Ordinal)];

    /// <summary>A company nobody chose an industry for: no module is on.</summary>
    private Task<TestCompany> BareCompanyAsync() => app.AsAsync(TestActors.System(null), async sp =>
    {
        var companies = sp.GetRequiredService<CompanyService>();
        var made = await companies.CreateAsync(new CompanyInput { Name = "Nackt " + Tag() });
        return new TestCompany((await companies.IdOfAsync(made.Id))!.Value, made.Id, made.Slug);
    });

    private static Task<List<DocumentDto>> InvoicesAsync(BizFactory factory, long company) => factory.AsAsync(TestActors.System(company), async sp =>
    {
        var documents = sp.GetRequiredService<IDocuments>();
        var result = new List<DocumentDto>();
        foreach (var item in (await documents.ListAsync(new DocumentQuery(InvoicingDocuments.Invoice))).Items)
        {
            result.Add((await documents.GetAsync(item.Id))!);
        }

        return result;
    });

    /// <summary>How many rows every table has for <paramref name="company"/>.</summary>
    private static async Task<SortedDictionary<string, long>> RowsAsync(BizFactory factory, long company)
    {
        await using var connection = new NpgsqlConnection(factory.Database.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<string>();
        await using (var command = new NpgsqlCommand(
            "select quote_ident(c.table_schema) || '.' || quote_ident(c.table_name) from information_schema.columns c join information_schema.tables t using (table_schema, table_name) "
            + "where c.column_name = 'CompanyId' and t.table_type = 'BASE TABLE'", connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.True(tables.Count > 20, "the tables of the modules are found");
        var rows = new SortedDictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in tables)
        {
#pragma warning disable CA2100 // the names come from the catalogue of the database, quoted by it
            await using var command = new NpgsqlCommand($"select count(*) from {table} where \"CompanyId\" = @company", connection);
#pragma warning restore CA2100
            command.Parameters.AddWithValue("company", company);
            rows[table] = (long)(await command.ExecuteScalarAsync())!;
        }

        return rows;
    }

    /// <summary>What a person reads on a page: no scripts, no tags.</summary>
    private static string Visible(string html) => Tags().Replace(Scripts().Replace(html, " "), " ");

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\bProjekt\w*")]
    private static partial Regex ProjectWords();

    [GeneratedRegex("data-tile=\"([^\"]+)\"")]
    private static partial Regex Tile();

    [GeneratedRegex("<(script|style|svg|template)\\b.*?</\\1>", RegexOptions.Singleline)]
    private static partial Regex Scripts();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();
}
