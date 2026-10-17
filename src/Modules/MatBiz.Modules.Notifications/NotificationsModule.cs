using MatBiz.Modules.Notifications.Api;
using MatBiz.Modules.Notifications.Data;
using MatBiz.Modules.Notifications.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Notifications;

/// <summary>
/// Benachrichtigungen: listens to the events of all modules and tells people what concerns them, in the application (a list with a count in the
/// menu). Everybody chooses the kinds of event they want to hear about; a task given to somebody tells them without asking. Nobody is told about
/// what they did themselves, nor about a module they may not read.
/// </summary>
public sealed class NotificationsModule : MatBizModule
{
    public const string ModuleId = "notifications";

    public const string Href = "/notifications";

    public override string Id => ModuleId;

    public override string Name => "Benachrichtigungen";

    public override string Description => "Hinweise auf Ereignisse, die eine Person betreffen oder die sie abonniert hat.";

    public override string Version => "1.0.0";

    public override string Icon => "bell";

    public static class Permissions
    {
        public const string Read = "notifications.read";
    }

    public static class Settings
    {
        public const string KeepDays = "keepDays";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Benachrichtigungen erhalten", "Benachrichtigungen bekommen, lesen und abonnieren.", PlatformRole.User)

            .Setting(new SettingDefinition(Settings.KeepDays, "Gelesene Benachrichtigungen aufbewahren (Tage)", SettingType.Number)
            {
                Default = "30", Min = 1, Max = 365, Required = true, Group = "Aufbewahrung",
            })

            .Menu("Benachrichtigungen", 5,
                new MenuEntry("Benachrichtigungen", Href, "bell", Permissions.Read))

            .Database<NotificationsDbContext>(NotificationsDbContext.SchemaName)
            .DashboardTile<UnreadTile>()
            .On<NotificationDispatcher>("*");
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<NotificationService>();
        services.AddScoped<IMenuBadge, UnreadBadge>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => NotificationsApi.Map(api);
}
