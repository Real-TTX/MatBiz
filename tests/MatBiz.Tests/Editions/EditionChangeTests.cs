using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Items;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Domain;
using MatBiz.Domain.Tax;
using MatBiz.Items;
using MatBiz.Items.Business;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Support;
using MatBiz.Web.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>A company takes another industry: what the one before set and nobody changed gives way, what the company set itself stays, and the preview says which.</summary>
[Collection(AppCollection.Name)]
public sealed class EditionChangeTests(BizFactory app) : EditionTestBase(app)
{
    [DatabaseTheory]
    [InlineData(GastronomieDemo.Edition, GrosshandelDemo.Edition, PriceMode.Net, TaxRateClasses.Standard, "Netto", "Regelsatz")]
    [InlineData(GastronomieDemo.Edition, ProduktionDemo.Edition, PriceMode.Net, TaxRateClasses.Standard, "Netto", "Regelsatz")]
    [InlineData(HandwerkDemo.Edition, GastronomieDemo.Edition, PriceMode.Gross, TaxRateClasses.RestaurantFood, "Brutto", "Speisen im Restaurant")]
    [InlineData(DienstleistungDemo.Edition, GastronomieDemo.Edition, PriceMode.Gross, TaxRateClasses.RestaurantFood, "Brutto", "Speisen im Restaurant")]
    public async Task What_the_industry_before_set_gives_way_and_an_item_from_before_stays(string from, string to, PriceMode mode, string rate, string modeWord, string rateWord)
    {
        var company = await App.CreateCompanyAsync("Wechsel " + Tag(), from);
        var admin = TestActors.Admin(company.Id);
        var old = await NewItemAsync(admin);
        Assert.NotEqual((mode, rate), (old.PriceMode, old.RateClass));

        var preview = await EditionsAsync(admin, e => e.PreviewAsync(to));
        Assert.Equal((EditionChangeKind.Set, modeWord), Of(preview, ItemsModule.PriceModeSetting));
        Assert.Equal((EditionChangeKind.Set, rateWord), Of(preview, ItemsModule.DefaultRateClass));
        Assert.All(preview.Changes.Where(c => c.Section == EditionRules.Home), c => Assert.Equal(EditionChangeKind.Set, c.Kind));

        var result = await EditionsAsync(admin, e => e.ApplyAsync(to));
        Assert.True(result.Succeeded, string.Join(" ", result.Problems.Select(p => p.Message)));
        var made = await NewItemAsync(admin);
        Assert.Equal((mode, rate), (made.PriceMode, made.RateClass));
        var kept = await App.AsAsync(admin, async sp => (await sp.GetRequiredService<ItemService>().GetAsync(old.Id))!);
        Assert.Equal((old.PriceMode, old.RateClass, old.SalesPrice), (kept.PriceMode, kept.RateClass, kept.SalesPrice));

        var tiles = FileOf(to).Section(EditionRules.Home)!.Value.EnumerateArray().Select(t => t.GetString()!).ToList();
        Assert.Equal(tiles, (await LayoutAsync(admin)).Select(t => t.TileId));

        // the preview promised what holds now, and a second time changes nothing
        var again = await EditionsAsync(admin, e => e.PreviewAsync(to));
        Assert.Equal(Values(preview), Values(again));
        Assert.DoesNotContain(again.Changes, c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set or EditionChangeKind.Keep);
        Assert.Empty((await EditionsAsync(admin, e => e.ApplyAsync(to))).Changes);
    }

    [DatabaseFact]
    public async Task What_a_person_changed_in_between_stays_and_the_preview_says_the_value_of_the_company()
    {
        var company = await App.CreateCompanyAsync("Eigen " + Tag(), HandwerkDemo.Edition);
        var admin = TestActors.Admin(company.Id);
        HomeTileSetting[] own = [new("kernel.todos", 1), new("site.running", 2), new("reports.revenue", 3, Hidden: true)];
        await App.AsAsync(admin, async sp =>
        {
            Assert.True((await sp.GetRequiredService<SettingsService>().SaveAsync(
                ModuleIds.Items, SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { [ItemsModule.DefaultRateClass] = TaxRateClasses.Reduced }))).Saved);
            await sp.GetRequiredService<IHomeLayout>().SetAsync(own);
        });

