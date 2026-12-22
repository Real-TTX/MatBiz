using System.Globalization;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Accounts;
using MatBiz.Contracts.Backup;
using MatBiz.Contracts.Settings;
using MatBiz.Host.Accounts;
using MatBiz.Host.Backup;
using MatBiz.Kernel.Companies;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Platform;
using MatBiz.Kernel.Rights;
using MatBiz.Kernel.Settings;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Platform;

/// <summary>
/// MatBiz as an app of the platform contract (MatDesign docs/PLATFORM.md, contract 2) on the copy of MatPlatform (the folder <c>MatPlatform/</c>, C-01):
/// how a consumer such as Mattiverse shows it (<see cref="Describe(MatPlatformBuilder, PlatformFacts)"/>: tiles, the few settings, buttons, roles, rights,
/// the quota <c>companies</c>, what it consumes and what it adds to a home screen) and its values. The description follows the modules that are on in at
/// least one company (<see cref="IPlatformCatalog"/>); the values come from the services of the kernel and the host, never from a DbContext here. The
/// calls of the platform act as the system of the installation, named after the caller (the audit log says who changed a setting). Texts:
/// <c>platform.*</c> in the text catalogue.
/// </summary>
internal sealed class AppPlatform(
    IBizHost host,
    IPlatformCatalog catalog,
    BizMigrator migrator,
    SettingsService settings,
    SecurityPolicyService policy,
    IMaintenance maintenance,
    IBackups backups,
    IBackupPlans plans,
    CompanyService companies,
    AccountService accounts,
    MatPlatformSettings platform,
    ILogger<AppPlatform> logger)
    : IMatPlatformState, IMatPlatformConfiguration, IMatPlatformActions, IMatPlatformHealth, IMatPlatformQuotas, IMatPlatformWidgets
{
    /// <summary>The id of MatBiz in the platform (and the default client id at MatIdentity), as in MatDesign's registry.</summary>
    public const string AppId = "matbiz";

    /// <summary>The accent of MatBiz (owner's decision 9 of the rebuild); <c>wwwroot/css/app.css</c> sets the same for the pages.</summary>
    public const string Accent = "#17b0a7";

    /// <summary>The picture of the launcher on the home screen of a shell.</summary>
    public const string Logo = "/logo.svg";

    /// <summary>The keys of the settings.</summary>
    public const string PublicUrl = KernelSettings.PublicUrl;
    public const string SessionDays = "sessionDays";
    public const string RequireTotp = "requireTotp";

    /// <summary>The ids of the post actions.</summary>
    public const string RunMaintenance = "runMaintenance";
    public const string BackupNow = "backupNow";

    /// <summary>The quota of the companies a person may create.</summary>
    public const string CompaniesQuota = "companies";

    /// <summary>The tiles the widget <c>overview</c> shows when they are there, in this order (at most four).</summary>
    private static readonly string[] OverviewTiles = [PlatformTiles.Companies, "activeUsers", PlatformTiles.ModulesOn, "lastBackup"];

    /// <summary>The description with what the running app knows: <paramref name="description"/> is null before the services exist.</summary>
    public static void Describe(MatPlatformBuilder o, PlatformDescription? description) => Describe(o, description?.Current() ?? PlatformFacts.None);

    /// <summary>The description of the host alone (no modules, no tiles of the services): what MatPlatform checks at the start.</summary>
    public static void Describe(MatPlatformBuilder o) => Describe(o, PlatformFacts.None);

    /// <summary>The MatApiDefinition of MatBiz (<c>GET /api</c>) from <paramref name="facts"/>; <c>auth</c> and <c>endpoints</c> are set by MatPlatform.</summary>
    public static void Describe(MatPlatformBuilder o, PlatformFacts facts)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(facts);

        // the texts of the host, also when the definition is built without the app (tests)
        TextCatalog.AddSource(typeof(AppPlatform).Assembly);
        var language = o.Language;
        string L(string key, params object[] args) => Text.In(language, key, args);

        o.App(AppId, "MatBiz", L("platform.Description"), AppInfo.Version, "/favicon.svg", Accent, "/");

        // What MatBiz uses of other apps: each optional, MatBiz does its whole job without them.
        o.Consumes(MatCapabilities.IdentityOidc, optional: true, label: L("platform.Consumes.Identity"));
        o.Consumes(MatCapabilities.MailSmtp, optional: true, label: L("platform.Consumes.Mail"));
        o.Consumes(MatCapabilities.AiOpenAi, optional: true, label: L("platform.Consumes.Ai"));

        // not cloud.account: MatBiz connects itself with MatCloud (C-04) and reads no binding for it, so the area "Weitere Anbindungen" must not offer a form

        // the tiles: the version, then what the kernel, the host and the modules that are on somewhere count
        var tiles = facts.Tiles.Where(t => t.Key != "version").GroupBy(t => t.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
        o.Tile("version", L("platform.Tile.Version"), "text", icon: "tag");
        foreach (var tile in tiles)
        {
            o.Tile(new MatStateItem(tile.Key, L(tile.LabelKey), tile.Kind) { Icon = tile.Icon, WarnAbove = tile.WarnAbove });
        }

        List<string> actions = ["openApp", "openConnections", "openModules", RunMaintenance];
        if (facts.CanBackUp)
        {
            actions.Add(BackupNow);
        }

        o.Page("overview", L("platform.Page.Overview"), "dashboard",
            MatSection.Tiles([.. tiles.Select(t => t.Key).Prepend("version")]),
            MatSection.Actions([.. actions]));
        o.Page("settings", L("platform.Page.Settings"), "settings",
            MatSection.Form(L("platform.Group.Address"), PublicUrl),
            MatSection.Form(L("platform.Group.SignIn"), SessionDays, RequireTotp));

        var address = new MatField(PublicUrl, L("platform.Field.PublicUrl"), "url")
        {
            Max = 200,
            Placeholder = "https://erp.example.com",
            Hint = L("platform.Field.PublicUrl.Hint"),
        };
        o.Field(facts.PublicUrl is null ? address : address with { Fixed = true, Hint = L("platform.Field.PublicUrl.Fixed") });
        o.Field(new MatField(SessionDays, L("platform.Field.SessionDays"), "number")
        {
            Required = true,
            Min = SecurityPolicyDto.MinSessionDays,
            Max = SecurityPolicyDto.MaxSessionDays,
            Hint = L("platform.Field.SessionDays.Hint"),
        });
        o.Field(new MatField(RequireTotp, L("platform.Field.RequireTotp"), "select")
        {
            Required = true,
            Options = [.. Enum.GetValues<SecondStepPolicy>().Select(p => new MatOption(p.ToString(), L("platform.Field.RequireTotp." + p)))],
        });

        o.LinkAction("openApp", L("platform.Action.Open"), "external", "/");
        o.LinkAction("openConnections", L("platform.Action.Connections"), "plug", "/Settings/Connections");
        o.LinkAction("openModules", L("platform.Action.Modules"), "grid", "/Settings/Modules");
        o.PostAction(RunMaintenance, L("platform.Action.Maintenance"), "broom", L("platform.Action.Maintenance.Confirm"));
        if (facts.CanBackUp)
        {
            o.PostAction(BackupNow, L("platform.Action.BackupNow"), "archive", L("platform.Action.BackupNow.Confirm"));
        }

        // the roles of the installation (K-03), the most powerful first; the rights of the kernel and of every module that is on somewhere
        o.Role(PlatformRoles.Admin, L("platform.Role.Admin"));
        o.Role(PlatformRoles.User, L("platform.Role.User"));
        foreach (var right in facts.Permissions)
        {
            o.Permission(PlatformKeys.ToPlatform(right.Name), L(right.LabelKey), right.HintKey is { } hint ? L(hint) : null, [.. right.DefaultRoles]);
        }

        o.Quota(CompaniesQuota, L("platform.Quota.Companies"), MatQuotaUnits.Count, hint: L("platform.Quota.Companies.Hint"));

        // what MatBiz adds to the home screen of a shell: its icon with the entries of the menu "New", and widgets for administrators
        o.Launcher(AppId, "MatBiz", Logo, "/");
        foreach (var quick in facts.QuickActions)
        {
            o.QuickAction(AppId, L(quick.LabelKey), quick.Icon, url: quick.Href);
        }

        var overview = OverviewTiles.Where(k => tiles.Any(t => t.Key == k)).ToList();
        o.Widget(new MatWidget("overview", L("platform.Widget.Overview"), MatWidgetKinds.Tiles, "medium")
        {
            Items = overview.Count > 0 ? overview : ["version"],
            Icon = "dashboard",
            Url = "/",
            Audience = MatAudience.Admin,
        });
        foreach (var list in facts.Lists)
        {
            o.Widget(new MatWidget(list.Id, L(list.LabelKey), MatWidgetKinds.List, "medium")
            {
                Icon = list.Icon,
                Url = list.Url,
                Audience = MatAudience.Admin,
            });
        }
    }

    // ------------------------------------------------------------------------------------------------------------- values

    public async Task<IReadOnlyDictionary<string, MatStateValue>> GetStateAsync(MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        var values = new Dictionary<string, MatStateValue>(StringComparer.Ordinal) { ["version"] = new(AppInfo.Version) };
        foreach (var value in await catalog.StateAsync(ct))
        {
            var level = value.Level ?? (value.WarnAbove is { } limit && value.Value is IConvertible number
                ? Convert.ToDouble(number, CultureInfo.InvariantCulture) > limit ? "warn" : "ok"
                : null);
            values[value.Key] = new MatStateValue(value.Value, level, value.TextKey is { } text ? Text.In(call.Language, text) : null);
        }

        return values;
    }

    public async Task<IReadOnlyList<MatHealthCheck>> CheckHealthAsync(MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (!await BizDatabase.CanConnectAsync(host.ConnectionString, ct))
        {
            return [new MatHealthCheck("database", "down", Text.In(call.Language, "platform.Health.DatabaseDown"))];
        }

        using var actor = Act(call);
        var pending = await migrator.PendingAsync(ct);
        if (pending.Count > 0)
        {
            return
            [
                new MatHealthCheck("database", "ok"),
                new MatHealthCheck("migrations", "down", Text.In(call.Language, "platform.Health.MigrationMissing", string.Join(", ", pending))),
            ];
        }

        List<MatHealthCheck> checks = [new("database", "ok"), new("migrations", "ok")];
        checks.AddRange((await catalog.ProblemsAsync(ct)).Select(p => new MatHealthCheck(p.Name, "degraded", Text.In(call.Language, p.TextKey, p.Args))));
        return checks;
    }

    // ------------------------------------------------------------------------------------------------------------- settings

    public async Task<IReadOnlyDictionary<string, object?>> GetConfigurationAsync(MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        var rules = await policy.GetAsync(ct);
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [PublicUrl] = await settings.ResolveAsync(KernelSettingsId, KernelSettings.PublicUrl, ct) ?? string.Empty,
            [SessionDays] = rules.SessionDays,
            [RequireTotp] = rules.RequireTotp.ToString(),
        };
    }

    /// <summary>
    /// Saves where the admin pages read: the address in the kernel's setting of the installation (K-09, <c>/Settings/General</c>), the days and the second step
    /// in the rules of the sign-in (K-03, <c>/Settings/Security</c>). MatPlatform checked the values against the definition already; the services check again.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> ConfigureAsync(IReadOnlyDictionary<string, JsonElement> values, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        string? address = null;
        int? days = null;
        SecondStepPolicy? second = null;
        foreach (var (key, value) in values)
        {
            switch (key)
            {
                case PublicUrl when platform.AppPublicUrl is not null:
                    errors[key] = Text.In(call.Language, "platform.Error.Fixed");
                    break;
                case PublicUrl when value.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    address = value.ValueKind == JsonValueKind.Null ? string.Empty : value.GetString()!.Trim();
                    break;
                case SessionDays when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number):
                    days = number;
                    break;
                case RequireTotp when value.ValueKind == JsonValueKind.String && Enum.TryParse<SecondStepPolicy>(value.GetString(), out var parsed) && Enum.IsDefined(parsed):
                    second = parsed;
                    break;
                default:
                    errors[key] = Text.In(call.Language, "platform.Error.Wrong");
                    break;
            }
        }

        if (days is < SecurityPolicyDto.MinSessionDays or > SecurityPolicyDto.MaxSessionDays)
        {
            errors[SessionDays] = Text.In(call.Language, "account.Error.SessionDays", SecurityPolicyDto.MinSessionDays, SecurityPolicyDto.MaxSessionDays);
        }

        if (address is { Length: > 0 } && !(Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
        {
            errors[PublicUrl] = Text.In(call.Language, "platform.Error.Url");
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        if (address is not null)
        {
            var saved = await settings.SaveAsync(KernelSettingsId, SettingScope.Global, new SettingsInput(new Dictionary<string, string?> { [PublicUrl] = address }), ct);
            if (!saved.Saved)
            {
                return saved.Errors.ToDictionary(e => e.Key, e => Text.In(call.Language, e.Value.TextKey, [.. e.Value.Args]), StringComparer.Ordinal);
            }
        }

        if (days is not null || second is not null)
        {
            var rules = await policy.GetAsync(ct);
            await policy.SaveAsync(new SecurityPolicyInput(days ?? rules.SessionDays, second ?? rules.RequireTotp), ct);
        }

        logger.LogInformation("Settings changed through the platform API by {Caller}: {Keys}", call.Caller, string.Join(", ", values.Keys));
        return errors;
    }

    // ------------------------------------------------------------------------------------------------------------- actions

    public async Task<MatActionResult?> RunActionAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        switch (id)
        {
            case RunMaintenance:
            {
                var results = await maintenance.RunAsync(ct);
                logger.LogInformation("Clean-up through the platform API by {Caller}: {Results}", call.Caller, string.Join(", ", results.Select(r => $"{r.Kind} {r.Removed}")));
                var parts = results.Select(r => Text.In(call.Language, r.TextKey, r.Removed)).ToList();
                return new MatActionResult(true, parts.Count == 0
                    ? Text.In(call.Language, "platform.Action.Maintenance.Nothing")
                    : Text.In(call.Language, "platform.Action.Maintenance.Done", string.Join(", ", parts)));
            }

            case BackupNow:
            {
                var enabled = (await plans.ListAsync(ct)).Where(p => p.IsEnabled).ToList();
                if (enabled.Count == 0)
                {
                    return new MatActionResult(false, Text.In(call.Language, "platform.Action.BackupNow.NoPlan"));
                }

                var ok = 0;
                try
                {
                    foreach (var plan in enabled)
                    {
                        var run = await backups.RunNowAsync(plan.Id, ct);
                        ok += run.Status == BackupRunStatus.Ok ? 1 : 0;
                    }
                }
                catch (BizException ex)
                {
                    return new MatActionResult(false, Text.In(call.Language, ex.TextKey, [.. ex.Args]));
                }

                logger.LogInformation("Backup through the platform API by {Caller}: {Ok} of {Plans} plans", call.Caller, ok, enabled.Count);
                return new MatActionResult(ok == enabled.Count, Text.In(call.Language, "platform.Action.BackupNow.Done", ok, enabled.Count));
            }

            default:
                return null;
        }
    }

    // ------------------------------------------------------------------------------------------------------------- people

    /// <summary>
    /// What the person with the subject <paramref name="subject"/> of MatIdentity uses: the companies it created. MatBiz sets no limit of its own (null),
    /// MatIdentity's value is put over it by MatPlatform. Null for a subject no account is linked to.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, MatQuotaUsage>?> GetUsageAsync(string subject, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        if (await accounts.PersonOfSubjectAsync(subject, ct) is not { } person)
        {
            return null;
        }

        return new Dictionary<string, MatQuotaUsage>(StringComparer.Ordinal)
        {
            [CompaniesQuota] = new(await companies.CountCreatedByAsync(person, ct), null),
        };
    }

    /// <summary>The rows of a list widget (<c>todos</c> once K-17 adds it), at most eight; null for an unknown one.</summary>
    public async Task<IReadOnlyList<MatWidgetItem>?> GetWidgetAsync(string id, MatPlatformCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        using var actor = Act(call);
        var rows = await catalog.ListAsync(id, ct);
        return rows?.Select(r => new MatWidgetItem(Text.In(call.Language, r.TitleKey, r.Args))
        {
            Subtitle = r.SubtitleKey is { } subtitle ? Text.In(call.Language, subtitle) : null,
            Icon = r.Icon,
            Url = r.Url,
            Time = r.Time,
            Level = r.Level,
        }).ToList();
    }

    private const string KernelSettingsId = "kernel";

    /// <summary>The call acts as the system of the installation in the language of the caller, named after the caller (<c>api-key</c>, a client of MatIdentity).</summary>
    private IDisposable Act(MatPlatformCall call) => host.RunAs(BizActor.System(companyId: null) with
    {
        DisplayName = call.Caller,
        Language = call.Language,
        Channel = BizChannel.Key,
    });
}
