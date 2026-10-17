using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MatBiz.Modules.Crm;
using MatBiz.Modules.Crm.Data;
using MatBiz.Plugins.Sample;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Data;
using MatBiz.Tests.Platform;
using MatBiz.Web.Data;
using MatBiz.Web.Data.Entities;
using MatBiz.Web.Platform;
using MatBiz.Web.Services.Backup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Integration;

/// <summary>The platform against a real PostgreSQL: tenants, rights, the API, events, webhooks, backup and the plugin life cycle.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class PlatformTests(AppFixture app)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DatabaseFact]
    public async Task The_data_of_one_tenant_is_invisible_to_another()
    {
        await app.EnsureSetupAsync();
        var a = await app.CreateTenantAsync("Mandant A");
        var b = await app.CreateTenantAsync("Mandant B");
        var keyA = await app.CreateKeyAsync(a, CrmModule.Permissions.Read, CrmModule.Permissions.Write);
        var keyB = await app.CreateKeyAsync(b, CrmModule.Permissions.Read, CrmModule.Permissions.Write);

        var created = await app.ApiClient(keyA).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nur in A", city = "Köln" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var customer = await created.Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = customer.GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(keyA).GetAsync($"/api/v1/crm/customers/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(keyB).GetAsync($"/api/v1/crm/customers/{id}")).StatusCode);
        var listB = await app.ApiClient(keyB).GetFromJsonAsync<JsonElement>("/api/v1/crm/customers", Json);
        Assert.DoesNotContain(listB.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetInt64() == id);

        // Every tenant numbers its customers from 1.
        var inB = await (await app.ApiClient(keyB).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nur in B" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        Assert.EndsWith("00001", inB.GetProperty("number").GetString());
    }

    [DatabaseFact]
    public async Task A_key_has_exactly_its_rights_and_a_revoked_key_nothing()
    {
        var tenant = await app.EnsureSetupAsync();
        var reader = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read);
        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(reader).GetAsync("/api/v1/crm/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ApiClient(reader).PostAsJsonAsync("/api/v1/crm/customers", new { name = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateClient().GetAsync("/api/v1/crm/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.ApiClient("mbk_falsch").GetAsync("/api/v1/crm/customers")).StatusCode);

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            var key = await db.ApiKey.OrderByDescending(k => k.Id).FirstAsync();
            await sp.GetRequiredService<ApiKeyService>().RevokeAsync(key.Id);
            return 0;
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.ApiClient(reader).GetAsync("/api/v1/crm/customers")).StatusCode);
    }

    [DatabaseFact]
    public async Task A_delete_is_soft_audited_and_published()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write, CrmModule.Permissions.Delete);
        var created = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Wird gelöscht" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = created.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent, (await app.ApiClient(key).DeleteAsync($"/api/v1/crm/customers/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(key).GetAsync($"/api/v1/crm/customers/{id}")).StatusCode);

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var crm = sp.GetRequiredService<CrmDbContext>();
            var row = await crm.Customer.IgnoreQueryFilters().SingleAsync(c => c.Id == id);
            Assert.Equal(UpdateState.Deleted, row.UpdateState);
            Assert.Contains(await crm.OutboxMessage.Where(m => m.Type == CrmModule.Events.CustomerDeleted).Select(m => m.Payload).ToListAsync(), p => p.Contains("Wird gelöscht"));
            var platform = sp.GetRequiredService<PlatformDbContext>();
            Assert.True(await platform.AuditLog.AnyAsync(a => a.Source == "crm" && a.EntityType == nameof(Customer) && a.EntityId == id && a.Action == "deleted"));
            Assert.Contains(await platform.AuditLog.Where(a => a.EntityId == id && a.Action == "created").Select(a => a.Changes).ToListAsync(), c => c != null && c.Contains("Wird gelöscht"));
            return 0;
        });
    }

    [DatabaseFact]
    public async Task An_event_reaches_the_webhooks_of_its_tenant_only()
    {
        var tenant = await app.EnsureSetupAsync();
        var other = await app.CreateTenantAsync("Ohne Webhook");
        var hookId = await app.AsAdminInAsync(tenant, async sp =>
        {
            var db = sp.GetRequiredService<PlatformDbContext>();
            var hook = new WebhookSubscription { Name = "Test", Url = "http://127.0.0.1:9/hook", SecretProtected = "x", EventTypes = [CrmModule.Events.CustomerCreated] };
            db.WebhookSubscription.Add(hook);
            await db.SaveChangesAsync();
            return hook.Id;
        });

        var mine = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Write);
        var theirs = await app.CreateKeyAsync(other, CrmModule.Permissions.Write);
        await app.ApiClient(mine).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Für den Webhook" });
        await app.ApiClient(theirs).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nicht für den Webhook" });
        await app.Services.GetRequiredService<EventDispatcher>().DispatchOnceAsync(CancellationToken.None);

        await app.WithScopeAsync(async sp =>
        {
            var deliveries = await sp.GetRequiredService<PlatformDbContext>().WebhookDelivery.Where(d => d.SubscriptionId == hookId).ToListAsync();
            Assert.Contains(deliveries, d => d.Payload.Contains("Für den Webhook"));
            Assert.DoesNotContain(deliveries, d => d.Payload.Contains("Nicht für den Webhook"));
            var envelope = JsonDocument.Parse(deliveries.First(d => d.Payload.Contains("Für den Webhook")).Payload).RootElement;
            Assert.Equal(CrmModule.Events.CustomerCreated, envelope.GetProperty("type").GetString());
            Assert.Equal(1, envelope.GetProperty("version").GetInt32());
            Assert.Equal(tenant, envelope.GetProperty("tenantId").GetInt64());
        });
    }

    [DatabaseFact]
    public async Task A_module_switched_off_answers_404_and_comes_back()
    {
        var tenant = await app.CreateTenantAsync("Ohne CRM");
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read);
        var registry = app.Services.GetRequiredService<ModuleRegistry>();
        var factory = app.Services.GetRequiredService<IDbContextFactory<PlatformDbContext>>();
        Assert.Null(await registry.SetEnabledAsync(factory, tenant, CrmModule.ModuleId, false));
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(key).GetAsync("/api/v1/crm/customers")).StatusCode);
        Assert.Null(await registry.SetEnabledAsync(factory, tenant, CrmModule.ModuleId, true));
        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(key).GetAsync("/api/v1/crm/customers")).StatusCode);
        Assert.NotNull(await registry.SetEnabledAsync(factory, tenant, PlatformCoreModule.ModuleId, false));
    }

    [DatabaseFact]
    public async Task A_backup_brings_back_the_data_of_every_module()
    {
        var tenant = await app.EnsureSetupAsync();
        var key = await app.CreateKeyAsync(tenant, CrmModule.Permissions.Read, CrmModule.Permissions.Write, CrmModule.Permissions.Delete);
        var created = await (await app.ApiClient(key).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Aus der Sicherung" })).Content.ReadFromJsonAsync<JsonElement>(Json);
        var id = created.GetProperty("id").GetInt64();

        var file = await app.WithScopeAsync(sp => sp.GetRequiredService<BackupService>().CreateFileAsync(BackupScope.SystemOnly, null));
        await app.ApiClient(key).DeleteAsync($"/api/v1/crm/customers/{id}");
        Assert.Equal(HttpStatusCode.NotFound, (await app.ApiClient(key).GetAsync($"/api/v1/crm/customers/{id}")).StatusCode);

        var result = await app.WithScopeAsync(sp => sp.GetRequiredService<BackupService>().RestoreAsync(file, new RestoreOptions(Files: false, Settings: false)));
        Assert.True(result.Tables > 10);
        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(key).GetAsync($"/api/v1/crm/customers/{id}")).StatusCode);

        // The numbers go on after the restore (the sequences follow the restored rows).
        var next = await app.ApiClient(key).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Nach der Wiederherstellung" });
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        File.Delete(file);
    }

    [DatabaseFact]
    public async Task The_plugin_life_cycle_install_enable_update_disable_uninstall()
    {
        var tenant = await app.EnsureSetupAsync();
        byte[] Package(string version)
        {
            var manifest = File.ReadAllText(Path.Combine(PluginTests.Root(), "plugins", "MatBiz.Plugins.Sample", "plugin.json"));
            manifest = System.Text.RegularExpressions.Regex.Replace(manifest, "\"version\": \"[^\"]+\"", $"\"version\": \"{version}\"");
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("plugin.json").Open(), Encoding.UTF8))
                {
                    w.Write(manifest);
                }

                zip.CreateEntryFromFile(typeof(HelloModule).Assembly.Location, "MatBiz.Plugins.Sample.dll");
            }

            return buffer.ToArray();
        }

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var plugins = sp.GetRequiredService<PluginService>();
            var paths = sp.GetRequiredService<PluginPaths>();
            var installed = await plugins.InstallAsync(new MemoryStream(Package("1.0.0")), "sample.zip");
            Assert.Empty(installed.Errors);
            Assert.Equal(PluginState.Installed, installed.Plugin!.State);

            var (refused, _) = await plugins.EnableAsync(HelloModule.ModuleId, [], tenant);
            Assert.NotNull(refused);
            var (error, _) = await plugins.EnableAsync(HelloModule.ModuleId, installed.Plugin.RequestedPermissions, tenant);
            Assert.Null(error);
            var enabled = PluginLoader.ReadEnabled(paths);
            Assert.Contains(enabled, p => p.Id == HelloModule.ModuleId && p.Version == "1.0.0");
            Assert.True((await plugins.FindAsync(HelloModule.ModuleId))!.NeedsRestart);

            var same = await plugins.InstallAsync(new MemoryStream(Package("1.0.0")), "sample.zip");
            Assert.Contains(same.Errors, e => e.Contains("höhere Version", StringComparison.Ordinal));
            var update = await plugins.InstallAsync(new MemoryStream(Package("1.1.0")), "sample.zip");
            Assert.True(update.IsUpdate);
            Assert.Equal("1.0.0", update.Plugin!.PreviousVersion);
            Assert.Contains(PluginLoader.ReadEnabled(paths), p => p.Version == "1.1.0");

            // What the start of the application does: the files are checked against the hash and the module is loaded.
            var loaded = PluginLoader.LoadEnabled(paths, allowed: true, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            Assert.Contains(loaded, r => r.Id == HelloModule.ModuleId && r.Error is null && r.Modules.Single().Id == HelloModule.ModuleId);
            File.AppendAllText(Path.Combine(paths.Folder(HelloModule.ModuleId, "1.1.0"), "plugin.json"), " ");
            Assert.Contains(PluginLoader.LoadEnabled(paths, true, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance), r => r.Error is not null && r.Error.Contains("Hash", StringComparison.Ordinal));

            Assert.NotNull(await plugins.UninstallAsync(HelloModule.ModuleId, dropData: false));
            Assert.Null(await plugins.DisableAsync(HelloModule.ModuleId));
            Assert.Empty(PluginLoader.ReadEnabled(paths));
            Assert.Null(await plugins.UninstallAsync(HelloModule.ModuleId, dropData: true));
            Assert.Null(await plugins.FindAsync(HelloModule.ModuleId));
            Assert.False(Directory.Exists(Path.Combine(paths.Root, HelloModule.ModuleId)));
            return 0;
        });
    }

    [DatabaseFact]
    public async Task A_remote_plugin_gets_a_key_with_its_rights_and_a_webhook()
    {
        var tenant = await app.EnsureSetupAsync();
        var manifest = File.ReadAllBytes(Path.Combine(PluginTests.Root(), "plugins", "remote-sample", "plugin.json"));
        var secrets = await app.AsAdminInAsync(tenant, async sp =>
        {
            var plugins = sp.GetRequiredService<PluginService>();
            var installed = await plugins.InstallAsync(new MemoryStream(manifest), "plugin.json");
            Assert.Empty(installed.Errors);
            var (error, secrets) = await plugins.EnableAsync("remote-sample", installed.Plugin!.RequestedPermissions, tenant);
            Assert.Null(error);
            var db = sp.GetRequiredService<PlatformDbContext>();
            Assert.True(await db.WebhookSubscription.AnyAsync(w => w.PluginId == "remote-sample" && w.Url == "https://integration.example.com/matbiz/webhook"));
            return secrets!;
        });

        Assert.Equal(HttpStatusCode.OK, (await app.ApiClient(secrets.ApiKey).GetAsync("/api/v1/crm/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await app.ApiClient(secrets.ApiKey).PostAsJsonAsync("/api/v1/crm/customers", new { name = "Darf nicht" })).StatusCode);

        await app.AsAdminInAsync(tenant, async sp =>
        {
            var plugins = sp.GetRequiredService<PluginService>();
            Assert.Null(await plugins.DisableAsync("remote-sample"));
            Assert.Null(await plugins.UninstallAsync("remote-sample", false));
            return 0;
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.ApiClient(secrets.ApiKey).GetAsync("/api/v1/crm/customers")).StatusCode);
    }

    [DatabaseFact]
    public async Task Every_page_answers_for_an_administrator()
    {
        await app.EnsureSetupAsync();
        var client = app.NewClient();
        await AppFixture.LoginAsync(client, AppFixture.AdminEmail, AppFixture.AdminPassword);
        string[] pages =
        [
            "/", "/Search?q=te", "/crm/Customers", "/crm/Customers/Edit", "/crm/Contacts", "/crm/Contacts/Edit", "/Admin/Users", "/Admin/Users/Edit", "/Admin/Tenants",
            "/Admin/Tenants/Edit", "/Admin/Permissions", "/Admin/Modules", "/Admin/Modules/Settings?id=crm", "/Admin/Modules/Settings?id=crm&level=tenant",
            "/Admin/Modules/Settings?id=platform", "/Admin/Plugins", "/Admin/ApiKeys", "/Admin/ApiKeys/Create", "/Admin/Webhooks", "/Admin/Webhooks/Edit",
            "/Admin/Events", "/Admin/Shares", "/Admin/Audit", "/Admin/Security", "/Admin/System", "/Admin/Backup", "/Admin/Backup/Plans", "/Admin/Backup/Plans/Edit",
            "/Admin/Backup/Targets", "/Admin/Backup/Targets/Edit", "/Admin/Backup/Restore", "/Account/Profile", "/Account/Security",
        ];
        foreach (var page in pages)
        {
            var response = await client.GetAsync(page);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page}: {(int)response.StatusCode}");
            var html = await response.Content.ReadAsStringAsync();
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(html, "<h1[ >]").Count);
            Assert.DoesNotContain(" style=\"", html, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task A_user_does_not_reach_the_administration()
    {
        var tenant = await app.EnsureSetupAsync();
        await app.AsAdminInAsync(tenant, async sp =>
        {
            var users = sp.GetRequiredService<MatBiz.Web.Services.Auth.UserService>();
            if (!await users.EmailTakenAsync("user@example.test"))
            {
                var user = await users.CreateAsync("user@example.test", "Test User", MatBiz.Sdk.Security.PlatformRole.User, "User-Passwort-2026");
                await sp.GetRequiredService<MatBiz.Web.Services.TenantService>().SetTenantsAsync(user.Id, [tenant]);
            }

            return 0;
        });
        var client = app.NewClient();
        await AppFixture.LoginAsync(client, "user@example.test", "User-Passwort-2026");
        var admin = await client.GetAsync("/Admin/Users");
        Assert.Equal(HttpStatusCode.Redirect, admin.StatusCode);
        Assert.Contains("AccessDenied", admin.Headers.Location!.ToString(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/crm/Customers")).StatusCode);
    }
}
