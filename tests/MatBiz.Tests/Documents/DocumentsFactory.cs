using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using MatBiz.Contracts;
using MatBiz.Contracts.Documents;
using MatBiz.Contracts.Extensions;
using MatBiz.Contracts.Modules;
using MatBiz.Domain.Documents;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Documents;
using MatBiz.Kernel.Documents.Output;
using MatBiz.Kernel.Extensions;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Tests.Support;
using MatBiz.Web.Api.Kernel;
using MatBiz.Web.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Documents;

/// <summary>
/// The app of the tests of the document core (V-04): the test module <c>test</c> with the document type <c>test.note</c> (numbered at the
/// issue, with a counter, a field of the head and of the lines), <c>test.order</c> (numbered when made, from notes), <c>test.slip</c> (from
/// orders) and <c>test.bill</c> (from notes, orders and slips), a handler of notes, a step of every issue and an extension of lines (<c>test.check</c>), all steered by
/// <see cref="DocumentProbe"/>; and the API of notes, orders and bills under <c>/api/apps/v1/test/…</c>.
/// </summary>
public sealed class DocumentsFactory : BizFactory
{
    public DocumentsFactory()
        : base(services =>
        {
            services.AddSingleton<DocumentProbe>();
            services.AddSingleton<PauseInterceptor>();
            services.ConfigureDbContext<KernelDbContext>((sp, options) => options.AddInterceptors(sp.GetRequiredService<PauseInterceptor>()));
            services.AddBizModule(new TestDocumentsModule());
            services.AddSingleton<IModuleApi, TestDocumentsApi>();
        })
    {
    }

    /// <summary>What the test module saw and is told.</summary>
    public DocumentProbe Probe => Services.GetRequiredService<DocumentProbe>();

    /// <summary>A company of its own (own choice, every core module and the test module on).</summary>
    public async Task<long> CompanyAsync(string name = "Belege") => (await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6])).Id;

    /// <summary>Runs <paramref name="action"/> with the documents as the administrator of <paramref name="company"/>.</summary>
    public Task<T> DocsAsync<T>(long company, Func<IDocuments, Task<T>> action) =>
        AsAsync(TestActors.Admin(company), sp => action(sp.GetRequiredService<IDocuments>()));

    /// <summary>A draft of <paramref name="type"/> with one line per quantity and price, to a business in Hamburg.</summary>
    public Task<DocumentDto> DraftAsync(long company, string type = TestDocumentsModule.Note, params (decimal Quantity, decimal Price)[] lines) =>
        DocsAsync(company, d => d.CreateAsync(type, Input(lines)));

    /// <summary>Issues <paramref name="document"/> (action <c>issue</c>).</summary>
    public Task<DocumentDto> IssueAsync(long company, DocumentDto document) =>
        DocsAsync(company, d => d.TransitionAsync(document.Id, "issue", document.Revision));

    /// <summary>An input to a business in Hamburg with one line per quantity and price at 19 %.</summary>
    public static DocumentInput Input(params (decimal Quantity, decimal Price)[] lines) => new()
    {
        Contact = new DocumentPartyDto { Name = "Hafenkneipe", Country = "DE", IsBusiness = true },
        BillingAddress = new DocumentAddressDto { Name = "Hafenkneipe", Street = "Kai 1", PostalCode = "20457", City = "Hamburg", Country = "DE" },
        Lines = [.. lines.Select((l, i) => new DocumentLineInput { Name = "Position " + (i + 1), Quantity = l.Quantity, UnitPrice = l.Price, Unit = "Stk" })],
    };

    /// <summary>Saves <paramref name="draft"/> as it is, but with quantities typed in by hand.</summary>
    public static DocumentInput ByHand(DocumentDto draft, Func<DocumentLineDto, decimal> quantity)
    {
        ArgumentNullException.ThrowIfNull(draft);
        return Input() with
        {
            DiscountPercent = draft.DiscountPercent,
            DiscountAmount = draft.DiscountAmount,
            Lines =
            [
                .. draft.Lines.Select(l => new DocumentLineInput
                {
                    Id = l.Id,
                    Name = l.Name,
                    Quantity = quantity(l),
                    Unit = l.Unit,
                    UnitPrice = l.UnitPrice,
                    DiscountPercent = l.DiscountPercent,
                    RateClass = l.RateClass,
                }),
            ],
        };
    }

    /// <summary>The types of the events in the outbox of the kernel for <paramref name="company"/>.</summary>
    public Task<List<string>> OutboxAsync(long company) =>
        AsAsync(TestActors.Admin(company), sp => sp.GetRequiredService<KernelDbContext>().OutboxMessage.AsNoTracking()
            .Where(m => m.CompanyId == company).OrderBy(m => m.Id).Select(m => m.Type + " " + m.Payload).ToListAsync());

    /// <summary>Switches the test module in <paramref name="company"/> off, runs <paramref name="action"/>, and on again.</summary>
    public async Task WhileOffAsync(long company, Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var admin = TestActors.Admin(company);
        await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(TestDocumentsModule.ModuleKey));
        try
        {
            await action();
        }
        finally
        {
            await AsAsync(admin, sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(TestDocumentsModule.ModuleKey, false));
        }
    }
}

