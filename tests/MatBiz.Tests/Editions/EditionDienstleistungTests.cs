using System.Text.RegularExpressions;
using MatBiz.Contacts.Business;
using MatBiz.Contracts;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Projects;
using MatBiz.Contracts.Purchasing;
using MatBiz.Contracts.Sales;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Shell;
using MatBiz.Contracts.Subscriptions;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Kernel.Texts;
using MatBiz.Projects.Business;
using MatBiz.Reports.Business;
using MatBiz.Subscriptions.Business;
using MatBiz.Tests.Architecture;
using MatBiz.Tests.Support;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MatBiz.Tests.Editions;

/// <summary>
/// The industry "Dienstleistung" (B-02): its file against the modules there are, what a company made with it sees and can do, and its sample company.
/// The pattern for the industries after it: change <see cref="Id"/>, the menus and the words.
/// </summary>
[Collection(AppCollection.Name)]
public sealed partial class EditionDienstleistungTests(BizFactory app)
{
    private const string Id = DienstleistungDemo.Edition;

    /// <summary>The menu without the stock: the areas in the order of the industry, by the text keys of their entries.</summary>
    private static readonly (ModuleArea Area, string[] Entries)[] ServiceMenu =
    [
        (ModuleArea.Sales, ["contacts.Menu.Customers", "sales.Menu.Quotes", "sales.Menu.Orders", "invoicing.Menu.Invoices", "subscriptions.Menu"]),
        (ModuleArea.Operations, ["projects.Menu.Projects", "projects.Menu.Times"]),
        (ModuleArea.Goods, ["items.Menu.Items", "contacts.Menu.Suppliers", "purchasing.Menu.Orders", "purchasing.Menu.Invoices", "purchasing.Menu.Payables"]),
        (ModuleArea.Finance, ["payments.Menu.OpenItems", "payments.Menu.Payments", "payments.Menu.Dunning", "tax.Module.Name", "reports.Module.Name"]),
    ];

    private IModules Modules => app.Services.GetRequiredService<IModules>();

    private static EditionFile File()
    {
        var (name, json) = EditionCatalog.Embedded(development: false).Select(s => (s.Name, s.Json)).Single(s => s.Name == Id + ".json");
        return EditionFile.Read(name, json);
    }

    // ------------------------------------------------------------------------------------------------------------- the file

    [DatabaseFact]
    public async Task The_file_is_valid_and_names_only_known_modules_lists_fields_ranges_and_tiles()
    {
        var file = File();
        Assert.Empty(EditionRules.Problems(file, EditionKnown.Catalog));
        Assert.Equal((Id, 1, "briefcase", 2, "nordkurs"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));
        Assert.All(file.Modules.On.Concat(file.Modules.Recommended).Concat(file.MenuWithout.Keys), id => Assert.True(Modules.Find(id) is not null, id));

        // what is not there is "not available" in the preview: nothing of this file is
        var company = await app.CreateCompanyAsync("Datei " + Tag());
        var preview = await EditionsAsync(TestActors.Admin(company.Id), e => e.PreviewAsync(Id));
        Assert.All(preview.Sections, s => Assert.True(s.IsApplied, s.Section));
        Assert.Empty(preview.Changes.Where(c => c.Kind == EditionChangeKind.Unavailable).Select(c => c.Section + ": " + c.Key));
        Assert.Equal(file.Sections.Select(s => s.Key).Order(), preview.Sections.Select(s => s.Section).Order());

        // the assistant is only recommended, and the preview says what the menu leaves out
        Assert.DoesNotContain(ModuleIds.Assistant, file.Modules.On);
        Assert.Contains(ModuleIds.Assistant, file.Modules.Recommended);
        var fresh = await EditionsAsync(TestActors.Admin((await BareCompanyAsync()).Id), e => e.PreviewAsync(Id));
        var hidden = fresh.Changes.Single(c => c.Key == "without:stock");
        Assert.Equal((EditionChangeKind.Set, "Ausgeblendet ohne Lager & Bestand", "Lieferscheine, Wareneingang"), (hidden.Kind, hidden.Label, hidden.Value));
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

        // no word of the goods is left in them
        Assert.DoesNotContain(file.Terms["de"], t => t.Key != "items.Range.Goods" && GoodsWords().IsMatch(t.Value));

        // an entry the menu leaves out is one a module has
        var entries = Layers.Modules.SelectMany(a => a.GetTypes()).Where(t => typeof(IBizModule).IsAssignableFrom(t) && !t.IsAbstract)
            .Select(t => ModuleManifest.Describe((IBizModule)Activator.CreateInstance(t)!)).SelectMany(m => m.Of<MenuEntry>()).Select(e => e.TitleKey).ToHashSet(StringComparer.Ordinal);
        Assert.All(file.MenuWithout.Values.SelectMany(v => v), key => Assert.Contains(key, entries));
    }

