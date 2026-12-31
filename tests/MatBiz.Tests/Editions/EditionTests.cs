using MatBiz.Contracts;
using MatBiz.Contracts.Editions;
using MatBiz.Contracts.Fields;
using MatBiz.Contracts.Home;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Editions;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Numbers;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Shell;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Editions;

/// <summary>Applying an industry (K-06): only adding, what others need first, twice the same, what the company set stays, terms and menu per company.</summary>
[Collection(EditionsCollection.Name)]
public sealed class EditionTests(EditionsFactory app)
{
    private IModules Modules => app.Services.GetRequiredService<IModules>();

    [DatabaseFact]
    public async Task Applying_switches_modules_on_and_never_off()
    {
        var company = await app.NewCompanyAsync("Nie aus");
        var manager = EditionActors.Manager(company);
        await app.ModulesAsync(manager, m => m.EnableAsync("bonus", withRequirements: false));
        Assert.True(Modules.IsOn("extra", company));

        var result = await app.EditionsAsync(manager, e => e.ApplyAsync("probe"));

        Assert.True(result.Succeeded, string.Join(" ", result.Problems.Select(p => p.Message)));
        Assert.Equal(["pay", "till"], result.Changes.Where(c => c.Kind == EditionChangeKind.SwitchOn).Select(c => c.Key).Order());
        foreach (var on in new[] { "shop", "pay", "till", "extra", "bonus", "sample" })
        {
            Assert.True(Modules.IsOn(on, company), on + " is on");
        }
    }

    [DatabaseFact]
    public async Task Modules_that_others_need_are_switched_on_first()
    {
        var company = await app.NewCompanyAsync("Zuerst");
        var preview = await app.EditionsAsync(EditionActors.Member(company), e => e.PreviewAsync("probe"));
        var switched = preview.Changes.Where(c => c.Kind == EditionChangeKind.SwitchOn).Select(c => c.Key).ToList();
        Assert.Equal(["pay", "till"], switched);

        await app.EditionsAsync(EditionActors.Manager(company), e => e.ApplyAsync("probe"));
        var enabled = EditionsFactory.Probe.EnabledIn(company);
        Assert.True(enabled.ToList().IndexOf("pay") < enabled.ToList().IndexOf("till"), string.Join(", ", enabled));
    }

    [DatabaseFact]
    public async Task Applying_twice_changes_nothing()
    {
        var company = await app.NewCompanyAsync("Zweimal");
        var manager = EditionActors.Manager(company);
        await app.EditionsAsync(manager, e => e.ApplyAsync("probe"));
        var before = await SnapshotAsync(company);

        var again = await app.EditionsAsync(manager, e => e.PreviewAsync("probe"));
        Assert.DoesNotContain(again.Changes, c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set);
        Assert.True(again.IsCurrent);

        var second = await app.EditionsAsync(manager, e => e.ApplyAsync("probe"));
        Assert.Empty(second.Changes);
        Assert.True(second.Succeeded);
        Assert.Equal(before, await SnapshotAsync(company));
    }

    [DatabaseFact]
    public async Task What_the_company_changed_is_not_overwritten()
    {
        var company = await app.NewCompanyAsync("Eigenes");
        var admin = TestActors.Admin(company);

        // a value of the list renamed by the company, an own setting
        await app.AsAsync(admin, async sp =>
        {
            var lookups = sp.GetRequiredService<LookupService>();
            await lookups.EnsureAsync("shop.group", [new LookupValueInput("retail", "Ladengeschaeft")]);
            var saved = await sp.GetRequiredService<SettingsService>().SaveAsync("shop", SettingScope.Company, new SettingsInput(new Dictionary<string, string?> { ["shop.mode"] = "net" }));
            Assert.True(saved.Saved);
        });

        var preview = await app.EditionsAsync(admin, e => e.PreviewAsync("probe"));
        Assert.Equal(EditionChangeKind.Skip, preview.Changes.Single(c => c.Key == "shop.group:retail").Kind);
        Assert.Equal(EditionChangeKind.Create, preview.Changes.Single(c => c.Key == "shop.group:online").Kind);
        var mode = preview.Changes.Single(c => c.Key == "shop.mode");
        Assert.Equal(EditionChangeKind.Keep, mode.Kind);
        Assert.NotEqual("Tabelle", mode.Value);
        Assert.Equal((EditionChangeKind.Set, "30"), (preview.Changes.Single(c => c.Key == "shop.days").Kind, preview.Changes.Single(c => c.Key == "shop.days").Value));

        await app.EditionsAsync(admin, e => e.ApplyAsync("probe"));

        await app.AsAsync(admin, async sp =>
        {
            var values = await sp.GetRequiredService<LookupService>().ValuesAsync("shop.group", includeInactive: true);
            Assert.Equal("Ladengeschaeft", values.Single(v => v.Key == "retail").Label);
            Assert.Equal("Online", values.Single(v => v.Key == "online").Label);
            var settings = sp.GetRequiredService<SettingsService>();
            Assert.Equal("net", await settings.ResolveAsync("shop", "shop.mode"));
            Assert.Equal("30", await settings.ResolveAsync("shop", "shop.days"));
        });
    }