/// <summary>The test classes that share one <see cref="DocumentsFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class DocumentsCollection : ICollectionFixture<DocumentsFactory>
{
    public const string Name = "documents";
}

/// <summary>What the test module is told and saw.</summary>
public sealed class DocumentProbe
{
    /// <summary>The steps of the issue throw for these companies.</summary>
    public ConcurrentDictionary<long, bool> FailingIssue { get; } = new();

    /// <summary>The print model of notes cannot be made for these companies (V-07: drawing fails).</summary>
    public ConcurrentDictionary<long, bool> FailingPrint { get; } = new();

    /// <summary>The steps of the issue wait this long (to issue two documents at the same moment).</summary>
    public TimeSpan IssueDelay { get; set; }

    /// <summary>The documents whose issue has reached its steps: from then on it waits <see cref="IssueDelay"/> and is not saved yet.</summary>
    public ConcurrentQueue<Guid> Issuing { get; } = new();

    /// <summary>Stops a request between two reads of the database (null: none).</summary>
    public ReadPause? Pause { get; set; }

    /// <summary>In these companies a note is not withdrawn once something made from it is issued; its handler then waits <see cref="IssueDelay"/> too.</summary>
    public ConcurrentDictionary<long, bool> KeepingSources { get; } = new();

    /// <summary>The transitions the handler of notes heard: document, action, state.</summary>
    public ConcurrentQueue<(Guid Document, string Action, string To)> Heard { get; } = new();
}

/// <summary>Stops the first read of the kernel whose command contains <paramref name="text"/> before it runs, until <see cref="GoOn"/>.</summary>
public sealed class ReadPause(string text)
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _goOn = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done when the read is there and waits.</summary>
    public Task Reached => _reached.Task;

    /// <summary>Lets it run.</summary>
    public void GoOn() => _goOn.TrySetResult();

    internal Task MeetAsync(string command) => command.Contains(text, StringComparison.Ordinal) && _reached.TrySetResult() ? _goOn.Task : Task.CompletedTask;
}

/// <summary>Hands the reads of the kernel to <see cref="DocumentProbe.Pause"/>.</summary>
public sealed class PauseInterceptor(DocumentProbe probe) : DbCommandInterceptor
{
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (probe.Pause is { } pause)
        {
            await pause.MeetAsync(command.CommandText);
        }

        return result;
    }
}

/// <summary>The test module <c>test</c>: four document types, a handler, a step of the issue, an extension of lines, an event.</summary>
public sealed class TestDocumentsModule : BizModule
{
    public const string ModuleKey = "test";

    public const string Note = "test.note";

    public const string OrderId = "test.order";

    public const string Slip = "test.slip";

    public const string Bill = "test.bill";

    public const string Read = "test.notes.read";

    public const string Write = "test.notes.write";

    public const string Issue = "test.notes.issue";

    public const string Delete = "test.notes.delete";

    /// <summary>Bills are read with a right of their own: who reads notes and orders does not read them.</summary>
    public const string ReadBills = "test.bills.read";

    public const string IssuedEvent = "test.note.issued";

    public override string Id => ModuleKey;

    public override ModuleTier Tier => ModuleTier.Core;

    public override ModuleArea Area => ModuleArea.Sales;

    public override int Order => 15;

