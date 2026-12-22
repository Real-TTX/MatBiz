using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Companies;
using MatBiz.Host.Accounts;
using MatBiz.Host.Data;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Settings;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Platform;

/// <summary>The test classes that share one <see cref="PlatformFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class PlatformCollection : ICollectionFixture<PlatformFactory>
{
    public const string Name = "platform";
}

/// <summary>The platform contract of MatDesign docs/PLATFORM.md as MatBiz answers it (C-01): shapes, status codes, access, real values (the whole app, PostgreSQL).</summary>
[Collection(PlatformCollection.Name)]
public sealed class PlatformApiTests(PlatformFactory app)
{
    [DatabaseFact]
    public async Task Health_answers_without_a_key()
    {
        using var response = await app.ApiClient().GetAsync(new Uri("/api/health", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains(doc.RootElement.GetProperty("status").GetString(), new[] { "ok", "degraded" });
        Assert.Equal("matbiz", doc.RootElement.GetProperty("app").GetString());
        Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("version").GetString()));
        var checks = doc.RootElement.GetProperty("checks").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("status").GetString());
        Assert.Equal("ok", checks["database"]);
        Assert.Equal("ok", checks["migrations"]);
    }

    [DatabaseFact]
    public async Task The_served_definition_is_valid_has_an_etag_and_no_secret()
    {
        var client = app.ApiClient();
        using var response = await client.GetAsync(new Uri("/api", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Empty(MatPlatformValidator.Validate(text, app.Icons()));

        using var again = new HttpRequestMessage(HttpMethod.Get, new Uri("/api", UriKind.Relative));
        again.Headers.TryAddWithoutValidation("If-None-Match", response.Headers.ETag!.Tag);
        using var same = await client.SendAsync(again);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);

        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        Assert.Equal(2, root.GetProperty("contract").GetInt32());
        Assert.Equal(("matbiz", "#17b0a7"), (root.GetProperty("app").GetProperty("id").GetString(), root.GetProperty("app").GetProperty("accent").GetString()));
        Assert.True(root.GetProperty("auth").GetProperty("apiKey").GetBoolean());
        Assert.Equal("matbiz", root.GetProperty("contributes").GetProperty("launchers")[0].GetProperty("id").GetString());
        Assert.Contains(root.GetProperty("contributes").GetProperty("widgets").EnumerateArray(), w => w.GetProperty("id").GetString() == "todos");

        // the tiles of the kernel and the host are there, with the rights of the kernel
        var tiles = root.GetProperty("state").EnumerateArray().Select(s => s.GetProperty("key").GetString()).ToList();
        Assert.Subset(tiles.ToHashSet(), new HashSet<string?> { "version", "companies", "modulesOn", "pendingEvents", "failedWebhooks", "activeUsers", "lastBackup", "failedMails", "devices" });
        Assert.Contains(root.GetProperty("permissions").EnumerateArray(), p => p.GetProperty("key").GetString() == "kernel-audit-read");

        // never the key, the password of the mail server, the database or a path of the host
        Assert.DoesNotContain(PlatformFactory.ApiKey, text, StringComparison.Ordinal);
        Assert.DoesNotContain(PlatformFactory.SmtpPassword, text, StringComparison.Ordinal);
        Assert.DoesNotContain(app.Database.Name, text, StringComparison.Ordinal);
        Assert.DoesNotContain(app.DataDirectory, text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task State_configure_and_actions_need_the_key()
    {
        var anonymous = app.ApiClient();
        foreach (var path in new[] { "/api/state", "/api/state/companies", "/api/configure", "/api/connections", "/api/quotas/someone", "/api/widgets/todos" })
        {
            using var response = await anonymous.GetAsync(new Uri(path, UriKind.Relative));
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{path}: {(int)response.StatusCode}");
        }

        using (var put = await anonymous.PutAsJsonAsync(new Uri("/api/configure", UriKind.Relative), new { values = new { sessionDays = 30 } }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        }

        using (var post = await anonymous.PostAsync(new Uri("/api/actions/runMaintenance", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        }

        var wrong = app.ApiClient();
        wrong.DefaultRequestHeaders.Add("X-Api-Key", "wrong");
        using var refused = await wrong.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        // a bearer token is no way in while MatIdentity is not configured
        var bearer = app.ApiClient();
        bearer.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "abc.def.ghi");
        using var token = await bearer.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, token.StatusCode);
    }

    [DatabaseFact]
    public async Task State_answers_every_tile_with_the_real_numbers_and_one_value_by_key()
    {
        var api = app.Platform();
        var before = await ValuesAsync(api);

        // one more company (its event waits: the dispatcher does not run in the tests), one more active account and one that is off
        await app.CreateCompanyAsync("Platform GmbH " + Guid.NewGuid().ToString("N")[..6]);
        await app.CreateAccountAsync();
        var off = await app.CreateAccountAsync();
        await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IAccounts>().SetActiveAsync(off.AppId, false));

        using var definition = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api", UriKind.Relative)));
        var text = await api.GetStringAsync(new Uri("/api/state", UriKind.Relative));
        using var state = JsonDocument.Parse(text);
        Assert.True(state.RootElement.TryGetProperty("time", out _));
        var values = state.RootElement.GetProperty("values");
        foreach (var key in definition.RootElement.GetProperty("state").EnumerateArray().Select(s => s.GetProperty("key").GetString()!))
        {
            Assert.True(values.TryGetProperty(key, out var value), $"No value for {key}");
            Assert.True(value.TryGetProperty("value", out _), $"{key} has no value field");
        }

        var after = await ValuesAsync(api);
        Assert.Equal(before["companies"] + 1, after["companies"]);
        Assert.Equal(before["activeUsers"] + 1, after["activeUsers"]);
        Assert.True(after["pendingEvents"] > before["pendingEvents"]);

        // the expected numbers from the services: the active companies, the modules on somewhere
        var expected = await app.InScopeAsync(async sp =>
        {
            using (sp.GetRequiredService<Kernel.Hosting.IBizHost>().RunAs(TestActors.System(null)))
            {
                return await sp.GetRequiredService<KernelDbContext>().Set<Company>().CountAsync(c => c.IsActive);
            }
        });
        Assert.Equal(expected, after["companies"]);
        Assert.Equal((await app.Services.GetRequiredService<IPlatformCatalog>().ModulesOnAsync()).Count, after["modulesOn"]);
        Assert.Equal(Host.AppInfo.Version, values.GetProperty("version").GetProperty("value").GetString());

        // no secret and no name of a company or a person
        Assert.DoesNotContain("Platform GmbH", text, StringComparison.Ordinal);
        Assert.DoesNotContain("@example.test", text, StringComparison.Ordinal);

        using var one = await api.GetAsync(new Uri("/api/state/companies", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        using (var doc = JsonDocument.Parse(await one.Content.ReadAsStringAsync()))
        {
            Assert.Equal("companies", doc.RootElement.GetProperty("key").GetString());
            Assert.Equal(after["companies"], doc.RootElement.GetProperty("value").GetInt64());
        }

        using var none = await api.GetAsync(new Uri("/api/state/nothing", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
    }

    [DatabaseFact]
    public async Task Configure_answers_every_field_and_saves_a_change_where_the_admin_page_reads_it()
    {
        var api = app.Platform();
        using (var definition = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api", UriKind.Relative))))
        using (var configuration = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api/configure", UriKind.Relative))))
        {
            var values = configuration.RootElement.GetProperty("values");
            foreach (var field in definition.RootElement.GetProperty("configure").EnumerateArray())
            {
                Assert.True(values.TryGetProperty(field.GetProperty("key").GetString()!, out _), field.GetProperty("key").GetString());
            }
        }

        try
        {
            using var saved = await api.PutAsJsonAsync(new Uri("/api/configure", UriKind.Relative), new { values = new { publicUrl = "https://erp.example.com", sessionDays = 30, requireTotp = "Admins" } });
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            using (var doc = JsonDocument.Parse(await saved.Content.ReadAsStringAsync()))
            {
                var values = doc.RootElement.GetProperty("values");
                Assert.Equal("https://erp.example.com", values.GetProperty("publicUrl").GetString());
                Assert.Equal(30, values.GetProperty("sessionDays").GetInt32());
                Assert.Equal("Admins", values.GetProperty("requireTotp").GetString());
            }

            // where /Settings/General and /Settings/Security read them
            var (address, rules) = await ReadAsync();
            Assert.Equal("https://erp.example.com", address);
            Assert.Equal((30, SecondStepPolicy.Admins), (rules.SessionDays, rules.RequireTotp));

            // only the keys that change; an empty address clears it
            using var cleared = await api.PutAsJsonAsync(new Uri("/api/configure", UriKind.Relative), new { values = new { publicUrl = "" } });
            Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
            (address, rules) = await ReadAsync();
            Assert.Null(address);
            Assert.Equal((30, SecondStepPolicy.Admins), (rules.SessionDays, rules.RequireTotp));
        }
        finally
        {
            using var back = await api.PutAsJsonAsync(new Uri("/api/configure", UriKind.Relative), new { values = new { publicUrl = "", sessionDays = SecurityPolicyDto.DefaultSessionDays, requireTotp = "Off" } });
            Assert.Equal(HttpStatusCode.OK, back.StatusCode);
        }
    }

    [DatabaseFact]
    public async Task A_wrong_value_or_an_unknown_key_is_400_and_saves_nothing()
    {
        var api = app.Platform();
        var (addressBefore, rulesBefore) = await ReadAsync();
        object[] bodies =
        [
            new { values = new { sessionDays = 0 } },
            new { values = new { sessionDays = 31, requireTotp = "Sometimes" } },
            new { values = new { sessionDays = 31, publicUrl = "ftp://files.example.com" } },
            new { values = new { sessionDays = 31, secret = "x" } },
            new { values = new { sessionDays = "many" } },
        ];
        foreach (var body in bodies)
        {
            using var response = await api.PutAsJsonAsync(new Uri("/api/configure", UriKind.Relative), body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(doc.RootElement.GetProperty("errors").EnumerateObject().Any());
        }

        var (address, rules) = await ReadAsync();
        Assert.Equal(addressBefore, address);
        Assert.Equal(rulesBefore, rules);
    }

    [DatabaseFact]
    public async Task The_clean_up_runs_and_an_unknown_or_link_action_is_404()
    {
        var api = app.Platform();
        using (var response = await api.PostAsync(new Uri("/api/actions/runMaintenance", UriKind.Relative), null))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.False(string.IsNullOrEmpty(doc.RootElement.GetProperty("message").GetString()));
        }

        // the clean-up itself: an expired session of long ago goes, a fresh one stays
        var account = await app.CreateAccountAsync();
        await app.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<HostDbContext>();
            using (sp.GetRequiredService<Kernel.Hosting.IBizHost>().RunAs(TestActors.System(null)))
            {
                db.AccountSession.Add(new Host.Accounts.Models.AccountSession { AccountId = account.PersonId, Token = Guid.NewGuid(), ExpiresDate = app.Clock.GetUtcNow().UtcDateTime.AddDays(-60) });
                db.AccountSession.Add(new Host.Accounts.Models.AccountSession { AccountId = account.PersonId, Token = Guid.NewGuid(), ExpiresDate = app.Clock.GetUtcNow().UtcDateTime.AddDays(10) });
                return await db.SaveChangesAsync();
            }
        });
        var results = await app.AsAsync(TestActors.System(null), sp => sp.GetRequiredService<IMaintenance>().RunAsync());
        Assert.Equal(1, Assert.Single(results, r => r.Kind == "sessions").Removed);
        Assert.Equal(1, await app.InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().AccountSession.CountAsync(s => s.AccountId == account.PersonId)));

        // nobody but an administrator runs it
        await Assert.ThrowsAsync<Contracts.BizException>(() => app.AsAsync(TestActors.Nobody, sp => sp.GetRequiredService<IMaintenance>().RunAsync()));

        foreach (var action in new[] { "nothing", "openApp", "backupNow" })
        {
            using var response = await api.PostAsync(new Uri("/api/actions/" + action, UriKind.Relative), null);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{action}: {(int)response.StatusCode}");
        }
    }

    [DatabaseFact]
    public async Task The_Connections_area_is_for_administrators_and_says_what_MatBiz_uses()
    {
        // cloud.account entered by hand in the Connections area (a key capability), mail.smtp from the variables
        await app.InScopeAsync(async sp =>
        {
            await sp.GetRequiredService<MatBindingStore>().SetUsedAsync(MatCapabilities.CloudAccount, new Dictionary<string, string>
            {
                [MatCapabilities.Url] = "https://cloud.example.test",
                [MatCapabilities.Key] = "cloud-key-of-the-test",
            });
            return true;
        });

        var text = await app.Platform().GetStringAsync(new Uri("/api/connections", UriKind.Relative));
        using (var doc = JsonDocument.Parse(text))
        {
            var uses = doc.RootElement.GetProperty("uses").EnumerateArray().ToDictionary(u => u.GetProperty("capability").GetString()!, u => u.Clone());
            Assert.Equal(
                new HashSet<string> { MatCapabilities.IdentityOidc, MatCapabilities.MailSmtp, MatCapabilities.AiOpenAi, MatCapabilities.CloudAccount },
                uses.Keys.ToHashSet());
            Assert.All(uses.Values, u => Assert.True(u.GetProperty("optional").GetBoolean()));
            Assert.Equal("none", uses[MatCapabilities.IdentityOidc].GetProperty("source").GetString());
            Assert.Equal("variables", uses[MatCapabilities.MailSmtp].GetProperty("source").GetString());
            Assert.Equal("byHand", uses[MatCapabilities.CloudAccount].GetProperty("source").GetString());
            var password = uses[MatCapabilities.MailSmtp].GetProperty("values").EnumerateArray().Single(v => v.GetProperty("key").GetString() == "password");
            Assert.True(password.GetProperty("value").GetProperty("isSet").GetBoolean());
            var key = uses[MatCapabilities.CloudAccount].GetProperty("values").EnumerateArray().Single(v => v.GetProperty("key").GetString() == MatCapabilities.Key);
            Assert.True(key.GetProperty("value").GetProperty("isSet").GetBoolean());
            Assert.Empty(doc.RootElement.GetProperty("offers").EnumerateArray());
            Assert.Equal("matbiz", doc.RootElement.GetProperty("contributes").GetProperty("launchers")[0].GetProperty("id").GetString());
        }

        Assert.DoesNotContain(PlatformFactory.SmtpPassword, text, StringComparison.Ordinal);
        Assert.DoesNotContain("cloud-key-of-the-test", text, StringComparison.Ordinal);

        // the page: an administrator sees the area, a person who is none gets 403
        var admin = await app.CreateAccountAsync(role: AccountRole.Admin);
        var page = await (await app.LoginAsync(admin.Email)).GetAsync(new Uri("/Settings/Connections", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("data-connections", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var person = await app.CreateAccountAsync();
        using var refused = await (await app.LoginAsync(person.Email)).GetAsync(new Uri("/Settings/Connections", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [DatabaseFact]
    public async Task Quotas_answer_the_companies_of_a_person_and_404_for_an_unknown_subject()
    {
        var person = await app.CreateAccountAsync(role: AccountRole.Admin);
        var subject = "sub-" + Guid.NewGuid().ToString("N")[..10];
        await app.InScopeAsync(sp => sp.GetRequiredService<HostDbContext>().Account
            .Where(a => a.Id == person.PersonId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.IdentitySubject, subject)));
        await app.AsAsync(TestActors.Administrator(person.PersonId), sp =>
            sp.GetRequiredService<CompanyService>().CreateAsync(new CompanyInput { Name = "Quota GmbH " + Guid.NewGuid().ToString("N")[..6] }));

        var api = app.Platform();
        using (var doc = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api/quotas/" + subject, UriKind.Relative))))
        {
            Assert.Equal(subject, doc.RootElement.GetProperty("subject").GetString());
            var companies = doc.RootElement.GetProperty("values").GetProperty("companies");
            Assert.Equal(1, companies.GetProperty("used").GetInt64());
            Assert.Equal(JsonValueKind.Null, companies.GetProperty("limit").ValueKind);
            Assert.False(companies.GetProperty("fixed").GetBoolean());
        }

        using var unknown = await api.GetAsync(new Uri("/api/quotas/nobody-" + Guid.NewGuid().ToString("N"), UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [DatabaseFact]
    public async Task The_todo_widget_lists_at_most_eight_rows()
    {
        var api = app.Platform();
        using (var doc = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api/widgets/todos", UriKind.Relative))))
        {
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(8, items.Count);
            Assert.All(items, i => Assert.False(string.IsNullOrEmpty(i.GetProperty("title").GetString())));
        }

        using var unknown = await api.GetAsync(new Uri("/api/widgets/nothing", UriKind.Relative));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // ------------------------------------------------------------------------------------------------------------- the modules

    [DatabaseFact]
    public async Task A_module_that_is_off_everywhere_contributes_no_permission_quick_action_or_value()
    {
        await SwitchOffEverywhereAsync(PlatformTestModule.ModuleId);
        var catalog = app.Services.GetRequiredService<IPlatformCatalog>();

        Assert.DoesNotContain(PlatformTestModule.ModuleId, await catalog.ModulesOnAsync());
        Assert.DoesNotContain(await catalog.PermissionsAsync(), p => p.Name.StartsWith("plat.", StringComparison.Ordinal));
        Assert.DoesNotContain(await catalog.QuickActionsAsync(), q => q.ModuleId == PlatformTestModule.ModuleId);
        Assert.DoesNotContain(await catalog.StateAsync(), v => v.Key == "platThings");

        var text = await app.ApiClient().GetStringAsync(new Uri("/api", UriKind.Relative));
        Assert.DoesNotContain("plat-things", text, StringComparison.Ordinal);
        Assert.DoesNotContain("platThings", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/plat/new", text, StringComparison.Ordinal);
        Assert.DoesNotContain("platThings", await app.Platform().GetStringAsync(new Uri("/api/state", UriKind.Relative)), StringComparison.Ordinal);

        // the kernel's rights are always there
        Assert.Contains("kernel-audit-read", text, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Switching_a_module_on_shows_its_permissions_at_the_next_call()
    {
        await SwitchOffEverywhereAsync(PlatformTestModule.ModuleId);
        var client = app.ApiClient();
        Assert.DoesNotContain("plat-things-read", await client.GetStringAsync(new Uri("/api", UriKind.Relative)), StringComparison.Ordinal);

        var company = await app.CreateCompanyAsync("Switch GmbH " + Guid.NewGuid().ToString("N")[..6]);
        await app.AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(PlatformTestModule.ModuleId, withRequirements: false));

        using var doc = JsonDocument.Parse(await client.GetStringAsync(new Uri("/api", UriKind.Relative)));
        var permissions = doc.RootElement.GetProperty("permissions").EnumerateArray().ToDictionary(p => p.GetProperty("key").GetString()!, p => p.Clone());
        Assert.Equal(["admin", "user"], permissions["plat-things-read"].GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["admin"], permissions["plat-things-manage"].GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
        Assert.False(string.IsNullOrEmpty(permissions["plat-things-manage"].GetProperty("hint").GetString()));
        Assert.Contains(doc.RootElement.GetProperty("contributes").GetProperty("quickActions").EnumerateArray(), q => q.GetProperty("url").GetString() == "/plat/new");
        Assert.Contains(doc.RootElement.GetProperty("state").EnumerateArray(), s => s.GetProperty("key").GetString() == "platThings");
        Assert.Contains("\"platThings\"", await app.Platform().GetStringAsync(new Uri("/api/state", UriKind.Relative)), StringComparison.Ordinal);

        await SwitchOffEverywhereAsync(PlatformTestModule.ModuleId);
        Assert.DoesNotContain("plat-things-read", await client.GetStringAsync(new Uri("/api", UriKind.Relative)), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task Every_permission_key_fits_the_contract_and_maps_back_to_one_right()
    {
        // every module on somewhere, so that every right of the installation is described
        var company = await app.CreateCompanyAsync("Rights GmbH " + Guid.NewGuid().ToString("N")[..6]);
        await app.AsAsync(TestActors.Admin(company.Id), async sp =>
        {
            foreach (var module in sp.GetRequiredService<IModules>().All)
            {
                await sp.GetRequiredService<ModuleSwitchService>().EnableAsync(module.Id, withRequirements: true);
            }
        });

        var all = app.Services.GetRequiredService<IModules>().AllContributions<Contracts.Modules.RightDefinition>().Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(await app.ApiClient().GetStringAsync(new Uri("/api", UriKind.Relative)));
        var keys = doc.RootElement.GetProperty("permissions").EnumerateArray().Select(p => p.GetProperty("key").GetString()!).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.All(keys, k => Assert.Matches("^[a-z0-9][a-z0-9_-]{0,63}$", k));
        Assert.Equal(all, keys.Select(PlatformKeys.FromPlatform).ToHashSet(StringComparer.Ordinal));
        Assert.Equal(all.Count, all.Select(PlatformKeys.ToPlatform).Distinct(StringComparer.Ordinal).Count());

        await SwitchOffEverywhereAsync(PlatformTestModule.ModuleId);
    }

    // ------------------------------------------------------------------------------------------------------------- helpers

    private static async Task<Dictionary<string, long>> ValuesAsync(HttpClient api)
    {
        using var doc = JsonDocument.Parse(await api.GetStringAsync(new Uri("/api/state", UriKind.Relative)));
        return doc.RootElement.GetProperty("values").EnumerateObject()
            .Where(p => p.Value.GetProperty("value").ValueKind == JsonValueKind.Number)
            .ToDictionary(p => p.Name, p => p.Value.GetProperty("value").GetInt64());
    }

    /// <summary>The address as <c>/Settings/General</c> reads it and the rules of <c>/Settings/Security</c>.</summary>
    private Task<(string? Address, SecurityPolicyDto Rules)> ReadAsync() => app.AsAsync(TestActors.System(null), async sp =>
    {
        var form = await sp.GetRequiredService<SettingsService>().FormAsync("kernel", Contracts.Settings.SettingScope.Global);
        var address = form.Values.Single(v => v.Key == KernelSettings.PublicUrl).Value;
        var rules = await sp.GetRequiredService<SecurityPolicyService>().GetAsync();
        return (string.IsNullOrEmpty(address) ? null : address, rules with { Revision = 0 });
    });

    private async Task SwitchOffEverywhereAsync(string module)
    {
        var companies = await app.InScopeAsync(async sp =>
        {
            using (sp.GetRequiredService<Kernel.Hosting.IBizHost>().RunAs(TestActors.System(null)))
            {
                return await sp.GetRequiredService<KernelDbContext>().Set<Company>().Select(c => c.Id).ToListAsync();
            }
        });
        foreach (var company in companies.Where(c => app.Services.GetRequiredService<IModules>().IsOn(module, c)))
        {
            await app.AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(module));
        }
    }
}