    // ------------------------------------------------------------------------------------------------------------- applying it

    [DatabaseFact]
    public async Task Applying_to_an_empty_company_leaves_stock_off_and_shows_the_service_menu()
    {
        var company = await app.CreateCompanyAsync("Leer " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);

        Assert.Equal(File().Modules.On.Order(StringComparer.Ordinal), Modules.On(company.Id).Select(m => m.Id).Order(StringComparer.Ordinal));
        Assert.False(Modules.IsOn(ModuleIds.Stock, company.Id));
        var menu = await MenuAsync(admin);
        Assert.Equal(ServiceMenu.Select(a => a.Area), menu.Groups.Select(g => g.Area));
        foreach (var (group, entries) in menu.Groups.Zip(ServiceMenu, (g, a) => (g, a.Entries)))
        {
            Assert.Equal(entries, group.Items.Select(i => i.Key));
        }

        Assert.Equal(["Verkauf", "Betrieb", "Leistungen & Einkauf", "Finanzen"], menu.Groups.Select(g => g.Title));

        // only the menu: the page stays, for whoever has its address
        await app.ClientAs(admin).AssertPageAsync("/purchasing/Receive");

        // with the stock on its entries are there, and the two that were left out
        await app.AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Stock, withRequirements: true));
        var keys = (await MenuAsync(admin)).AllItems.Select(i => i.Key).ToList();
        Assert.Contains("sales.Menu.Deliveries", keys);
        Assert.Contains("purchasing.Menu.Receive", keys);
        Assert.Contains(keys, k => k.StartsWith("stock.", StringComparison.Ordinal));

        // another company without an industry has them without the stock (W-02, W-03)
        var other = await app.CreateCompanyAsync("Andere " + Tag());
        await app.SwitchOffAsync(TestActors.Admin(other.Id), ModuleIds.Stock);
        Assert.Contains((await MenuAsync(TestActors.Admin(other.Id))).AllItems, i => i.Key == "sales.Menu.Deliveries");

        // suppliers stand with the purchasing while that is on, else with the customers
        await app.SwitchOffAsync(TestActors.Admin(other.Id), ModuleIds.Purchasing);
        Assert.Equal(ModuleArea.Sales, (await MenuAsync(TestActors.Admin(other.Id))).Groups.Single(g => g.Items.Any(i => i.Key == "contacts.Menu.Suppliers")).Area);
    }

    [DatabaseFact]
    public async Task A_company_that_already_uses_stock_keeps_it_after_applying()
    {
        var company = await app.CreateCompanyAsync("Lager " + Tag());
        var admin = TestActors.Admin(company.Id);
        Assert.True(Modules.IsOn(ModuleIds.Stock, company.Id));

        var result = await EditionsAsync(admin, e => e.ApplyAsync(Id));

        Assert.True(result.Succeeded, string.Join(" ", result.Problems.Select(p => p.Message)));
        Assert.True(Modules.IsOn(ModuleIds.Stock, company.Id));
        Assert.True(Modules.IsOn(ModuleIds.Projects, company.Id));
        var keys = (await MenuAsync(admin)).AllItems.Select(i => i.Key).ToList();
        Assert.Contains("purchasing.Menu.Receive", keys);
        Assert.Contains(keys, k => k.StartsWith("stock.", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task Applying_twice_changes_nothing()
    {
        var company = await app.CreateCompanyAsync("Zweimal " + Tag(), Id);
        var admin = TestActors.Admin(company.Id);

        var again = await EditionsAsync(admin, e => e.PreviewAsync(Id));
        Assert.True(again.IsCurrent);
        Assert.Empty(again.Changes.Where(c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set).Select(c => c.Section + ": " + c.Key));
        var before = await RowsAsync(app, company.Id);
        var second = await EditionsAsync(admin, e => e.ApplyAsync(Id));
        Assert.True(second.Succeeded);
        Assert.Empty(second.Changes);
        Assert.Equal(before.Where(NoLog), (await RowsAsync(app, company.Id)).Where(NoLog));

        static bool NoLog(KeyValuePair<string, long> table) => !table.Key.Contains("Audit", StringComparison.OrdinalIgnoreCase) && !table.Key.Contains("Event", StringComparison.OrdinalIgnoreCase);
    }

    [DatabaseFact]
    public async Task The_lists_the_fields_and_the_settings_are_there()
    {
        var company = await app.CreateCompanyAsync("Werte " + Tag(), Id);
        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            async Task<List<string>> Labels(string list) => [.. (await lookups.ValuesAsync(list)).Select(v => v.Label)];
            Assert.Empty(new[] { "Stunde", "Tag", "Monat", "km", "halber Tag" }.Except(await Labels("items.unit")));
            Assert.Empty(new[] { "Empfehlung", "Netzwerk", "Ausschreibung" }.Except(await Labels("contacts.source")));
            Assert.Empty(new[] { "Einzelauftrag", "Rahmenvertrag", "Retainer", "Partner" }.Except(await Labels("contacts.group")));
            Assert.Equal(["Beratung", "Konzept", "Umsetzung", "Abstimmung", "Reisezeit", "Support"], await Labels("custom.taetigkeit"));

            var fields = sp.GetRequiredService<CustomFieldService>();
            foreach (var (record, key) in new[]
                     {
                         ("contacts.contact", "bestellnummer-noetig"), ("contacts.contact", "rechnungsweg"), ("projects.project", "taetigkeit"), ("projects.project", "kundenreferenz"),
                         ("projects.project", "kostenstelle"),
                     })
            {
                Assert.True(await fields.FindAsync(record, key) is not null, record + ":" + key);
            }

            var settings = sp.GetRequiredService<SettingsService>();
            foreach (var (key, value) in new[]
                     {
                         ("items.defaultKind", "Service"), ("items.priceMode", "Net"), ("projects.billingGrouping", "PerPerson"), ("projects.budgetWarnPercent", "80"),
                         ("subscriptions.autoIssueDefault", "true"), ("subscriptions.autoSendDefault", "false"), ("subscriptions.noticeDays", "3"), ("subscriptions.contractNoticeDays", "30"),
                     })
            {
                Assert.Equal(value, await settings.ResolveAsync(key.Split('.')[0], key));
            }
        });
    }

    // ------------------------------------------------------------------------------------------------------------- words and tiles

    [DatabaseFact]
    public async Task The_terms_say_Leistungen_in_german_and_Services_in_english()
    {
        var company = await app.CreateCompanyAsync("Worte " + Tag(), Id);
        foreach (var (language, title, created) in new[] { ("de", "Leistungen", "Neue Leistung"), ("en", "Services", "New service") })
        {
            var admin = TestActors.Admin(company.Id) with { Language = language };
            Assert.Equal(title, (await MenuAsync(admin)).AllItems.Single(i => i.Key == "items.Menu.Items").Title);
            Assert.Equal(created, (await app.AsAsync(admin, sp => sp.GetRequiredService<MenuService>().CreateEntriesAsync())).Single(e => e.ModuleId == ModuleIds.Items).Title);
            await Client(admin).AssertPageAsync("/items", title);
        }

        // the company beside it keeps the general words
        var other = await app.CreateCompanyAsync("Worte daneben " + Tag());
        await Client(TestActors.Admin(other.Id)).AssertPageAsync("/items", "Artikel");
    }

    [DatabaseFact]
    public async Task No_page_of_the_daily_work_speaks_of_goods_or_the_stock()
    {
        var company = await app.CreateCompanyAsync("Spuren " + Tag(), Id);
        var client = Client(TestActors.Admin(company.Id));
        var found = new List<string>();
        foreach (var page in new[]
                 {
                     "/", "/items", "/items/Categories", "/contacts?role=customer", "/contacts/Edit", "/sales/Quotes", "/sales/Quotes/Edit", "/sales/Orders", "/sales/Orders/Edit", "/invoicing/Invoices",
                     "/invoicing/Invoices/Edit", "/projects", "/projects/Edit", "/projects/Times", "/subscriptions", "/subscriptions/Edit", "/payments/OpenItems", "/payments/Payments", "/tax", "/reports",
                     "/Settings/Module?id=items",
                 })
        {
            // a service company may sell goods too: the kind "Ware" can be chosen and filtered
            var words = GoodsWords().Matches(Visible(await client.AssertPageAsync(page))).Select(m => m.Value).Distinct().Where(w => w != "Ware" || !page.Contains("items", StringComparison.Ordinal));
            found.AddRange(words.Select(w => page + ": " + w));
        }

        Assert.Empty(found);
    }

    [DatabaseFact]
    public async Task The_home_page_starts_with_revenue_receivables_open_hours_and_recurring_revenue()
    {
        var company = await app.CreateCompanyAsync("Heute " + Tag(), Id);
        var html = await Client(TestActors.Admin(company.Id)).AssertPageAsync("/");
        var tiles = Tile().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(["reports.revenue", "invoicing.receivables", "projects.hours", "subscriptions.revenue"], tiles.Take(4));

        // the chart of the months comes with the first invoice (the sample company has it)
        Assert.Equal(["kernel.todos", "sales.openQuotes"], tiles.Skip(4).Take(2));
    }

    // ------------------------------------------------------------------------------------------------------------- the work of such a company

    [DatabaseFact]
    public async Task Hours_and_a_subscription_become_invoices()
    {
        var person = await app.CreateAccountAsync();
        var company = await app.CreateCompanyAsync("Arbeit " + Tag(), Id, person.PersonId);
        var admin = TestActors.Admin(company.Id);
        var today = DateOnly.FromDateTime(app.Clock.GetUtcNow().Date);

        // the form of a new service starts as one, with the number of a service
        var form = await Client(admin).AssertPageAsync("/items/Edit", "Neue Leistung");
        Assert.Matches("<input[^>]*name=\"Kind\"[^>]*value=\"Service\"", form);
        Assert.Contains("Die Leistung bekommt L-00001", form, StringComparison.Ordinal);
        Assert.Matches("<input[^>]*name=\"Unit\"[^>]*value=\"stunde\"", form);

        // what an invoice has to say about the company
        await app.AsAsync(admin, async sp =>
        {
            var companies = sp.GetRequiredService<CompanyService>();
            var master = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            await companies.SaveAsync(
                master.Id,
                master.ToInput() with { Street = "Kai 1", PostalCode = "22767", City = "Hamburg", Country = "DE", Email = "rechnung@arbeit.example", Phone = "+49 40 1", TaxNumber = "27/123/45678", VatId = "DE305511829" },
                master.Revision);
            await companies.SaveBankAccountAsync(new BankAccountInput(null, "Hausbank", "Commerzbank", "DE89 3704 0044 0532 0130 00", "COBADEFFXXX", null, true), null);
        });

        var (customer, service, care) = await app.AsAsync(admin, async sp =>
        {
            var items = sp.GetRequiredService<ItemService>();
            return (
                await sp.GetRequiredService<ContactService>().CreateAsync(new ContactInput { Name = "Hotel Beispiel", IsCustomer = true, Street = "Weg 1", PostalCode = "20359", City = "Hamburg", Group = "rahmenvertrag" }),
                await items.CreateAsync(new ItemInput { Kind = ItemKind.Service, Name = "Beratung", Unit = "stunde", SalesPrice = 120m }),
                await items.CreateAsync(new ItemInput { Kind = ItemKind.Service, Name = "Betreuung", Unit = "monat", SalesPrice = 450m }));
        });
        Assert.Equal(("K-00001", "L-00001", "L-00002"), (customer.Number, service.Number, care.Number));
        Assert.False(service.TracksStock);

        // hours on a project, one line per person, due in 14 days
        var bill = await app.AsAsync(admin, async sp =>
        {
            var project = await sp.GetRequiredService<ProjectService>().SaveAsync(new ProjectInput { Name = "Projekt", ContactId = customer.Id, HourlyRate = 120m, ItemId = service.Id });
            Assert.Equal("P-00001", project.Number);
            var times = sp.GetRequiredService<TimeService>();
            foreach (var hours in new[] { 2m, 1.5m })
            {
                await times.BookAsync(new TimeInput { ProjectId = project.Id, PersonId = person.PersonId, WorkDate = today, Hours = hours, Description = "Arbeit" });
            }

            var run = (await sp.GetRequiredService<ProjectBillingService>().BillAsync(project.Id, new BillingInput())).Run;
            var documents = sp.GetRequiredService<IDocuments>();
            var draft = (await documents.GetAsync(run.DocumentId))!;
            return await documents.TransitionAsync(draft.Id, InvoiceActions.Issue, draft.Revision);
        });
        var line = Assert.Single(bill.Lines);
        Assert.Equal(("Beratung", 3.5m, "Std.", 120m), (line.Name, line.Quantity, line.Unit, line.UnitPrice));
        Assert.Equal(("RE-2026-0001", 420m, 499.80m), (bill.Number, bill.Totals.Net, bill.Totals.Gross));
        Assert.Equal(today.AddDays(14), bill.DueDate);

        // a subscription issues its invoices by itself and sends none: the defaults of the industry
        var made = await app.AsAsync(admin, sp => sp.GetRequiredService<SubscriptionService>().SaveAsync(
            new SubscriptionInput
            {
                Name = "Betreuung", ContactId = customer.Id, StartDate = today, Start = true,
                Lines = [new DocumentLineInput { ItemId = care.Id, ItemNumber = care.Number, Name = care.Name, Quantity = 1m, Unit = "Monat", UnitPrice = 450m, RateClass = TaxRateClasses.Standard }],
            },
            null));
        Assert.Equal((true, false), (made.AutoIssue, made.AutoSend));
        Assert.Equal(1, await app.AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<SubscriptionRunner>().RunDueAsync()));
        var second = (await InvoicesAsync(app, company.Id)).Single(i => i.Number == "RE-2026-0002");
        Assert.Equal((DocumentPhase.Issued, 450m, today.AddDays(14)), (second.Phase, second.Totals.Net, second.DueDate));

        // both are in the revenue, and nothing of it went near the stock
        await app.AsAsync(admin, sp => sp.GetRequiredService<ReportService>().RebuildAsync());
        var home = Visible(await Client(admin).AssertPageAsync("/"));
        Assert.Contains("870,00", home, StringComparison.Ordinal);
        Assert.False(Modules.IsOn(ModuleIds.Stock, company.Id));
    }

    // ------------------------------------------------------------------------------------------------------------- the sample company

    [DatabaseFact]
    public async Task The_demo_company_has_a_project_over_budget_a_running_subscription_and_an_eu_service_invoice()
    {
        await using var demo = new BizFactory();
        var seeder = demo.Services.GetRequiredService<DemoSeeder>();
        var context = await seeder.RunAsync();
        var nordkurs = context.Get(DienstleistungDemo.CompanyKey);
        Assert.NotEqual(context.CompanyId, nordkurs);
        await demo.AsAsync(TestActors.Admin(nordkurs), async sp =>
        {
            var company = await sp.GetRequiredService<ICompanyReader>().CurrentAsync();
            Assert.Equal((DienstleistungDemo.CompanyName, "Hamburg", false), (company.Name, company.City, company.SmallBusiness));
            Assert.Equal(Id, (await sp.GetRequiredService<EditionService>().CurrentAsync())!.Id);

            // the project that is under way, partly on an invoice, and the one over its budget
            var projects = (await sp.GetRequiredService<ProjectService>().ListAsync(ListRequest.Default)).Items;
            var software = projects.Single(p => p.Number == "P-00001");
            Assert.Equal(("Einf\u00fchrung Warenwirtschaft", 80m, false), (software.Name, software.BudgetHours, software.IsOverBudget));
            Assert.True(software.UnbilledHours > 0m && software.UnbilledHours < software.BookedHours);
            var website = projects.Single(p => p.Number == "P-00002");
            Assert.True(website is { IsOverBudget: true, UsedPercent: > 100 });
            var hours = (await sp.GetRequiredService<TimeService>().ListAsync(ListRequest.Default)).Items;
            Assert.Equal(["Jonas Petersen", "Mara Lindqvist"], hours.Select(h => h.PersonName).Distinct().Order());

            // the subscription runs: its first month by hand, the one of today by the runner, the next in a month
            var subscription = Assert.Single((await sp.GetRequiredService<SubscriptionService>().ListAsync(ListRequest.Default)).Items);
            Assert.Equal((SubscriptionStatus.Active, 12, 12, 30, 1), (subscription.Status, subscription.MinimumTermMonths, subscription.RenewalMonths, subscription.NoticeDays, subscription.CreatedCount));
            Assert.Equal(context.Today.AddMonths(1), subscription.NextRunDate);
            Assert.Null(subscription.LastError);
        });

        var invoices = await InvoicesAsync(demo, nordkurs);
        Assert.Equal(2, invoices.Count(i => i.Contact!.Name == DienstleistungDemo.Studio && i.Totals.Net == 450m));
        Assert.All(invoices, i => Assert.Equal(DocumentPhase.Issued, i.Phase));
        Assert.Equal(invoices.OrderBy(i => i.Number, StringComparer.Ordinal).Select(i => i.Id), invoices.OrderBy(i => i.DocumentDate).ThenBy(i => i.Number, StringComparer.Ordinal).Select(i => i.Id));

        // to Austria: no tax, and the paper says who owes it
        var abroad = invoices.Single(i => i.Contact!.Name == DienstleistungDemo.Abroad);
        Assert.Equal((TaxCaseKeys.EuService, 0m), (abroad.TaxCase, abroad.Totals.Tax));
        Assert.Contains(abroad.Notes, n => n.Text.Contains("Steuerschuldnerschaft", StringComparison.Ordinal));

        // something is overdue and a quote is open, so "Zu erledigen" has something to say; the invoice that was paid is not among them
        var client = demo.ClientAs(TestActors.Admin(nordkurs));
        Assert.Contains(invoices, i => i.Contact!.Name == DienstleistungDemo.Practice && i.DueDate < context.Today);
        Assert.Contains(DienstleistungDemo.Practice, await client.AssertPageAsync("/payments/OpenItems"), StringComparison.Ordinal);
        Assert.Contains("AN-", await client.AssertPageAsync("/sales/Quotes"), StringComparison.Ordinal);

        // the figures are collected in the background of the app; here by hand
        await demo.AsAsync(TestActors.Admin(nordkurs), sp => sp.GetRequiredService<ReportService>().RebuildAsync());
        var tiles = Tile().Matches(await client.AssertPageAsync("/")).Select(m => m.Groups[1].Value);
        Assert.Equal(["reports.revenue", "invoicing.receivables", "projects.hours", "subscriptions.revenue", "reports.revenueByMonth", "kernel.todos", "sales.openQuotes"], tiles.Take(7));

        // once more: nothing is added in either company, and the ids of Klangwerk are its own
        var (own, first) = (await RowsAsync(demo, nordkurs), await InvoicesAsync(demo, context.CompanyId));
        var again = await seeder.RunAsync();
        Assert.Equal((context.CompanyId, nordkurs), (again.CompanyId, again.Get(DienstleistungDemo.CompanyKey)));
        Assert.Equal(own, await RowsAsync(demo, nordkurs));
        Assert.Equal(first.Select(i => i.Id), (await InvoicesAsync(demo, context.CompanyId)).Select(i => i.Id));
        Assert.DoesNotContain(first, i => i.Contact!.Name == DienstleistungDemo.Studio);
        Assert.False(demo.Services.GetRequiredService<IModules>().IsOn(ModuleIds.Stock, nordkurs));
    }

    /// <summary>The 31st and the first days of a year: the dates of the sample company fit whatever the day is.</summary>
    [DatabaseFact]
    public async Task The_demo_company_can_be_made_on_any_day()
    {
        foreach (var day in new[] { new DateTimeOffset(2027, 1, 3, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 7, 31, 9, 0, 0, TimeSpan.Zero) })
        {
            await using var demo = new BizFactory();
            demo.Clock.SetUtcNow(day > demo.Clock.GetUtcNow() ? day : throw new InvalidOperationException("The clock only goes forward."));
            var seeders = demo.Services.CreateAsyncScope();
            await using (seeders)
            {
                var context = new DemoContext(DateOnly.FromDateTime(day.Date));
                using (seeders.ServiceProvider.GetRequiredService<IBizHost>().RunAs(TestActors.System(DemoContext.DefaultCompanyId)))
                {
                    await seeders.ServiceProvider.GetServices<IDemoData>().Single(d => d is DienstleistungDemo).SeedAsync(context, CancellationToken.None);
                }

                var nordkurs = context.Get(DienstleistungDemo.CompanyKey);
                var subscription = Assert.Single(await demo.AsAsync(TestActors.Admin(nordkurs), async sp => (await sp.GetRequiredService<SubscriptionService>().ListAsync(ListRequest.Default)).Items));
                Assert.Equal((1, null), (subscription.CreatedCount, subscription.LastError));
                Assert.Equal(5, (await InvoicesAsync(demo, nordkurs)).Count);
            }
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

    [GeneratedRegex(@"\b(Artikel\w*|Waren?|Lager\w*|Lieferscheine?|Wareneing\w+)\b")]
    private static partial Regex GoodsWords();

    [GeneratedRegex("data-tile=\"([^\"]+)\"")]
    private static partial Regex Tile();

    [GeneratedRegex("<(script|style|svg|template)\\b.*?</\\1>", RegexOptions.Singleline)]
    private static partial Regex Scripts();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();
}