    public static DocumentTypeDefinition NoteType { get; } = new()
    {
        Id = Note,
        ApiSegment = "notes",
        NameKey = "test.Note",
        TitleKey = "test.NoteTitle",
        NumberRange = Note,
        DefaultPattern = "TN-{NNNN}",
        States =
        [
            new("draft", DocumentPhase.Draft, "test.State.Draft"),
            new("open", DocumentPhase.Issued, "test.State.Open", DocumentTone.Info),
            new("done", DocumentPhase.Issued, "test.State.Done", DocumentTone.Success),
            new("void", DocumentPhase.Cancelled, "test.State.Void", DocumentTone.Danger),
            new("cancelled", DocumentPhase.Cancelled, "test.State.Cancelled", DocumentTone.Danger),
        ],
        Transitions =
        [
            new("issue", "draft", "open", DocumentEffect.Issue),
            new("finish", "open", "done"),
            new("withdraw", "open", "void", DocumentEffect.Cancel, RequiresReason: true),
        ],
        CancelledState = "cancelled",
        Fields = [new DocumentFieldDefinition("project", Contracts.Documents.DocumentFieldType.Text, false, "test.Project")],
        LineFields = [new DocumentFieldDefinition("color", Contracts.Documents.DocumentFieldType.Text, false, "test.Color")],
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Delete,
    };

    public static DocumentTypeDefinition OrderType { get; } = new()
    {
        Id = OrderId,
        ApiSegment = "orders",
        NameKey = "test.Order",
        TitleKey = "test.Order",
        NumberRange = OrderId,
        DefaultPattern = "TO-{NNNN}",
        NumberAt = NumberAt.Created,
        States = [new("draft", DocumentPhase.Draft, "test.State.Draft"), new("confirmed", DocumentPhase.Issued, "test.State.Open")],
        Transitions = [new("issue", "draft", "confirmed", DocumentEffect.Issue)],
        Predecessors = [Note],
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Delete,
    };

    public static DocumentTypeDefinition SlipType { get; } = new()
    {
        Id = Slip,
        ApiSegment = "slips",
        NameKey = "test.Slip",
        TitleKey = "test.Slip",
        NumberRange = Slip,
        DefaultPattern = "TS-{NNNN}",
        States = [new("draft", DocumentPhase.Draft, "test.State.Draft"), new("open", DocumentPhase.Issued, "test.State.Open")],
        Transitions = [new("issue", "draft", "open", DocumentEffect.Issue)],
        Predecessors = [OrderId],
        ReadPermission = Read,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Delete,
    };

    public static DocumentTypeDefinition BillType { get; } = new()
    {
        Id = Bill,
        ApiSegment = "bills",
        NameKey = "test.Bill",
        TitleKey = "test.Bill",
        NumberRange = Bill,
        DefaultPattern = "TB-{NNNN}",
        SupportsEInvoice = true,
        States = [new("draft", DocumentPhase.Draft, "test.State.Draft"), new("open", DocumentPhase.Issued, "test.State.Open")],
        Transitions = [new("issue", "draft", "open", DocumentEffect.Issue)],
        Predecessors = [Note, OrderId, Slip],
        ReadPermission = ReadBills,
        WritePermission = Write,
        IssuePermission = Issue,
        DeletePermission = Delete,
    };

    public override void Describe(ModuleBuilder module) => module
        .Right(Read, "test.Right.Read", RightLevel.Viewer)
        .Right(ReadBills, "test.Right.ReadBills", RightLevel.Manager)
        .Right(Write, "test.Right.Write", RightLevel.Staff)
        .Right(Issue, "test.Right.Issue", RightLevel.Manager)
        .Right(Delete, "test.Right.Delete", RightLevel.Staff)
        .Event<NoteIssued>(IssuedEvent, 1, "test.Event.Issued")
        .DocumentType<TestNoteHandler>(NoteType)
        .DocumentType(OrderType)
        .DocumentType(SlipType)
        .DocumentType(BillType)
        .DocumentIssueStep<TestIssueStep>()
        .LineExtension<CheckExtension>()
        .LineExtension<SerialExtension>()
        .PrintCustomizer<TestPrintCustomizer>();
}

/// <summary>The customizer of the print model of notes (V-07): a box of terms of its own; throws for the companies in <see cref="DocumentProbe.FailingPrint"/>.</summary>
public sealed class TestPrintCustomizer(DocumentProbe probe, IBizHost host) : IPrintCustomizer
{
    public string TypeId => TestDocumentsModule.Note;

    public MatBiz.Rendering.PrintDocument Customize(DocumentDto document, MatBiz.Rendering.PrintDocument print)
    {
        ArgumentNullException.ThrowIfNull(print);
        if (host.Actor.CompanyId is { } company && probe.FailingPrint.ContainsKey(company))
        {
            throw new InvalidOperationException("The paper could not be drawn.");
        }

        return print with { TermsTitle = "Notiz" };
    }
}

/// <summary>The payload of <c>test.note.issued</c>.</summary>
public sealed record NoteIssued(Guid Id, string? Number);

