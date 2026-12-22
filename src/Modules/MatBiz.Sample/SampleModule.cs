using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Settings;
using MatBiz.Contracts.Documents;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Demo;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Editing;
using MatBiz.Kernel.Fields;
using MatBiz.Kernel.Home;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Lists;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Records;
using MatBiz.Kernel.Todos;
using MatBiz.Kernel.Transfer;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Sample;

/// <summary>
/// The sample module (id <c>sample</c>): what every module's manifest looks like. Only in development and tests (<c>Modules:Sample</c>); a
/// core module, so it is on in a company until somebody switches it off.
/// </summary>
[DevelopmentModule]
public sealed class SampleModule : BizModule
{
    /// <summary>The right to read the notes (every default role).</summary>
    public const string NotesRead = "sample.notes.read";

    /// <summary>The right to write notes.</summary>
    public const string NotesWrite = "sample.notes.write";

    /// <summary>The right to export the notes as a CSV file (K-21).</summary>
    public const string NotesExport = "sample.notes.export";

    /// <summary>The feature the client sees while the module is on.</summary>
    public const string NotesFeature = "sample.notes";

    /// <summary>A switch of the company: send a note on by e-mail.</summary>
    public const string Forward = "sample.forward";

    /// <summary>The address notes go to; shown and required only while <see cref="Forward"/> is on.</summary>
    public const string ForwardTo = "sample.forwardTo";

    /// <summary>How the list shows notes: <c>cards</c> or <c>table</c>.</summary>
    public const string Layout = "sample.layout";

    /// <summary>A key of another service: a secret.</summary>
    public const string ApiKey = "sample.apiKey";

    /// <summary>The most notes a company keeps: one limit for the installation.</summary>
    public const string MaxNotes = "sample.maxNotes";

    /// <summary>The kind of record of a note: it carries custom fields (K-10).</summary>
    public const string NoteType = "sample.note";

    /// <summary>The document type of the sample (V-05): the id of a document type is its own name, beside the kind of record of a note.</summary>
    public const string DocumentNote = "sample.note";

    public override string Id => ModuleIds.Sample;

    public override string Icon => "file-text";

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Operations;

    public override int Order => 900;

    public override void Describe(ModuleBuilder module) => module
        .Database<SampleDbContext>()
        .Right(NotesRead, "sample.Right.NotesRead", RightLevel.Viewer)
        .Right(NotesWrite, "sample.Right.NotesWrite", RightLevel.Staff)
        .Right(NotesExport, "sample.Right.NotesExport", RightLevel.Staff)
        .Menu(new MenuEntry("sample.Menu.Notes", "/sample", "file-text", NotesRead, Order: 10))
        .Create("sample.New", "/sample/Edit", "file-new", NotesWrite, order: 900)
        .Feature(NotesFeature)
        .Setting(new SettingDefinition(Forward, "sample.Setting.Forward", SettingType.Bool) { Default = "false", Group = "sample.Setting.Group.Mail" })
        .Setting(new SettingDefinition(ForwardTo, "sample.Setting.ForwardTo", SettingType.Email) { Required = true, ShowIf = Forward, Max = 200, Group = "sample.Setting.Group.Mail" })
        .Setting(new SettingDefinition(Layout, "sample.Setting.Layout", SettingType.Select)
        {
            Default = "cards",
            Options = [new SettingOption("cards", "sample.Setting.Layout.Cards"), new SettingOption("table", "sample.Setting.Layout.Table")],
        })
        .Setting(new SettingDefinition(ApiKey, "sample.Setting.ApiKey", SettingType.Secret) { HintKey = "sample.Setting.ApiKey.Hint", Group = "sample.Setting.Group.Service" })
        .Setting(new SettingDefinition(MaxNotes, "sample.Setting.MaxNotes", SettingType.Number) { Default = "100", Min = 1, Max = 10000, Scope = SettingScope.Global })
        .Event<SampleService.NoteEvent>(SampleService.SavedEvent, 1, "sample.Event.Saved")
        .Event<SampleService.NoteEvent>(SampleService.DeletedEvent, 1, "sample.Event.Deleted")
        .CustomFields(NoteType, "sample.Fields.Note")
        .RecordType(NoteType, "sample.Record.Note", "file-text", "/sample/Edit?id={id}", NotesRead)
        .RecordSource<NoteSource>()
        .ImportTarget<NoteImport>()
        .ExportSource<NoteExport>()
        .Tile<SampleNotesTile>()
        .Tile<SampleLatestTile>()
        .Lookup("sample.mood", "sample.Lookup.Mood", new LookupSeed("good", "sample.Mood.Good"), new LookupSeed("calm", "sample.Mood.Calm"), new LookupSeed("busy", "sample.Mood.Busy"))
        .DocumentType(NoteDocument);

    /// <summary>
    /// The document type of the sample (V-05): a note to a customer with lines and totals, numbered when it is issued, that shows the building
    /// blocks of the document pages (<c>/sample/Notes</c>, <c>/sample/Notes/Edit</c>, <c>/sample/Notes/Details</c>).
    /// </summary>
    public static DocumentTypeDefinition NoteDocument { get; } = new()
    {
        Id = DocumentNote,
        ApiSegment = "doc-notes",
        SupportsEInvoice = true,
        NameKey = "sample.Doc.Note",
        TitleKey = "sample.Doc.NoteTitle",
        ContactRole = "customer",
        NumberRange = DocumentNote,
        DefaultPattern = "BN-{YYYY}-{NNNN}",
        States =
        [
            new("draft", DocumentPhase.Draft, "sample.Doc.State.Draft"),
            new("open", DocumentPhase.Issued, "sample.Doc.State.Open", DocumentTone.Info),
            new("done", DocumentPhase.Issued, "sample.Doc.State.Done", DocumentTone.Success),
            new("withdrawn", DocumentPhase.Cancelled, "sample.Doc.State.Withdrawn", DocumentTone.Danger),
            new("cancelled", DocumentPhase.Cancelled, "sample.Doc.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new("issue", "draft", "open", DocumentEffect.Issue, LabelKey: "sample.Doc.Action.Issue"),
            new("finish", "open", "done", LabelKey: "sample.Doc.Action.Finish"),
            new("withdraw", "open", "withdrawn", DocumentEffect.Cancel, RequiresReason: true, LabelKey: "sample.Doc.Action.Withdraw"),
        ],
        CancelledState = "cancelled",
        Fields = [new DocumentFieldDefinition("project", DocumentFieldType.Text, false, "sample.Doc.Field.Project")],
        ReadPermission = NotesRead,
        WritePermission = NotesWrite,
        IssuePermission = NotesWrite,
        DeletePermission = NotesWrite,
        PagePath = "/sample/Notes",
    };

    public override void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.AddDocumentList(DocumentNote, "/sample/Notes");
        services.AddScoped(sp => new SampleService(sp.GetRequiredService<IBizHost>(), sp.GetRequiredService<SampleDbContext>()));
        services.AddDemoData<SampleDemo>();
        services.AddList(SampleService.ListId, "/sample", (sp, ct) => sp.GetRequiredService<SampleService>().ListDefinitionAsync(ct));
        services.AddTodoSource<SampleTodos>();
        services.AddScoped(sp => new SampleNotesTile(sp.GetRequiredService<SampleDbContext>()));
        services.AddScoped(sp => new SampleLatestTile(sp.GetRequiredService<SampleDbContext>()));
    }
}
