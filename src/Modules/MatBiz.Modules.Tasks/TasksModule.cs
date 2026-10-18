using MatBiz.Modules.Tasks.Api;
using MatBiz.Modules.Tasks.Data;
using MatBiz.Modules.Tasks.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Tasks;

/// <summary>
/// Workflow &amp; Aufgaben: tasks with status, priority, due date and assignee, about a record of any module; and workflow rules that make tasks
/// from the events of all modules ("a new customer: call within 3 days"). The module knows other modules only by their events and the addresses of
/// their pages.
/// </summary>
public sealed class TasksModule : MatBizModule
{
    public const string ModuleId = "tasks";

    public override string Id => ModuleId;

    public override string Name => "Workflow & Aufgaben";

    public override string Description => "Aufgaben mit Fälligkeit und Zuständigkeit; Regeln erzeugen Aufgaben aus Ereignissen.";

    public override string Version => "1.0.0";

    public override string Icon => "check-square";

    public static class Permissions
    {
        public const string Read = "tasks.read";
        public const string Write = "tasks.write";
        public const string Delete = "tasks.delete";
        public const string Rules = "tasks.rules";
    }

    public static class Records
    {
        public const string Task = "tasks.task";
    }

    public static class Events
    {
        public const string TaskCreated = "tasks.task.created";
        public const string TaskUpdated = "tasks.task.updated";
        public const string TaskCompleted = "tasks.task.completed";
        public const string TaskDeleted = "tasks.task.deleted";
    }

    public static class Settings
    {
        public const string DefaultDueDays = "defaultDueDays";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Aufgaben ansehen", "Aufgaben und ihre Kommentare lesen.", PlatformRole.User)
            .Permission(Permissions.Write, "Aufgaben bearbeiten", "Aufgaben anlegen, zuweisen, erledigen und kommentieren.", PlatformRole.User)
            .Permission(Permissions.Delete, "Aufgaben löschen", "Aufgaben löschen.")
            .Permission(Permissions.Rules, "Workflow-Regeln", "Regeln anlegen, die aus Ereignissen Aufgaben machen.")

            .Event<TaskEventPayload>(Events.TaskCreated, 1, "Eine Aufgabe wurde angelegt (von Hand oder von einer Regel).")
            .Event<TaskEventPayload>(Events.TaskUpdated, 1, "Eine Aufgabe wurde geändert (auch Status oder Zuständigkeit).")
            .Event<TaskEventPayload>(Events.TaskCompleted, 1, "Eine Aufgabe wurde erledigt.")
            .Event<TaskEventPayload>(Events.TaskDeleted, 1, "Eine Aufgabe wurde gelöscht.")

            .Setting(new SettingDefinition(Settings.DefaultDueDays, "Fällig nach (Tage) für neue Aufgaben", SettingType.Number)
            {
                Default = "3", Min = 0, Max = 365, Group = "Vorschläge", Hint = "Leer: neue Aufgaben haben keine Fälligkeit.",
            })

            .Menu("Workflow", 15,
                new MenuEntry("Aufgaben", "/tasks", "check-square", Permissions.Read),
                new MenuEntry("Regeln", "/tasks/Rules", "zap", Permissions.Rules))

            .RecordPage("tasks.task", "Aufgabe", "check-square", "/tasks/Details?id={id}")
            .CustomFields(Records.Task, "Aufgabe")
            .Database<TasksDbContext>(TasksDbContext.SchemaName)
            .DashboardTile<TaskTile>()
            .Search<TaskSearch>()
            .On<WorkflowRunner>("*");
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<TaskService>();
        services.AddScoped<IExportSource, TaskExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => TasksApi.Map(api);
}
