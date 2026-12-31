using MatBiz.Contacts.Business;
using MatBiz.Contracts.Companies;
using MatBiz.Contracts.Contacts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Invoicing;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Lists;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Pricelists;
using MatBiz.Contracts.Todos;
using MatBiz.Domain;
using MatBiz.Domain.Documents;
using MatBiz.Domain.Tax;
using MatBiz.Invoicing.Business;
using MatBiz.Items.Business;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Todos;
using MatBiz.Pricelists.Business;
using MatBiz.Stock.Business;
using MatBiz.Tests.Support;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>The industry "Großhandel" (B-04): its file, its menu, the price of a list, the tax case of a customer in the EU, and its sample company.</summary>
[Collection(AppCollection.Name)]
public sealed class EditionGrosshandelTests(BizFactory app) : EditionTestBase(app)
{
    private const string Id = GrosshandelDemo.Edition;

    private static EditionFile File() => FileOf(Id);

    [DatabaseFact]
    public async Task Every_module_list_record_type_range_setting_and_tile_named_exists()
    {
        var file = File();
        Assert.Equal((Id, 1, "box", 6, "audiovertrieb"), (file.Id, file.Version, file.Icon, file.Order, file.Sample));

        // the channels come with a later package: recommended, and named as not available
        await FileFitsAsync(file, ModuleIds.Channels);
        Assert.Empty(file.Terms);
    }

    [DatabaseFact]
    public Task Applying_switches_on_and_never_off_and_twice_changes_nothing() => AppliesOnceAsync(File(), HandwerkDemo.Edition);

    [DatabaseFact]
    public async Task The_menu_has_the_price_lists()
    {
        var company = await App.CreateCompanyAsync("Liste " + Tag(), Id);
        var menu = await MenuAsync(TestActors.Admin(company.Id));
        Assert.Equal(["Verkauf", "Ware", "Finanzen"], menu.Groups.Select(g => g.Title));
        Assert.Contains(menu.Groups[0].Items, i => i.Title == "Preislisten");
        Assert.Contains(menu.Groups[0].Items, i => i.Title == "Kunden");
        var tiles = TilesOf(await Client(TestActors.Admin(company.Id)).AssertPageAsync("/"));
        Assert.Equal(["reports.revenue", "invoicing.receivables", "stock.value", "pricelists.overLimit"], tiles.Take(4));
    }

    [DatabaseFact]
    public async Task Grosshandel_the_customer_of_a_price_list_gets_its_price_and_an_eu_customer_gets_the_intra_eu_case()
    {
        var name = "Preis " + Tag();
        var company = await App.CreateCompanyAsync(name, Id);

        // only a company with a VAT id supplies tax free to another country
        await App.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<CompanyService>().SaveAsync(company.AppId, new CompanyInput { Name = name, VatId = "DE318204663" }, null));
        await App.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var item = await sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Lautsprecher", Unit = "karton", SalesPrice = 100m, PackagingUnit = 4m, TracksStock = true });
            Assert.Equal((PriceMode.Net, 4m), (item.PriceMode, item.PackagingUnit));
            var contacts = sp.GetRequiredService<ContactService>();
            var dealer = await contacts.CreateAsync(new ContactInput
            {
                Name = "Laden", IsCustomer = true, PriceGroup = "fachhandel", Group = "fachhandel",
                CustomFields = Values(("lieferbedingung", "exw"), ("mindestbestellwert", 250m), ("aussendienst", "Frau Beispiel")),
            });
            var vienna = await contacts.CreateAsync(new ContactInput { Name = "Laden Wien", IsCustomer = true, Country = "AT", VatId = "ATU63418205" });
            var lists = sp.GetRequiredService<PriceListService>();
            var list = await lists.SaveAsync(new PriceListInput { Code = "FH", Name = "Fachhandel" });
            await lists.SaveLineAsync(list.Id, new PriceListLineInput { ItemId = item.Id, MinQuantity = 1m, Price = 88m });
            await lists.AssignAsync(list.Id, new PriceListAssignmentInput { PriceGroup = "fachhandel" });

            Assert.Equal((TaxCaseKeys.Taxable, 88m, 19m), await LineAsync(dealer.Id));
            Assert.Equal((TaxCaseKeys.IntraEuSupply, 100m, 0m), await LineAsync(vienna.Id));

