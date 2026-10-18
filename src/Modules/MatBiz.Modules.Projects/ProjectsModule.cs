using MatBiz.Modules.Projects.Api;
using MatBiz.Modules.Projects.Data;
using MatBiz.Modules.Projects.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Projects;

/// <summary>
/// Projektmanagement: projects for customers with a budget of hours and money, milestones, and the hours people book on them (billable or not).
/// The progress compares the hours booked with the budget. The customer is a name (and, from the API, the id of the CRM record for a link).
/// </summary>
public sealed class ProjectsModule : MatBizModule
{
    public const string ModuleId = "projects";

    public override string Id => ModuleId;

    public override string Name => "Projekte";

    public override string Description => "Projekte mit Budget, Meilensteinen und Projektzeiten.";

    public override string Version => "1.0.0";

    public override string Icon => "briefcase";

    public static class Permissions
    {
        public const string Read = "projects.read";
        public const string Write = "projects.write";
        public const string Book = "projects.book";
        public const string Export = "projects.export";
    }

    public static class Records
    {
        public const string Project = "projects.project";
    }

    public static class Events
    {
        public const string ProjectCreated = "projects.project.created";
        public const string ProjectUpdated = "projects.project.updated";
        public const string ProjectCompleted = "projects.project.completed";
        public const string TimeBooked = "projects.time.booked";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Projekte ansehen", "Projekte, Meilensteine und Zeiten sehen.", PlatformRole.User)
            .Permission(Permissions.Write, "Projekte bearbeiten", "Projekte und Meilensteine anlegen und ändern.", PlatformRole.User)
            .Permission(Permissions.Book, "Zeiten buchen", "Eigene Stunden auf Projekte buchen.", PlatformRole.User)
            .Permission(Permissions.Export, "Projektzeiten exportieren", "Die Zeiten als CSV herunterladen.", PlatformRole.User)

            .Event<ProjectEventPayload>(Events.ProjectCreated, 1, "Ein Projekt wurde angelegt.")
            .Event<ProjectEventPayload>(Events.ProjectUpdated, 1, "Ein Projekt wurde geändert.")
            .Event<ProjectEventPayload>(Events.ProjectCompleted, 1, "Ein Projekt wurde abgeschlossen.")
            .Event<TimeEventPayload>(Events.TimeBooked, 1, "Stunden wurden auf ein Projekt gebucht.")

            .Menu("Projekte", 25,
                new MenuEntry("Projekte", "/projects", "briefcase", Permissions.Read),
                new MenuEntry("Meine Zeiten", "/projects/Times", "clock", Permissions.Book))

            .RecordPage("projects.project", "Projekt", "briefcase", "/projects/Details?id={id}")
            .CustomFields(Records.Project, "Projekt")
            .Database<ProjectsDbContext>(ProjectsDbContext.SchemaName)
            .DashboardTile<ProjectTile>()
            .Search<ProjectSearch>();
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped<ProjectService>();
        services.AddScoped<IExportSource, TimeExport>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => ProjectsApi.Map(api);
}
