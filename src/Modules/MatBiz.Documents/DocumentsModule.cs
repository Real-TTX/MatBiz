using MatBiz.Contracts.Filing;
using MatBiz.Contracts.Modules;
using MatBiz.Documents.Business;
using MatBiz.Documents.Data;
using MatBiz.Kernel.Client;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Files;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Documents;

/// <summary>
/// The core module "Dokumente" (id <c>documents</c>, V-13): a place for files that belong to no single record (contracts, policies,
/// certificates, letters) with title, kind, tags, custom fields and versions. The files lie in the kernel's file store (K-15). Whoever files
/// in MatPaper instead can switch it off; its data stay. No module requires it.
/// </summary>
public sealed class DocumentsModule : BizModule
{
    /// <summary>The right to find, read and download documents (every default role).</summary>
    public const string Read = "documents.read";

    /// <summary>The right to upload documents, describe them and add versions.</summary>
    public const string Write = "documents.write";

    /// <summary>The right to delete a document with all its versions.</summary>
    public const string Delete = "documents.delete";

    /// <summary>The feature the client sees while the module is on (a feature carries the prefix of its module, so not the bare id).</summary>
    public const string Feature = "documents.filing";

    /// <summary>The kind of record of a document: it carries custom fields, the search finds it, its page is <c>/documents/Details</c>.</summary>
    public const string DocumentType = "documents.document";

    /// <summary>The value list of the kinds of a document.</summary>
    public const string KindList = "documents.kind";

    /// <summary>A document was uploaded.</summary>
    public const string CreatedEvent = "documents.document.created";

    /// <summary>Title, kind, description, tags or custom fields of a document changed.</summary>
    public const string ChangedEvent = "documents.document.changed";

    /// <summary>A document was deleted with all its versions.</summary>
    public const string DeletedEvent = "documents.document.deleted";

    /// <summary>A new version of a document was uploaded.</summary>
    public const string VersionAddedEvent = "documents.version.added";

    public override string Id => ModuleIds.Documents;

    public override string Icon => "file-text";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 100;

    public override void Describe(ModuleBuilder module) => module
        .Database<DocumentsDbContext>()
        .Right(Read, "documents.Right.Read", RightLevel.Viewer)
        .Right(Write, "documents.Right.Write", RightLevel.Staff)
        .Right(Delete, "documents.Right.Delete", RightLevel.Manager)
        .Menu(new MenuEntry("documents.Menu.Documents", "/documents", "file-text", Read, Order: 10))
        .Create("documents.New", "/documents/Upload", "upload", Write, order: 100)
        .Feature(Feature)
        .Event<FiledDocumentEvent>(CreatedEvent, 1, "documents.Event.Created")
        .Event<FiledDocumentEvent>(ChangedEvent, 1, "documents.Event.Changed")
        .Event<FiledDocumentEvent>(DeletedEvent, 1, "documents.Event.Deleted")
        .Event<FiledDocumentEvent>(VersionAddedEvent, 1, "documents.Event.VersionAdded")
        .CustomFields(DocumentType, "documents.Fields.Document")
        .RecordType(DocumentType, "documents.Record.Document", "file-text", "/documents/Details?id={id}", Read)
        .RecordSource<DocumentSource>()
        .Tile<DocumentsTile>()
        .Lookup(
            KindList,
            "documents.Lookup.Kind",
            new LookupSeed("contract", "documents.Kind.Contract"),
            new LookupSeed("offer", "documents.Kind.Offer"),
            new LookupSeed("invoice", "documents.Kind.Invoice"),
            new LookupSeed("certificate", "documents.Kind.Certificate"),
            new LookupSeed("correspondence", "documents.Kind.Correspondence"),
            new LookupSeed("image", "documents.Kind.Image"),
            new LookupSeed("other", "documents.Kind.Other"));

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddScoped(sp => new DocumentService(
            sp.GetRequiredService<IBizHost>(),
            sp.GetRequiredService<DocumentsDbContext>(),
            sp.GetRequiredService<IFiles>(),
            sp.GetRequiredService<ICustomFields>(),
            sp.GetRequiredService<ILookups>()));
        services.AddList(DocumentService.ListId, "/documents", (sp, ct) => sp.GetRequiredService<DocumentService>().ListDefinitionAsync(ct));
        services.AddChangeRecords<DocumentChangeRecords>();
        services.AddScoped(sp => new DocumentsTile(sp.GetRequiredService<DocumentsDbContext>()));
        services.AddDemoData<DocumentsDemo>();
    }
}