/// <summary>
/// The handler of notes: notes what it hears and publishes <c>test.note.issued</c>; in the companies of <see cref="DocumentProbe.KeepingSources"/>
/// it refuses to withdraw a note with issued successors (<c>has_successors</c>), as the module Sales does with an order.
/// </summary>
public sealed class TestNoteHandler(DocumentProbe probe, IBizHost host, IDocuments documents) : IDocumentTypeHandler
{
    public async Task OnTransitionAsync(DocumentTransitionContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        probe.Heard.Enqueue((context.Document.Id, context.Transition.Action, context.Transition.To));
        if (context.Transition.Action == "withdraw" && host.Actor.CompanyId is { } company && probe.KeepingSources.ContainsKey(company))
        {
            if (await documents.HasSuccessorsAsync(context.Document.Id, ct))
            {
                throw new BizException("has_successors", "test.Error.HasSuccessors");
            }

            await Task.Delay(probe.IssueDelay, ct);
        }

        if (context.Transition.Effect == DocumentEffect.Issue)
        {
            context.Publish(TestDocumentsModule.IssuedEvent, new NoteIssued(context.Document.Id, context.Document.Number));
        }
    }
}

/// <summary>A step of every issue: waits <see cref="DocumentProbe.IssueDelay"/>, throws for the companies in <see cref="DocumentProbe.FailingIssue"/>.</summary>
public sealed class TestIssueStep(DocumentProbe probe, IBizHost host) : IDocumentIssueStep
{
    public async Task OnIssuingAsync(DocumentIssueContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        Assert.NotNull(context.Document.Number);
        Assert.NotNull(context.Document.ContentHash);
        probe.Issuing.Enqueue(context.Document.Id);
        if (probe.IssueDelay > TimeSpan.Zero)
        {
            await Task.Delay(probe.IssueDelay, ct);
        }

        if (host.Actor.CompanyId is { } company && probe.FailingIssue.ContainsKey(company))
        {
            throw new InvalidOperationException("The PDF could not be made.");
        }
    }
}

/// <summary>The extension <c>test.check</c> on the lines of notes: a draft may leave it open, the issue needs <c>{"ok": true}</c>.</summary>
public sealed class CheckExtension : ILineExtension
{
    public string Id => "test.check";

    public bool AppliesTo(LineScope scope) => scope.DocumentType == TestDocumentsModule.Note;

    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LineFieldDto>>([new LineFieldDto("ok", "Geprueft", LineFieldType.Bool, null, [])]);

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct)
    {
        if (data is null)
        {
            return Task.FromResult(LineExtensionResult.Ok(null));
        }

        var ok = data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("ok", out var value) && value.ValueKind == JsonValueKind.True;
        return Task.FromResult(!ok && stage == LineStage.Commit
            ? LineExtensionResult.Fail("ok", "test.Error.NotChecked")
            : LineExtensionResult.Ok(JsonSerializer.SerializeToElement(new { ok })));
    }

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) => Task.FromResult<string?>(null);
}

/// <summary>The extension <c>test.serial</c> on the lines of bills (V-08): prints the serial number under the position.</summary>
public sealed class SerialExtension : ILineExtension
{
    public string Id => "test.serial";

    public bool AppliesTo(LineScope scope) => scope.DocumentType == TestDocumentsModule.Bill;

    public Task<IReadOnlyList<LineFieldDto>> FieldsAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LineFieldDto>>([new LineFieldDto("serial", "Seriennummer", LineFieldType.Text, null, [])]);

    public Task<LineExtensionResult> ValidateAsync(LineContext line, JsonElement? data, LineStage stage, CancellationToken ct) =>
        Task.FromResult(LineExtensionResult.Ok(data));

    public Task<string?> PrintTextAsync(LineContext line, JsonElement? data, CancellationToken ct) =>
        Task.FromResult(data is { ValueKind: JsonValueKind.Object } d && d.TryGetProperty("serial", out var serial) && serial.ValueKind == JsonValueKind.String
            ? "Seriennummer " + serial.GetString()
            : null);
}

/// <summary>The API of the test module: notes, orders and bills, as a module mounts them.</summary>
public sealed class TestDocumentsApi : IModuleApi
{
    public string ModuleId => TestDocumentsModule.ModuleKey;

    public void Map(RouteGroupBuilder module)
    {
        DocumentApi.MapDocumentType(module, TestDocumentsModule.Note);
        DocumentApi.MapDocumentType(module, TestDocumentsModule.OrderId);
        DocumentApi.MapDocumentType(module, TestDocumentsModule.Bill);
    }
}
