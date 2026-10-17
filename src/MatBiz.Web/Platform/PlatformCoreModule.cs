using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using MatBiz.Sdk.Ui;

namespace MatBiz.Web.Platform;

/// <summary>
/// The platform core described as a module: its events, its settings and the right of the global search. It is always on and cannot be removed;
/// its pages are the administration and the account pages of the host. Its database (<see cref="Data.PlatformDbContext"/>) is registered by the host.
/// </summary>
public sealed class PlatformCoreModule : MatBizModule
{
    public const string ModuleId = "platform";

    public override string Id => ModuleId;

    public override string Name => "Plattform";

    public override string Description => "Anmeldung, Mandanten, Rechte, Konfiguration, Audit, Ereignisse, Module und Plugins.";

    public override string Version => PlatformInfo.ApiVersionText;

    public override string Icon => "layers";

    public static class Events
    {
        public const string TenantCreated = "platform.tenant.created";
        public const string UserCreated = "platform.user.created";
        public const string ModuleSwitched = "platform.module.switched";
        public const string PluginChanged = "platform.plugin.changed";
    }

    public static class Permissions
    {
        public const string Search = PlatformPermissions.Search;
        public const string Share = PlatformPermissions.Share;
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Search, "Globale Suche benutzen", "Die Suche über alle Module (jedes Modul prüft dazu seine eigenen Rechte).", PlatformRole.User)
            .Permission(Permissions.Share, "Freigabelinks erstellen", "Einen Datensatz per Link ohne Konto zeigen (Rolle Anonym).", PlatformRole.User)
            .Event<TenantPayload>(Events.TenantCreated, 1, "Ein Mandant wurde angelegt.")
            .Event<UserPayload>(Events.UserCreated, 1, "Ein Benutzer wurde angelegt.")
            .Event<ModuleSwitchedPayload>(Events.ModuleSwitched, 1, "Ein Modul wurde für einen Mandanten ein- oder ausgeschaltet.")
            .Event<PluginPayload>(Events.PluginChanged, 1, "Ein Plugin wurde installiert, aktiviert, deaktiviert, aktualisiert oder entfernt.")
            .Setting(new SettingDefinition("welcomeText", "Begrüßung auf dem Dashboard", SettingType.Textarea)
            {
                Hint = "Ein kurzer Text für alle im Mandanten, z. B. wofür MatBiz hier genutzt wird. Leer: keine Begrüßung.",
                Max = 500,
                Group = "Dashboard",
            })
            .Setting(new SettingDefinition("showModuleTiles", "Kacheln der Module zeigen", SettingType.Bool)
            {
                Default = "true",
                Hint = "Zahlen der Module (z. B. Anzahl der Kunden) auf dem Dashboard.",
                Group = "Dashboard",
            });
    }

    /// <summary>The REST API of the platform itself: who am I, what is installed, which events exist (/api/v1/platform/...).</summary>
    public override void MapApi(IEndpointRouteBuilder api)
    {
        api.MapGet("/me", (IPlatformContext platform) => TypedResults.Ok(new MeResponse(
                platform.UserId, platform.UserName ?? string.Empty, platform.TenantId, platform.TenantName, platform.IsAdmin,
                platform is PlatformContext { IsApiKey: true })))
            .WithName("platform.me")
            .WithSummary("Wer ruft an: Person oder API-Schlüssel, Mandant, Administrator.");

        api.MapGet("/info", () => TypedResults.Ok(new InfoResponse("MatBiz", AppVersion.Current, PlatformInfo.ApiVersionText)))
            .WithName("platform.info")
            .WithSummary("Version der Anwendung und der Plattform-API.");

        api.MapGet("/modules", (ModuleRegistry registry, IPlatformContext platform) => TypedResults.Ok(registry.Modules
                .Where(m => registry.IsEnabled(m.Id, platform.TenantId))
                .Select(m => new ModuleResponse(m.Id, m.Module.Name, m.Module.Version, m.IsCore, m.PluginId))
                .ToList()))
            .WithName("platform.modules")
            .WithSummary("Die Module, die im Mandanten des Aufrufers eingeschaltet sind.");

        api.MapGet("/events", (ModuleRegistry registry) => TypedResults.Ok(registry.Events
                .Select(e => new EventTypeResponse(e.Type, e.Version, e.Description, e.ModuleId))
                .ToList()))
            .WithName("platform.events")
            .WithSummary("Der Katalog der Ereignisse (für Webhooks und Integrationen).");
    }

    public sealed record MeResponse(long? UserId, string Name, long? TenantId, string? TenantName, bool IsAdmin, bool IsApiKey);

    public sealed record InfoResponse(string Product, string Version, string ApiVersion);

    public sealed record ModuleResponse(string Id, string Name, string Version, bool IsCore, string? PluginId);

    public sealed record EventTypeResponse(string Type, int Version, string Description, string ModuleId);

    public sealed record TenantPayload(long TenantId, string Name, string Slug);

    public sealed record UserPayload(long UserId, string DisplayName, string Email, string Role);

    public sealed record ModuleSwitchedPayload(string ModuleId, bool Enabled);

    public sealed record PluginPayload(string PluginId, string Version, string State, string Change);
}
