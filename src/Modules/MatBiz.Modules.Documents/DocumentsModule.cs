using MatBiz.Modules.Documents.Api;
using MatBiz.Modules.Documents.Data;
using MatBiz.Modules.Documents.Services;
using MatBiz.Sdk.Contracts;
using MatBiz.Sdk.Modules;
using MatBiz.Sdk.Security;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Modules.Documents;

/// <summary>
/// Dokumente: files with versions (each upload of a new file is a version with its SHA-256), kinds and tags. The files lie in the data folder of the
/// module and are part of a backup with files; only the kinds of file of the settings are accepted, and a download is always an attachment.
/// </summary>
public sealed class DocumentsModule : MatBizModule
{
    public const string ModuleId = "documents";

    public override string Id => ModuleId;

    public override string Name => "Dokumente";

    public override string Description => "Dateien mit Versionen, Arten und Schlagwörtern.";

    public override string Version => "1.0.0";

    public override string Icon => "file-text";

    public static class Permissions
    {
        public const string Read = "documents.read";
        public const string Write = "documents.write";
        public const string Delete = "documents.delete";
    }

    public static class Records
    {
        public const string Document = "documents.document";
    }

    public static class Events
    {
        public const string DocumentCreated = "documents.document.created";
        public const string DocumentUpdated = "documents.document.updated";
        public const string DocumentDeleted = "documents.document.deleted";
        public const string VersionAdded = "documents.version.added";
    }

    public static class Settings
    {
        public const string MaxSizeMb = "maxSizeMb";
        public const string Extensions = "extensions";
    }

    public override void Describe(ModuleBuilder module)
    {
        module
            .Permission(Permissions.Read, "Dokumente ansehen", "Dokumente finden und herunterladen.", PlatformRole.User)
            .Permission(Permissions.Write, "Dokumente hochladen", "Dokumente hochladen, beschreiben und neue Versionen ablegen.", PlatformRole.User)
            .Permission(Permissions.Delete, "Dokumente löschen", "Dokumente mit allen Versionen löschen.")

            .Event<DocumentEventPayload>(Events.DocumentCreated, 1, "Ein Dokument wurde hochgeladen.")
            .Event<DocumentEventPayload>(Events.DocumentUpdated, 1, "Titel, Art oder Beschreibung eines Dokuments wurden geändert.")
            .Event<DocumentEventPayload>(Events.DocumentDeleted, 1, "Ein Dokument wurde gelöscht.")
            .Event<DocumentEventPayload>(Events.VersionAdded, 1, "Eine neue Version eines Dokuments wurde hochgeladen.")

            .Setting(new SettingDefinition(Settings.MaxSizeMb, "Höchstgröße einer Datei (MB)", SettingType.Number)
            {
                Default = "20", Min = 1, Max = 95, Required = true, Group = "Hochladen",
            })
            .Setting(new SettingDefinition(Settings.Extensions, "Erlaubte Dateiendungen", SettingType.Text)
            {
                Default = DocumentService.DefaultExtensions, Max = 500, Required = true, Group = "Hochladen",
                Hint = "Mit Komma getrennt. HTML, SVG und Programme sind nie erlaubt.",
            })

            .Menu("Dokumente", 40,
                new MenuEntry("Dokumente", "/documents", "file-text", Permissions.Read))

            .RecordPage("documents.document", "Dokument", "file-text", "/documents/Details?id={id}")
            .CustomFields(Records.Document, "Dokument")
            .Database<DocumentsDbContext>(DocumentsDbContext.SchemaName)
            .DashboardTile<DocumentTile>()
            .Search<DocumentSearch>();
    }

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddSingleton(sp => new DocumentStore(Path.Combine(context.DataDirectory, "files"), sp.GetRequiredService<TimeProvider>()));
        services.AddScoped<DocumentService>();
    }

    public override void MapApi(IEndpointRouteBuilder api) => DocumentsApi.Map(api);
}