            async Task<(string? Case, decimal? Price, decimal Percent)> LineAsync(Guid contact)
            {
                var editor = sp.GetRequiredService<IDocumentEditor>();
                var input = await editor.NewAsync(InvoicingDocuments.Invoice, sp.GetRequiredService<InvoicingDefaults>().Invoice, CancellationToken.None);
                input = await editor.ApplyContactAsync(InvoicingDocuments.Invoice, input, contact);
                input = input with { Lines = [await editor.ResolveLineAsync(InvoicingDocuments.Invoice, input, item.Id, 1m)] };
                var draft = await sp.GetRequiredService<Kernel.Documents.IDocuments>().CreateAsync(InvoicingDocuments.Invoice, input);
                var line = Assert.Single(draft.Lines);
                return (draft.TaxCase, line.UnitPrice, line.TaxPercent);
            }
        });
    }

    [DatabaseFact]
    public async Task The_lists_and_the_fields_are_there()
    {
        var company = await App.CreateCompanyAsync("Felder " + Tag(), Id);
        await App.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            Assert.Equal(["EXW", "FCA", "DAP", "DDP"], (await lookups.ValuesAsync("custom.lieferbedingung")).Select(v => v.Label));
            Assert.Empty(new[] { "Karton", "Palette", "VE" }.Except((await lookups.ValuesAsync("items.unit")).Select(v => v.Label)));
            Assert.Empty(new[] { "Fachhandel", "Gro\u00dfkunde", "Wiederverk\u00e4ufer", "Filialist", "Export" }.Except((await lookups.ValuesAsync("contacts.group")).Select(v => v.Label)));
        });
        Assert.Contains("Mindestbestellwert netto", await Client(TestActors.Admin(company.Id)).AssertPageAsync("/contacts/Edit"), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task The_demo_company_has_two_lists_a_customer_over_its_limit_and_a_supply_to_Austria_on_any_day()
    {
        foreach (var day in HardDays)
        {
            var (demo, company) = await SeededAsync<GrosshandelDemo>(day, GrosshandelDemo.CompanyKey);
            await using (demo)
            {
                await demo.AsAsync(TestActors.Admin(company), async sp =>
                {
                    var lists = (await sp.GetRequiredService<PriceListService>().ListAsync(ListRequest.Default)).Items;
                    Assert.Equal([GrosshandelDemo.DealerList, GrosshandelDemo.KeyAccountList], lists.Select(l => l.Code).Order(StringComparer.Ordinal));
                    var credits = (await sp.GetRequiredService<CreditService>().ListAsync(ListRequest.Default)).Items;
                    Assert.Equal(3, credits.Count);
                    Assert.Equal(GrosshandelDemo.Dealer, Assert.Single(credits, c => c.IsOver).ContactName);
                    Assert.Equal(15_000m, Assert.Single(credits, c => c.ContactName == GrosshandelDemo.KeyAccount).Limit);
                    Assert.Equal([GrosshandelDemo.Headphones], (await sp.GetRequiredService<StockService>().ListAsync(ListRequest.Default)).Items.Where(r => r.IsLow).Select(r => r.ItemName));

                    foreach (var one in (await sp.GetRequiredService<ItemService>().ListAsync(new ItemQuery())).Items)
                    {
                        Assert.NotNull((await sp.GetRequiredService<ItemService>().GetAsync(one.Id))!.PackagingUnit);
                        Assert.NotNull(Assert.Single(await sp.GetRequiredService<BinService>().ForItemAsync(one.Id)).BinCode);
                    }
                });

                var invoices = await InvoicesAsync(demo, company);
                Assert.Equal(5, invoices.Count(i => i.Phase == DocumentPhase.Issued));
                Assert.All(invoices, i => Assert.Equal(i.DocumentDate.AddDays(30), i.DueDate));
                var abroad = Assert.Single(invoices, i => i.TaxCase == TaxCaseKeys.IntraEuSupply);
                Assert.Equal((GrosshandelDemo.Abroad, 0m), (abroad.Contact!.Name, abroad.Totals.Tax));
                Assert.Contains(abroad.Notes, n => n.Text.Contains("innergemeinschaftlich", StringComparison.OrdinalIgnoreCase));

                // the one over its limit is the one that is late
                await demo.Services.GetRequiredService<TodoRefresher>().RefreshAsync(company);
                var todos = (await demo.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items;
                Assert.Contains(todos, t => (t.Title + t.Line).Contains(GrosshandelDemo.Dealer, StringComparison.Ordinal) || t.Module == ModuleIds.Payments);
            }
        }
    }
}