        for (var round = 0; round < 2; round++)
        {
            var preview = await EditionsAsync(admin, e => e.PreviewAsync(GastronomieDemo.Edition));
            Assert.Equal((EditionChangeKind.Keep, "Erm\u00e4\u00dfigt"), Of(preview, ItemsModule.DefaultRateClass));
            Assert.Equal((round == 0 ? EditionChangeKind.Set : EditionChangeKind.Skip, "Brutto"), Of(preview, ItemsModule.PriceModeSetting));
            Assert.Equal(
                [(EditionChangeKind.Keep, "kernel.todos"), (EditionChangeKind.Keep, "site.running")],
                preview.Changes.Where(c => c.Section == EditionRules.Home).Select(c => (c.Kind, c.Key)));

            Assert.True((await EditionsAsync(admin, e => e.ApplyAsync(GastronomieDemo.Edition))).Succeeded);
            Assert.Equal(own, await LayoutAsync(admin));
            var made = await NewItemAsync(admin);
            Assert.Equal((PriceMode.Gross, TaxRateClasses.Reduced), (made.PriceMode, made.RateClass));
        }

        var page = await Client(admin).AssertPageAsync("/Settings/Modules/Edition?id=" + GastronomieDemo.Edition);
        Assert.Matches("(?s)data-change=\"items.defaultRateClass\" data-kind=\"Keep\".*?Erm\u00e4\u00dfigt.*?bleibt", page);
    }

    [DatabaseFact]
    public async Task The_preview_names_the_menu_with_the_words_of_the_industry_it_shows()
    {
        var company = await App.CreateCompanyAsync("Worte " + Tag(), HandwerkDemo.Edition);
        var admin = TestActors.Admin(company.Id);
        var there = await EditionsAsync(admin, e => e.PreviewAsync(ProduktionDemo.Edition));
        Assert.Equal("Im Bereich \u201eFertigung\u201c", there.Changes.Single(c => c.Key == "move:operations").Label);
        Assert.Equal("Verkauf, Fertigung, Ware, Finanzen", there.Changes.Single(c => c.Key == EditionRules.AreaOrder).Value);

        // and what Produktion moved goes back to the goods with another one
        Assert.True((await EditionsAsync(admin, e => e.ApplyAsync(ProduktionDemo.Edition))).Succeeded);
        var back = (await EditionsAsync(admin, e => e.PreviewAsync(GrosshandelDemo.Edition))).Changes.Single(c => c.Key == "move:goods");
        Assert.Equal((EditionChangeKind.Set, "Im Bereich \u201eWare\u201c", "Fertigungsauftr\u00e4ge, St\u00fccklisten"), (back.Kind, back.Label, back.Value));
    }

    private static (EditionChangeKind Kind, string? Value) Of(EditionPreviewDto preview, string key)
    {
        var change = preview.Changes.Single(c => c.Section == EditionRules.Settings && c.Key == key);
        return (change.Kind, change.Value);
    }

    private Task<ItemDto> NewItemAsync(Kernel.Hosting.BizActor actor) =>
        App.AsAsync(actor, sp => sp.GetRequiredService<ItemService>().CreateAsync(new ItemInput { Name = "Neu " + Tag(), Unit = "stueck", SalesPrice = 4.40m }));

    private Task<IReadOnlyList<HomeTileSetting>> LayoutAsync(Kernel.Hosting.BizActor actor) => App.AsAsync(actor, sp => sp.GetRequiredService<IHomeLayout>().GetAsync());
}