    [DatabaseFact]
    public async Task Something_that_does_not_exist_yet_is_skipped_and_reported()
    {
        var company = await app.NewCompanyAsync("Noch nicht");
        var preview = await app.EditionsAsync(EditionActors.Member(company), e => e.PreviewAsync("probe"));

        Assert.Equal(
            ["nothere", "nothere.list", "nothere.thing:x", "nothere.key", "nothere.tile", "profile"],
            preview.Changes.Where(c => c.Kind == EditionChangeKind.Unavailable).Select(c => c.Key));

        // the module tax (S-01) knows the section and says what of it it does not know
        var tax = preview.Sections.Single(s => s.Section == "tax");
        Assert.True(tax.IsApplied);
        Assert.Equal((EditionChangeKind.Unavailable, "profile"), tax.Changes.Select(c => (c.Kind, c.Key)).Single());
        Assert.True(preview.Sections.Single(s => s.Section == "numbers").IsApplied);

        // the home page (K-18): the tile of the shop is set, the one of a module that is not there is left out
        var home = preview.Sections.Single(s => s.Section == "home");
        Assert.True(home.IsApplied);
        Assert.Equal([(EditionChangeKind.Set, "shop.tile"), (EditionChangeKind.Unavailable, "nothere.tile")], home.Changes.Select(c => (c.Kind, c.Key)));

        var result = await app.EditionsAsync(EditionActors.Manager(company), e => e.ApplyAsync("probe"));
        Assert.True(result.Succeeded, string.Join(" ", result.Problems.Select(p => p.Message)));
        Assert.DoesNotContain(result.Changes, c => c.Key.StartsWith("nothere", StringComparison.Ordinal));
        var layout = await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<IHomeLayout>().GetAsync());
        Assert.Equal([new HomeTileSetting("shop.tile", 10)], layout);

