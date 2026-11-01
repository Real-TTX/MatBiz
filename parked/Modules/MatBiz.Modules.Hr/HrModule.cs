using MatBiz.Modules.Hr.Api;
using MatBiz.Modules.Hr.Data;
using MatBiz.Modules.Hr.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Hr;

/// <summary>
/// Personal &amp; Zeiterfassung: employees with their contract figures, working time by clocking in and out (with breaks), absences (vacation with
/// approval, sick leave, other) and the balance of vacation days and of hours against the target. Everybody sees their own time and absences; the
/// people with the HR rights see and decide for all.
/// </summary>
public sealed class HrModule : MatBizModule
{
    public const string ModuleId = "hr";

    public override string Id => ModuleId;

    public override string Name => "Personal & Zeiterfassung";

    public override string Description => "Mitarbeiter, Arbeitszeit (Kommen/Gehen), Urlaub und Abwesenheiten.";

    public override string Version => "1.0.0";

    public override string Icon => "user";

    public static class Permissions
    {
        public const string Self = "hr.self";
        public const string Read = "hr.read";
        public const string Manage = "hr.manage";
        public const string Approve = "hr.approve";
    }

    public static class Records
    {
        public const string Employee = "hr.employee";
    }

    public static class Events
    {
        public const string AbsenceRequested = "hr.absence.requested";
        public const string AbsenceDecided = "hr.absence.decided";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Self, "Eigene Zeiten", "Kommen und Gehen stempeln, eigene Zeiten und Abwesenheiten sehen, Urlaub beantragen.", PlatformRole.User)
            .Permission(Permissions.Read, "Personal ansehen", "Alle Mitarbeiter, Zeiten und Abwesenheiten sehen.")
            .Permission(Permissions.Manage, "Personal verwalten", "Mitarbeiter anlegen und ändern, Zeiten korrigieren.")
            .Permission(Permissions.Approve, "Abwesenheiten genehmigen", "Urlaubsanträge genehmigen oder ablehnen.")

            .Event<AbsenceEventPayload>(Events.AbsenceRequested, 1, "Eine Abwesenheit wurde beantragt.")
            .Event<AbsenceEventPayload>(Events.AbsenceDecided, 1, "Über eine Abwesenheit wurde entschieden (genehmigt oder abgelehnt).")

            .Menu("Personal", 60,
                new MenuEntry("Meine Zeit", "/hr", "clock", Permissions.Self),
                new MenuEntry("Mitarbeiter", "/hr/Employees", "users", Permissions.Read),
                new MenuEntry("Abwesenheiten", "/hr/Absences", "calendar", Permissions.Read))

            .CustomFields(Records.Employee, "Mitarbeiter")
            .Database<HrDbContext>(HrDbContext.SchemaName)
            .DashboardTile<HrTile>();
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<HrService>();
        services.AddScoped<IMenuBadge, ApprovalBadge>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => HrApi.Map(api);
}
