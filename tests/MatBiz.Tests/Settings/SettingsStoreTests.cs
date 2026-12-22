using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Settings;
using MatBiz.Sample;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using KernelFileOptions = MatBiz.Kernel.Files.FileOptions;

namespace MatBiz.Tests.Settings;

/// <summary>The settings in the database (K-09): the order of the levels, secrets, the audit, what a module may read, no files.</summary>
[Collection(SettingsCollection.Name)]
public sealed class SettingsStoreTests(SettingsFactory app)
{
    [DatabaseFact]
    public async Task The_value_of_the_company_wins_over_the_global_one_and_the_default()
    {
        var (first, firstManager) = await app.CompanyAsync("Erste");
        var (_, secondManager) = await app.CompanyAsync("Zweite");
        var admin = TestActors.Admin(first.Id);

        // nothing stored: the default of the definition
        Assert.Equal("cards", await LayoutAsync(firstManager));
        Assert.Equal("Europe/Berlin", await KernelAsync(secondManager, KernelSettings.TimeZone));

        // the installation's value holds in every company
        await app.SaveAsync(admin, ModuleIds.Sample, SettingScope.Global, new() { [SampleModule.Layout] = "table" });
        await app.SaveAsync(admin, "kernel", SettingScope.Global, new() { [KernelSettings.TimeZone] = "Europe/London" });
        Assert.Equal("table", await LayoutAsync(firstManager));
        Assert.Equal("table", await LayoutAsync(secondManager));

        // the company's own value wins in that company only; the other one is filtered out by the service, not by a query filter
        await app.SaveAsync(firstManager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.Layout] = "cards" });
        await app.SaveAsync(firstManager, "kernel", SettingScope.Company, new() { [KernelSettings.TimeZone] = "America/New_York" });
        Assert.Equal("cards", await LayoutAsync(firstManager));
        Assert.Equal("table", await LayoutAsync(secondManager));
        Assert.Equal("America/New_York", await KernelAsync(firstManager, KernelSettings.TimeZone));
        Assert.Equal("Europe/London", await KernelAsync(secondManager, KernelSettings.TimeZone));
        Assert.Equal("cards", await app.AsAsync(firstManager, sp => sp.GetRequiredService<SettingsService>().ResolveAsync(ModuleIds.Sample, SampleModule.Layout)));

        var secondForm = await app.AsAsync(secondManager, sp => sp.GetRequiredService<SettingsService>().FormAsync(ModuleIds.Sample, SettingScope.Company));
        var own = secondForm.Values.Single(v => v.Key == SampleModule.Layout);
        Assert.Equal((null, false), (own.Value, own.IsOwn));
        Assert.Equal("table", secondForm.Installation.Single(v => v.Key == SampleModule.Layout).Value);
        Assert.DoesNotContain(secondForm.Definitions, d => d.Scope == SettingScope.Global);

        // an empty value on the level of the company goes back to the installation's, on the installation's level back to the default
        await app.SaveAsync(firstManager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.Layout] = string.Empty });
        Assert.Equal("table", await LayoutAsync(firstManager));
        await app.SaveAsync(admin, ModuleIds.Sample, SettingScope.Global, new() { [SampleModule.Layout] = null });
        await app.SaveAsync(admin, "kernel", SettingScope.Global, new() { [KernelSettings.TimeZone] = null });
        Assert.Equal("cards", await LayoutAsync(secondManager));
        Assert.Equal("Europe/Berlin", await KernelAsync(secondManager, KernelSettings.TimeZone));
        Assert.Equal("America/New_York", await KernelAsync(firstManager, KernelSettings.TimeZone));
    }

    [DatabaseFact]
    public async Task A_secret_is_stored_encrypted_and_never_given_back()
    {
        var (company, manager) = await app.CompanyAsync("Geheim");
        const string Plain = "geheimer-schluessel-4711";
        var form = await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.ApiKey] = Plain });

        // the form says "set", without the value; the module reads it decrypted
        Assert.Equal(new SettingValueDto(SampleModule.ApiKey, null, true, true), form.Values.Single(v => v.Key == SampleModule.ApiKey));
        Assert.Equal(Plain, await app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<IModuleSettings<SampleModule>>().Get(SampleModule.ApiKey))));

        // the row holds the encrypted value only
        var row = (await app.RowsAsync(ModuleIds.Sample)).Single(r => r.CompanyId == company.Id && r.Key == SampleModule.ApiKey);
        Assert.True(row.IsSecret);
        Assert.DoesNotContain(Plain, row.Value!, StringComparison.Ordinal);

        // the API gives back "isSet" and nothing else
        using var client = app.ClientAs(manager);
        var json = await client.GetStringAsync(new Uri("/api/apps/v1/settings/sample?level=company", UriKind.Relative));
        Assert.DoesNotContain(Plain, json, StringComparison.Ordinal);
        Assert.Contains("\"isSet\":true", json, StringComparison.Ordinal);

        // empty keeps it, a revision later nothing changed
        form = await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.ApiKey] = string.Empty });
        Assert.True(form.Values.Single(v => v.Key == SampleModule.ApiKey).IsSet);

        // a value that cannot be decrypted any more (the key ring was lost) counts as empty
        await app.AsAsync(TestActors.System(null), async sp =>
        {
            var db = sp.GetRequiredService<KernelDbContext>();
            var stored = await db.Set<Setting>().SingleAsync(s => s.Id == row.Id);
            stored.Value = "CfDJ8-not-a-protected-value";
            await db.SaveChangesAsync();
            sp.GetRequiredService<SettingsCache>().Forget(company.Id, ModuleIds.Sample);
        });
        Assert.Null(await app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<IModuleSettings<SampleModule>>().Get(SampleModule.ApiKey))));
        form = await app.AsAsync(manager, sp => sp.GetRequiredService<SettingsService>().FormAsync(ModuleIds.Sample, SettingScope.Company));
        Assert.False(form.Values.Single(v => v.Key == SampleModule.ApiKey).IsSet);

        // set again, then removed
        await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.ApiKey] = Plain });
        form = await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new(), SampleModule.ApiKey);
        Assert.False(form.Values.Single(v => v.Key == SampleModule.ApiKey).IsSet);
        Assert.Null(await app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<IModuleSettings<SampleModule>>().Get(SampleModule.ApiKey))));
    }

    [DatabaseFact]
    public async Task A_change_is_audited_with_the_names_of_the_keys_and_without_values()
    {
        var (company, manager) = await app.CompanyAsync("Audit");
        await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new()
        {
            [SampleModule.Forward] = "true",
            [SampleModule.ForwardTo] = "notizen@klangwerk.test",
            [SampleModule.ApiKey] = "audit-geheim",
        });

        // saving the same again changes nothing and writes nothing
        await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.Forward] = "true", [SampleModule.ApiKey] = "audit-geheim" });

        var rows = await app.AsAsync(TestActors.System(null), sp =>
            sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking().Where(a => a.CompanyId == company.Id).ToListAsync());
        var entry = Assert.Single(rows, a => a.Action == SettingsService.ChangedAction);
        Assert.Equal("kernel", entry.Source);
        Assert.Equal("sample (company): sample.forward, sample.forwardTo, sample.apiKey", entry.Summary);
        Assert.Null(entry.Changes);

        // the rows themselves never reach the audit log (no value, no secret)
        Assert.DoesNotContain(rows, a => a.RecordType == "kernel.setting");
        Assert.DoesNotContain(rows, a => (a.Summary + a.Changes).Contains("klangwerk.test", StringComparison.Ordinal) || (a.Summary + a.Changes).Contains("audit-geheim", StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task A_module_gets_only_its_own_settings()
    {
        var (_, manager) = await app.CompanyAsync("Eigene");
        await app.AsAsync(manager, sp =>
        {
            var sample = sp.GetRequiredService<IModuleSettings<SampleModule>>();
            Assert.Equal([SampleModule.Forward, SampleModule.ForwardTo, SampleModule.Layout, SampleModule.ApiKey, SampleModule.MaxNotes], sample.Keys);
            Assert.Throws<ArgumentException>(() => sample.Get(KernelSettings.TimeZone));
            Assert.Equal(100, sample.GetInt(SampleModule.MaxNotes, 0));
            Assert.Equal(100m, sample.GetDecimal(SampleModule.MaxNotes, 0));
            Assert.False(sample.GetBool(SampleModule.Forward));

            var kernel = sp.GetRequiredService<IKernelSettings>();
            Assert.Contains(KernelSettings.TimeZone, kernel.Keys);
            Assert.DoesNotContain(kernel.Keys, k => k.StartsWith("sample.", StringComparison.Ordinal));
            Assert.Throws<ArgumentException>(() => kernel.Get(SampleModule.Layout));
            return Task.CompletedTask;
        });
    }

    [DatabaseFact]
    public async Task The_limits_of_uploads_come_from_the_settings_of_the_installation()
    {
        var (company, manager) = await app.CompanyAsync("Dateien");
        var admin = TestActors.Admin(company.Id);
        await app.SaveAsync(admin, "kernel", SettingScope.Global, new() { [KernelSettings.FilesMaxSizeMb] = "5", [KernelSettings.FilesExtensions] = "pdf, .PNG, exe" });
        try
        {
            var options = await app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<KernelFileOptions>()));
            Assert.Equal(5, options.MaxSizeMb);
            Assert.Equal(["pdf", "png"], options.Allowed);
        }
        finally
        {
            await app.SaveAsync(admin, "kernel", SettingScope.Global, new() { [KernelSettings.FilesMaxSizeMb] = null, [KernelSettings.FilesExtensions] = null });
        }

        var reset = await app.AsAsync(manager, sp => Task.FromResult(sp.GetRequiredService<KernelFileOptions>()));
        Assert.Equal(KernelFileOptions.DefaultMaxSizeMb, reset.MaxSizeMb);

        // the limit is checked like every number: 1 to 95
        var tooLarge = await app.AsAsync(admin, sp => sp.GetRequiredService<SettingsService>().SaveAsync(
            "kernel", SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [KernelSettings.FilesMaxSizeMb] = "96" })));
        Assert.Equal(SettingRules.Max, tooLarge.Errors[KernelSettings.FilesMaxSizeMb].TextKey);
    }

    [DatabaseFact]
    public async Task Nothing_is_written_below_data_config()
    {
        var (company, manager) = await app.CompanyAsync("Ordner");
        await app.SaveAsync(manager, ModuleIds.Sample, SettingScope.Company, new() { [SampleModule.Layout] = "table", [SampleModule.ApiKey] = "x" });
        await app.SaveAsync(TestActors.Admin(company.Id), ModuleIds.Sample, SettingScope.Global, new() { [SampleModule.MaxNotes] = "50" });
        await app.SaveAsync(TestActors.Admin(company.Id), ModuleIds.Sample, SettingScope.Global, new() { [SampleModule.MaxNotes] = null });

        Assert.False(Directory.Exists(Path.Combine(app.DataDirectory, "config")), "settings live in the database, not in {data}/config");
        Assert.Contains(await app.RowsAsync(ModuleIds.Sample), r => r.CompanyId == company.Id && r.Key == SampleModule.Layout && r.Value == "table");
    }

    private Task<string?> LayoutAsync(Kernel.Hosting.BizActor actor) =>
        app.AsAsync(actor, sp => Task.FromResult(sp.GetRequiredService<IModuleSettings<SampleModule>>().Get(SampleModule.Layout)));

    private Task<string?> KernelAsync(Kernel.Hosting.BizActor actor, string key) =>
        app.AsAsync(actor, sp => Task.FromResult(sp.GetRequiredService<IKernelSettings>().Get(key)));
}