        // a layout of its own stays: applying again skips the section
        var again = await app.EditionsAsync(EditionActors.Member(company), e => e.PreviewAsync("probe"));
        Assert.Equal(EditionChangeKind.Skip, again.Changes.Single(c => c.Key == "shop.tile").Kind);
    }

    [DatabaseFact]
    public async Task The_preview_lists_exactly_what_applying_does()
    {
        var company = await app.NewCompanyAsync("Vorschau");
        var preview = await app.EditionsAsync(EditionActors.Member(company), e => e.PreviewAsync("probe"));
        var promised = preview.Changes.Where(c => c.Kind is EditionChangeKind.SwitchOn or EditionChangeKind.Create or EditionChangeKind.Set).ToList();

        var result = await app.EditionsAsync(EditionActors.Manager(company), e => e.ApplyAsync("probe"));
        Assert.Equal(promised, result.Changes);

        // a setting says its value in words, and what is saved is the value of the file (below)
        Assert.Equal(["Tabelle", "30", "Ja"], promised.Where(c => c.Section == "settings").Select(c => c.Value));

        // and it is done: the modules, the own list with its value, the fields, the settings, the number pattern, the home page
        Assert.Equal(
            [
                (EditionChangeKind.SwitchOn, "pay"), (EditionChangeKind.SwitchOn, "till"),
                (EditionChangeKind.Create, "shop.group:retail"), (EditionChangeKind.Create, "shop.group:online"),
                (EditionChangeKind.Create, "custom.versand"), (EditionChangeKind.Create, "custom.versand:paket"),
                (EditionChangeKind.Create, "shop.order:versandart"), (EditionChangeKind.Create, "shop.order:notiz"),
                (EditionChangeKind.Set, "shop.mode"), (EditionChangeKind.Set, "shop.days"), (EditionChangeKind.Set, "shop.tips"),
                (EditionChangeKind.Set, "shop.receipt"), (EditionChangeKind.Set, "shop.tile"),
                (EditionChangeKind.Set, "numbers.Title"), (EditionChangeKind.Set, "kernel.Area.Sales"),
                (EditionChangeKind.Set, "areaOrder"),
            ],
            promised.Select(c => (c.Kind, c.Key)));

        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            Assert.Equal(["walkin", "retail", "online"], (await sp.GetRequiredService<LookupService>().ValuesAsync("shop.group")).Select(v => v.Key));
            Assert.Equal(["paket"], (await sp.GetRequiredService<LookupService>().ValuesAsync("custom.versand")).Select(v => v.Key));
            var fields = await sp.GetRequiredService<CustomFieldService>().ListAsync("shop.order");
            Assert.Equal(new (string, CustomFieldType, string?, string?)[] { ("versandart", CustomFieldType.Select, "custom.versand", "Versand"), ("notiz", CustomFieldType.Text, null, null) }, fields.Select(f => (f.Key, f.Type, f.LookupKey, f.Section)).OrderByDescending(f => f.Key));
            Assert.Equal("gross", await sp.GetRequiredService<SettingsService>().ResolveAsync("shop", "shop.mode"));
            Assert.Equal("true", await sp.GetRequiredService<SettingsService>().ResolveAsync("shop", "shop.tips"));
            Assert.Equal("BON-{NNNN}", (await sp.GetRequiredService<NumberRangeService>().ListAsync()).Single(r => r.Key == "shop.receipt").Pattern);
        });

        var current = await app.EditionsAsync(EditionActors.Member(company), e => e.CurrentAsync());
        Assert.Equal(("probe", 3, false), (current!.Id, current.Version, current.IsOwnChoice));
    }

    [DatabaseFact]
    public async Task A_core_module_the_edition_does_not_name_stays_as_it_is_and_is_listed_as_unused()
    {
        var company = await app.NewCompanyAsync("Ungenutzt");
        var manager = EditionActors.Manager(company);
        await app.ModulesAsync(manager, m => m.DisableAsync("extra"));

        var preview = await app.EditionsAsync(manager, e => e.PreviewAsync("probe"));
        var unused = preview.Changes.Where(c => c.Kind == EditionChangeKind.Unused).ToDictionary(c => c.Key, c => c.Value);
        Assert.Equal("off", unused["extra"]);
        Assert.Equal("on", unused["sample"]);
        Assert.False(unused.ContainsKey("shop"));

        await app.EditionsAsync(manager, e => e.ApplyAsync("probe"));
        Assert.False(Modules.IsOn("extra", company));
        Assert.True(Modules.IsOn("sample", company));
    }

    [DatabaseFact]
    public async Task Own_choice_switches_on_every_core_module()
    {
        var company = await app.NewCompanyAsync("Eigene Auswahl");
        var manager = EditionActors.Manager(company);
        await app.ModulesAsync(manager, m => m.DisableAsync("extra"));
        await app.ModulesAsync(manager, m => m.DisableAsync("shop"));

        var preview = await app.EditionsAsync(manager, e => e.PreviewAsync(null));
        Assert.Equal(["extra", "shop"], preview.Changes.Where(c => c.Kind == EditionChangeKind.SwitchOn).Select(c => c.Key).Order());

        var result = await app.EditionsAsync(manager, e => e.ClearAsync());
        Assert.True(result.Succeeded);
        Assert.True(Modules.IsOn("extra", company) && Modules.IsOn("shop", company) && Modules.IsOn("sample", company));
        Assert.False(Modules.IsOn("till", company));
        var current = await app.EditionsAsync(manager, e => e.CurrentAsync());
        Assert.Equal((string.Empty, true), (current!.Id, current.IsOwnChoice));
    }

    [DatabaseFact]
    public async Task Terms_and_the_order_of_areas_hold_for_this_company_only_and_go_with_the_edition()
    {
        var one = await app.NewCompanyAsync("Mit Branche");
        var other = await app.NewCompanyAsync("Ohne Branche");
        await app.EditionsAsync(EditionActors.Manager(one), e => e.ApplyAsync("probe"));
        await app.EditionsAsync(EditionActors.Manager(other), e => e.ApplyAsync("second"));
        await app.EditionsAsync(EditionActors.Manager(other), e => e.ClearAsync());

        Assert.Equal(
            [("Finanzen", "pay.Menu.Pay"), ("Laden", "till.Menu.Till"), ("Laden", "Kassenbons"), ("Betrieb", "Notizen")],
            await MenuAsync(TestActors.Admin(one)));
        Assert.Equal(
            [("Finance", "pay.Menu.Pay"), ("Shop", "till.Menu.Till"), ("Shop", "Receipts"), ("Operations", "Notes")],
            await MenuAsync(TestActors.Admin(one) with { Language = "en" }));
        Assert.Equal("Kassenbons", await app.AsAsync(TestActors.Admin(one), sp => Task.FromResult(sp.GetRequiredService<IEditionTerms>().Find("numbers.Title", "de"))));

        // the other company: the catalogue's words in the fixed order
        Assert.Equal([("Verkauf", "Nummernkreise"), ("Finanzen", "pay.Menu.Pay"), ("Betrieb", "Notizen")], await MenuAsync(TestActors.Admin(other)));
        Assert.Null(await app.AsAsync(TestActors.Admin(other), sp => Task.FromResult(sp.GetRequiredService<IEditionTerms>().Find("numbers.Title", "de"))));

        // the terms of an industry go with it: another one brings its own, own choice takes them back
        await app.EditionsAsync(EditionActors.Manager(one), e => e.ApplyAsync("second"));
        Assert.Contains(("Verkauf", "Belege"), await MenuAsync(TestActors.Admin(one)));
        Assert.Equal("Verkauf", (await MenuAsync(TestActors.Admin(one)))[0].Area);
        await app.EditionsAsync(EditionActors.Manager(one), e => e.ClearAsync());
        Assert.Contains(("Verkauf", "Nummernkreise"), await MenuAsync(TestActors.Admin(one)));
        Assert.Null(await app.AsAsync(TestActors.Admin(one), sp => Task.FromResult(sp.GetRequiredService<IEditionTerms>().Find("numbers.Title", "de"))));
    }

    [DatabaseFact]
    public async Task Choosing_no_edition_keeps_modules_fields_and_values()
    {
        var company = await app.NewCompanyAsync("Behalten");
        var manager = EditionActors.Manager(company);
        await app.EditionsAsync(manager, e => e.ApplyAsync("probe"));
        await app.EditionsAsync(manager, e => e.ClearAsync());

        Assert.True(Modules.IsOn("till", company) && Modules.IsOn("pay", company));
        await app.AsAsync(TestActors.Admin(company), async sp =>
        {
            Assert.Equal(2, (await sp.GetRequiredService<CustomFieldService>().ListAsync("shop.order")).Count);
            Assert.Contains((await sp.GetRequiredService<LookupService>().ValuesAsync("custom.versand")), v => v.Key == "paket");
            Assert.Equal("gross", await sp.GetRequiredService<SettingsService>().ResolveAsync("shop", "shop.mode"));
        });
    }

    [DatabaseFact]
    public async Task A_module_another_one_needs_cannot_be_switched_off_and_says_why()
    {
        var company = await app.NewCompanyAsync("Gesperrt");
        var manager = EditionActors.Manager(company);
        await app.ModulesAsync(manager, m => m.EnableAsync("till", withRequirements: true));

        var pay = (await app.ModulesAsync(manager, m => m.ListAsync())).Single(m => m.Id == "pay");
        Assert.Equal(["till.Module.Name"], pay.LockedBy);
        var refused = await Assert.ThrowsAsync<BizException>(() => app.ModulesAsync(manager, m => m.DisableAsync("pay")));
        Assert.Equal("module_required_by", refused.Code);
        Assert.True(Modules.IsOn("pay", company));

        var till = (await app.ModulesAsync(manager, m => m.ListAsync())).Single(m => m.Id == "till");
        Assert.Equal(["pay.Module.Name"], till.Requires);
        Assert.Equal(ModuleTier.Extension, till.Tier);
    }

    [DatabaseFact]
    public async Task Applying_needs_the_right_but_the_system_of_the_company_may_and_the_audit_names_it()
    {
        var company = await app.NewCompanyAsync("Recht");
        var refused = await Assert.ThrowsAsync<BizException>(() => app.EditionsAsync(EditionActors.Member(company), e => e.ApplyAsync("probe")));
        Assert.Equal("forbidden", refused.Code);
        await Assert.ThrowsAsync<BizException>(() => app.EditionsAsync(EditionActors.Member(company), e => e.ClearAsync()));
        var unknown = await Assert.ThrowsAsync<BizException>(() => app.EditionsAsync(EditionActors.Manager(company), e => e.ApplyAsync("nothing")));
        Assert.Equal(("edition_unknown", "edition"), (unknown.Code, unknown.Field));

        // K-22 applies the industry of a new company as its system, before anybody has rights there
        var result = await app.EditionsAsync(TestActors.System(company), e => e.ApplyAsync("probe"));
        Assert.True(result.Succeeded, string.Join(" ", result.Problems.Select(p => p.Message)));
        Assert.True(Modules.IsOn("till", company));

        var entries = await app.AsAsync(TestActors.System(company), async sp =>
            await sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
                .Where(a => a.CompanyId == company && a.Action == EditionService.AppliedAction).Select(a => new { a.ActorId, a.ActorName, a.Summary }).ToListAsync());
        // beside the own choice the company was made with (K-22)
        Assert.Contains(entries, e => e.Summary == "own choice");
        var entry = Assert.Single(entries, e => e.Summary == "probe 3");
        Assert.Equal((null, "System", "probe 3"), (entry.ActorId, entry.ActorName, entry.Summary));
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private Task<List<(string Area, string Title)>> MenuAsync(BizActor actor) => app.AsAsync(actor, async sp =>
    {
        var menu = await sp.GetRequiredService<MenuService>().BuildAsync();
        return menu.Groups.SelectMany(g => g.Items.Where(i => !ProductModules.Owns(i.ModuleId)).Select(i => (g.Title, i.Title))).ToList();
    });

    /// <summary>What a second apply must leave as it is: the module rows, the values, the fields, the settings, the row of the company.</summary>
    private Task<string> SnapshotAsync(long company) => app.AsAsync(TestActors.System(company), async sp =>
    {
        var db = sp.GetRequiredService<KernelDbContext>();
        var modules = await db.Set<ModuleState>().AsNoTracking().OrderBy(m => m.ModuleId).Select(m => m.ModuleId + "=" + m.IsEnabled + "@" + m.Revision).ToListAsync();
        var values = await db.Set<LookupEntry>().AsNoTracking().OrderBy(e => e.ListKey).ThenBy(e => e.Key).Select(e => e.ListKey + ":" + e.Key + "@" + e.Revision).ToListAsync();
        var fields = await db.Set<CustomField>().AsNoTracking().OrderBy(f => f.Key).Select(f => f.Key + "@" + f.Revision).ToListAsync();
        var settings = await db.Set<Setting>().AsNoTracking().OrderBy(s => s.Key).Select(s => s.Key + "=" + s.Value + "@" + s.Revision).ToListAsync();
        var edition = await db.Set<CompanyEdition>().AsNoTracking().Select(e => e.EditionId + "@" + e.Revision).SingleAsync();
        return string.Join("|", modules.Concat(values).Concat(fields).Concat(settings).Append(edition));
    });
}
