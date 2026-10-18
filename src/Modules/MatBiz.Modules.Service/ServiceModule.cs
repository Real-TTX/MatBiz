using MatBiz.Modules.Service.Api;
using MatBiz.Modules.Service.Data;
using MatBiz.Modules.Service.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Service;

/// <summary>
/// Service &amp; Wartung: the machines and installations at customers (equipment) with a maintenance interval, the list of maintenances due, and
/// service tickets (repair, maintenance, installation) with priority, technician, date, hours and material. Completing a maintenance moves the
/// next date of the equipment on; a completed ticket is published with its positions (for invoicing).
/// </summary>
public sealed class ServiceModule : MatBizModule
{
    public const string ModuleId = "service";

    public override string Id => ModuleId;

    public override string Name => "Service & Wartung";

    public override string Description => "Anlagen beim Kunden mit Wartungsintervall, Serviceaufträge mit Stunden und Material.";

    public override string Version => "1.0.0";

    public override string Icon => "wrench";

    public static class Permissions
    {
        public const string Read = "service.read";
        public const string Write = "service.write";
        public const string Equipment = "service.equipment";
    }

    public static class Records
    {
        public const string Ticket = "service.ticket";
        public const string Equipment = "service.equipment";
    }

    public static class Events
    {
        public const string TicketCreated = "service.ticket.created";
        public const string TicketCompleted = "service.ticket.completed";
    }

    public static class Settings
    {
        public const string HourlyRate = "hourlyRate";
        public const string DueDays = "dueDays";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Service ansehen", "Serviceaufträge und Anlagen sehen.", PlatformRole.User)
            .Permission(Permissions.Write, "Serviceaufträge bearbeiten", "Aufträge anlegen, einplanen, Stunden und Material buchen, abschließen.", PlatformRole.User)
            .Permission(Permissions.Equipment, "Anlagen verwalten", "Anlagen und Wartungsintervalle anlegen und ändern.")

            .Event<TicketEventPayload>(Events.TicketCreated, 1, "Ein Serviceauftrag wurde angelegt.")
            .Event<TicketEventPayload>(Events.TicketCompleted, 1, "Ein Serviceauftrag wurde erledigt (mit Stunden, Material und Betrag).")

            .Setting(new SettingDefinition(Settings.HourlyRate, "Stundensatz Service", SettingType.Number)
                { Default = "0", Min = 0, Hint = "Vorschlag für den Preis einer Arbeitsstunde auf Serviceaufträgen." })
            .Setting(new SettingDefinition(Settings.DueDays, "Wartung fällig ab (Tage vorher)", SettingType.Number)
                { Default = "30", Min = 0, Max = 365, Hint = "So viele Tage vor dem Termin erscheint eine Wartung als fällig." })

            .Menu("Service", 65,
                new MenuEntry("Serviceaufträge", "/service", "wrench", Permissions.Read),
                new MenuEntry("Anlagen & Wartung", "/service/Equipment", "box", Permissions.Read))

            .RecordPage("service.ticket", "Serviceauftrag", "wrench", "/service/Details?id={id}")
            .RecordPage("service.equipment", "Anlage", "box", "/service/Equipment?id={id}")
            .CustomFields(Records.Ticket, "Serviceauftrag")
            .CustomFields(Records.Equipment, "Anlage")
            .Database<ServiceDbContext>(ServiceDbContext.SchemaName)
            .DashboardTile<ServiceTile>()
            .Search<ServiceSearch>();
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<ServiceService>();
        services.AddScoped<IMenuBadge, NewTicketBadge>();
        services.AddScoped<IExportSource, TicketExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ServiceApi.Map(api);
}
