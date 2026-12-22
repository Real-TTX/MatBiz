using System.Net;
using System.Net.Http.Json;
using MatBiz.Contracts.Rights;
using MatBiz.Host.Platform;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Rights;
using MatBiz.Tests.Support;
using MatPlatform;

namespace MatBiz.Tests.Platform;

/// <summary>
/// MatBiz's description of itself for the platform (MatPlatform 2.7.0, contract 2; C-01), without a database: valid for MatPlatform's validator in both
/// languages against MatUi's sprite, with the host alone and with everything the services can add; what MatBiz consumes and adds to a home screen.
/// </summary>
public sealed class PlatformDefinitionTests
{
    /// <summary>What a running installation knows: every tile of the kernel and the host, a right of each level, an entry of "New", the list widget, a plan.</summary>
    internal static PlatformFacts Full(string? publicUrl = null) => new(
        [
            new(KernelRights.AuditRead, "rights.Kernel.AuditRead", "rights.Kernel.AuditRead.Hint", [PlatformRoles.Admin]),
            new("sample.notes.read", "sample.Right.NotesRead", null, [PlatformRoles.Admin, PlatformRoles.User]),
        ],
        [new("sample.Menu.Notes", "/sample", "file-text", "sample")],
        [
            new(PlatformTiles.Companies, "platform.Value.Companies", PlatformValueKinds.Number, "briefcase", 2L),
            new(PlatformTiles.ModulesOn, "platform.Value.ModulesOn", PlatformValueKinds.Number, "grid", 1L),
            new("pendingEvents", "platform.Value.PendingEvents", PlatformValueKinds.Number, "activity", 0L),
            new("failedWebhooks", "platform.Value.FailedWebhooks", PlatformValueKinds.Number, "plug", 0L, WarnAbove: 0),
            new("activeUsers", "platform.Value.ActiveUsers", PlatformValueKinds.Number, "users", 3L),
            new("lastBackup", "platform.Value.LastBackup", PlatformValueKinds.Time, "archive", null),
        ],
        [new("todos", "platform.Widget.Overview", "list-checks", "/")],
        CanBackUp: true,
        publicUrl);

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task The_description_is_valid(string language)
    {
        await using var app = new TestApp(db: null, sample: false);
        var icons = PlatformIcons.Of(app.Services);
        Assert.Contains("dashboard", icons);

        foreach (var facts in new[] { PlatformFacts.None, Full(), Full("https://erp.example.com") })
        {
            var definition = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, facts), language);
            Assert.Empty(MatPlatformValidator.Validate(definition, icons));
            Assert.True(File.Exists(Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", definition.App.Icon!.TrimStart('/'))), definition.App.Icon);
            Assert.All(definition.Contributes!.Launchers, l => Assert.True(File.Exists(Path.Combine(SourceTree.Src, "MatBiz", "wwwroot", l.Icon.TrimStart('/'))), l.Icon));
        }

        var full = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full()), language);
        Assert.Equal(["overview", "settings"], full.Pages.Select(p => p.Id));
        Assert.Equal(["version", "companies", "modulesOn", "pendingEvents", "failedWebhooks", "activeUsers", "lastBackup"], full.State.Select(s => s.Key));
        Assert.Equal(["publicUrl", "sessionDays", "requireTotp"], full.Configure.Select(f => f.Key));
        Assert.Equal(["Off", "Admins", "All"], full.Configure[2].Options!.Select(o => o.Value));
        Assert.Equal(["openApp", "openConnections", "openModules", "runMaintenance", "backupNow"], full.Actions.Select(a => a.Id));
        Assert.Equal(["/", "/Settings/Connections", "/Settings/Modules", null, null], full.Actions.Select(a => a.Url));
        Assert.All(full.Actions.Where(a => a.Kind == "post"), a => Assert.False(string.IsNullOrEmpty(a.Confirm)));
        Assert.Equal(["admin", "user"], full.Roles!.Select(r => r.Key));
        Assert.Equal(["kernel-audit-read", "sample-notes-read"], full.Permissions!.Select(p => p.Key));
        Assert.Equal(["admin", "user"], full.Permissions![1].Roles);
        var quota = Assert.Single(full.Quotas!);
        Assert.Equal(("companies", MatQuotaUnits.Count), (quota.Key, quota.Unit));

        // the launcher with the entries of the menu "New", the widgets only for administrators
        var contributes = full.Contributes!;
        var launcher = Assert.Single(contributes.Launchers);
        Assert.Equal(("matbiz", "MatBiz", "/logo.svg", "/"), (launcher.Id, launcher.Label, launcher.Icon, launcher.Url));
        Assert.Equal(["/sample"], contributes.QuickActions.Select(q => q.Url));
        Assert.Equal(["overview", "todos"], contributes.Widgets.Select(w => w.Id));
        Assert.All(contributes.Widgets, w => Assert.Equal(MatAudience.Admin, w.Audience));
        Assert.Equal(["companies", "activeUsers", "modulesOn", "lastBackup"], contributes.Widgets[0].Items);
        Assert.Equal(MatWidgetKinds.List, contributes.Widgets[1].Kind);

        // without a plan there is no button to back up, without the services no rights, entries or lists
        Assert.DoesNotContain(MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full() with { CanBackUp = false }), language).Actions, a => a.Id == "backupNow");
        var none = MatPlatformBuilder.Build(AppPlatform.Describe, language);
        Assert.Null(none.Permissions);
        Assert.Empty(none.Contributes!.QuickActions);
        Assert.Equal(["overview"], none.Contributes.Widgets.Select(w => w.Id));
    }

    [Fact]
    public void The_texts_follow_the_language()
    {
        // the texts of the pages (the entry of the sample module), also when no app ran before in this process
        MatBiz.Kernel.Texts.TextCatalog.AddSource(typeof(MatBiz.Web.Hosting.MatBizWeb).Assembly);
        var de = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full()), "de");
        var en = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full()), "en");

        Assert.Equal(("Modulares ERP", "Modular ERP"), (de.App.Description, en.App.Description));
        Assert.Equal(("Übersicht", "Overview"), (de.Pages[0].Label, en.Pages[0].Label));
        Assert.Equal(("Firmen", "Companies"), (de.State[1].Label, en.State[1].Label));
        Assert.Equal(("Benutzer", "User"), (de.Roles![1].Label, en.Roles![1].Label));
        Assert.Equal(("Sendet Mails über", "Sends mail through"), (de.Consumes[1].Label, en.Consumes[1].Label));
        Assert.Equal(("Pflicht für alle", "Required for everybody"), (de.Configure[2].Options![2].Label, en.Configure[2].Options![2].Label));
        Assert.Equal(("Notizen", "Notes"), (de.Contributes!.QuickActions[0].Label, en.Contributes!.QuickActions[0].Label));
    }

    [Fact]
    public void MAT_PUBLIC_URL_fixes_the_public_address()
    {
        Assert.Null(MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full()), "en").Configure.Single(f => f.Key == "publicUrl").Fixed);
        var field = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full("https://erp.example.com")), "en").Configure.Single(f => f.Key == "publicUrl");
        Assert.True(field.Fixed);
        Assert.Contains("MAT_PUBLIC_URL", field.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void MatBiz_consumes_four_capabilities_all_optional_and_provides_none()
    {
        foreach (var language in new[] { "de", "en" })
        {
            var definition = MatPlatformBuilder.Build(o => AppPlatform.Describe(o, Full()), language);
            Assert.Equal(MatApiDefinition.ContractVersion, definition.Contract);
            Assert.Empty(definition.Provides);
            Assert.Equal(
                [MatCapabilities.IdentityOidc, MatCapabilities.MailSmtp, MatCapabilities.AiOpenAi, MatCapabilities.CloudAccount],
                definition.Consumes.Select(c => c.Capability));
            Assert.All(definition.Consumes, c => Assert.True(c.Optional));
            Assert.All(definition.Consumes, c => Assert.False(string.IsNullOrWhiteSpace(c.Label)));
        }
    }

    [Fact]
    public async Task The_api_answers_anonymously_with_matbiz_its_accent_and_contract_2()
    {
        await using var app = new TestApp(db: null, sample: false);

        var definition = await app.CreateClient().GetFromJsonAsync<MatApiDefinition>(new Uri("/api", UriKind.Relative), MatApiDefinition.Json);

        Assert.NotNull(definition);
        Assert.Equal("matbiz", definition.App.Id);
        Assert.Equal("MatBiz", definition.App.Name);
        Assert.Equal("#17b0a7", definition.App.Accent);
        Assert.Equal(AppPlatform.Accent, definition.App.Accent);
        Assert.Equal(2, definition.Contract);
        Assert.Empty(MatPlatformValidator.Validate(definition, PlatformIcons.Of(app.Services)));
    }

    [Fact]
    public async Task The_state_wants_the_key()
    {
        await using var app = new TestApp(db: null, sample: false);
        HttpClient client;
        using (new EnvironmentScope(new Dictionary<string, string?> { ["MAT_API_KEY"] = "test-key-of-the-state" }))
        {
            client = app.CreateClient();
        }

        using var without = await client.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, without.StatusCode);

        using var wrong = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/state", UriKind.Relative));
        wrong.Headers.Add("X-Api-Key", "another-key");
        using var refused = await client.SendAsync(wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/state", UriKind.Relative));
        request.Headers.Add("X-Api-Key", "test-key-of-the-state");
        using var with = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, with.StatusCode);
        Assert.Contains("\"version\"", await with.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_key_the_state_is_closed_to_everyone()
    {
        await using var app = new TestApp(db: null, sample: false);
        HttpClient client;
        using (new EnvironmentScope(PlatformVariables.Cleared))
        {
            client = app.CreateClient();
        }

        using var response = await client.GetAsync(new Uri("/api/state", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Every_right_maps_to_its_platform_key_and_back()
    {
        foreach (var right in new[] { KernelRights.AuditRead, "sample.notes.read", "contacts.contact.write" })
        {
            Assert.Matches("^[a-z0-9][a-z0-9_-]{0,63}$", PlatformKeys.ToPlatform(right));
            Assert.Equal(right, PlatformKeys.FromPlatform(PlatformKeys.ToPlatform(right)));
        }
    }
}

/// <summary>The variables of the platform, all unset: the app as it starts on its own (no Mattiverse, no MatIdentity, no MatSMTP).</summary>
public static class PlatformVariables
{
    public static IReadOnlyDictionary<string, string?> Cleared { get; } = new[]
    {
        "MAT_API_KEY", "MAT_PUBLIC_URL", "MAT_INTERNAL_URL", "MAT_FRAME_ANCESTORS",
        "MATIDENTITY_AUTHORITY", "MATIDENTITY_CLIENT_ID", "MATIDENTITY_CLIENT_SECRET", "MATIDENTITY_INTERNAL_URL",
        "MATSMTP_HOST", "MATSMTP_PORT", "MATSMTP_USERNAME", "MATSMTP_PASSWORD", "MATSMTP_FROM", "MATSMTP_TLS",
    }.ToDictionary(k => k, _ => (string?)null);
}
