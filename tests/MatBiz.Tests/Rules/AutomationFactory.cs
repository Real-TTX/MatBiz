using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sample;
using MatBiz.Kernel.Automation;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Events;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Modules;
using MatBiz.Sample.Business;
using MatBiz.Sample.Data;
using MatBiz.Tests.Mail;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// (the folder is Rules: the namespace MatBiz.Tests.Automation would hide the module's namespace MatBiz.Automation in these tests)
namespace MatBiz.Tests.Rules;

/// <summary>
/// The app of the automation tests: a test way of mail (<see cref="TestMailTransport"/>), a receiver of webhooks in memory that fails, waits or
/// answers without end while told to (<see cref="Hooks"/>), an action of the sample module that fails or stops while told to
/// (<see cref="Probe"/>), and helpers: a company with the module on, a rule through the service, a note of the sample module (its event
/// <c>sample.note.saved</c> is the event "of another module"), the delivery of the events and of the webhooks and the rows of the module.
/// </summary>
public sealed class AutomationFactory : BizFactory
{
    public AutomationFactory()
        : this(new TestMailTransport(), new HookReceiver(), new ProbeControl())
    {
    }

    private AutomationFactory(TestMailTransport transport, HookReceiver hooks, ProbeControl probe)
        : base(services =>
        {
            services.AddSingleton(transport);
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
            services.AddHttpClient(WebhookSender.ClientName).ConfigurePrimaryHttpMessageHandler(() => hooks);
            services.AddSingleton(probe);
            services.AddAutomationAction<ProbeAction>();
        })
    {
        Transport = transport;
        Hooks = hooks;
        Probe = probe;
    }

    /// <summary>The test way of mail.</summary>
    public TestMailTransport Transport { get; }

    /// <summary>Every request to a webhook.</summary>
    public HookReceiver Hooks { get; }

    /// <summary>What the test action <see cref="ProbeAction"/> does next.</summary>
    public ProbeControl Probe { get; }

    /// <summary>The event the tests wait for.</summary>
    public const string NoteSaved = SampleService.SavedEvent;

    /// <summary>The delivery of events.</summary>
    public EventDispatcher Dispatcher => Services.GetRequiredService<EventDispatcher>();

    /// <summary>The kernel's sender of webhooks.</summary>
    public WebhookSender Sender => Services.GetRequiredService<WebhookSender>();

    /// <summary>A company ("own choice") with the automation switched on.</summary>
    public async Task<TestCompany> CompanyAsync(string name)
    {
        var company = await CreateCompanyAsync(name + " " + Guid.NewGuid().ToString("N")[..6]);
        await AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<ModuleSwitchService>().EnableAsync(ModuleIds.Automation, withRequirements: true));
        return company;
    }

    /// <summary>Saves a rule as the administrator of <paramref name="company"/>.</summary>
    public Task<RuleSavedDto> RuleAsync(TestCompany company, RuleInput input) =>
        AsAsync(TestActors.Admin(company.Id), sp => sp.GetRequiredService<RuleService>().SaveAsync(input));

    /// <summary>A rule on <see cref="NoteSaved"/> with one point "Anruf zu {title}", due in three days.</summary>
    public static RuleInput TodoRule(string name, params ConditionDto[] conditions) => new()
    {
        Name = name,
        EventType = NoteSaved,
        Conditions = conditions,
        Actions = [Todo("Anruf zu {title}", dueInDays: "3")],
    };

    /// <summary>The action <c>todo</c>.</summary>
    public static ActionDto Todo(string title, string? text = null, string? dueInDays = null) => new(
        TodoAction.ActionId,
        new Dictionary<string, string> { ["title"] = title, ["text"] = text ?? string.Empty, ["dueInDays"] = dueInDays ?? string.Empty });

    /// <summary>The action <c>webhook</c> to <paramref name="url"/>.</summary>
    public static ActionDto Webhook(string url) => new(WebhookAction.ActionId, new Dictionary<string, string> { ["url"] = url });

    /// <summary>The action <c>mail</c> to a fixed address.</summary>
    public static ActionDto Mail(string subject, string to = "buero@example.test") =>
        new(MailAction.ActionId, new Dictionary<string, string> { ["to"] = to, ["subject"] = subject, ["body"] = "Notiz {title}" });

    /// <summary>The test action <see cref="ProbeAction"/>.</summary>
    public static ActionDto ProbeStep() => new(ProbeAction.ActionId, new Dictionary<string, string>());

    /// <summary>Saves a note of the sample module (it publishes <see cref="NoteSaved"/>) and returns its id.</summary>
    public Task<Guid> NoteAsync(TestCompany company, string title, string body = "Text") =>
        AsAsync(TestActors.Admin(company.Id), async sp => (await sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, title, body), null)).Id);

    /// <summary>Delivers what is due, twice (events set off by handlers come in the second pass).</summary>
    public async Task DeliverAsync()
    {
        await Dispatcher.DispatchOnceAsync();
        await Dispatcher.DispatchOnceAsync();
    }

    /// <summary>Sends the due webhooks until nothing is due (a pass takes one call per target).</summary>
    public async Task SendHooksAsync()
    {
        while (await Sender.SendDueAsync() > 0)
        {
        }
    }

    /// <summary>The envelope of the event of note <paramref name="note"/>, as the delivery hands it out.</summary>
    public Task<EventEnvelope> EnvelopeOfAsync(TestCompany company, Guid note) => AsAsync(TestActors.System(null), async sp =>
    {
        var key = note.ToString("D");
        var message = (await sp.GetRequiredService<SampleDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == NoteSaved).ToListAsync())
            .Last(m => m.Payload.Contains(key, StringComparison.Ordinal));
        using var payload = JsonDocument.Parse(message.Payload);
        return new EventEnvelope(message.EventId, message.Type, message.Version, message.OccurredDate, company.AppId, null, ModuleIds.Sample, message.CorrelationId, payload.RootElement.Clone());
    });

    /// <summary>An envelope of <paramref name="type"/> with <paramref name="payload"/> in <paramref name="company"/>, happening now.</summary>
    public EventEnvelope Envelope(TestCompany company, string type, string source, object payload) => new(
        Guid.CreateVersion7(), type, 1, Clock.GetUtcNow().UtcDateTime, company.AppId, null, source, null, JsonSerializer.SerializeToElement(payload, payload.GetType(), BizJson.Options));

    /// <summary>Hands <paramref name="envelope"/> to the rule runner of the module as the delivery does (the system of the company).</summary>
    public Task HandleAsync(TestCompany company, EventEnvelope envelope, CancellationToken ct = default) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<RuleRunner>().HandleAsync(envelope, ct));

    /// <summary>The rule <paramref name="id"/> as it is stored (also when it is deleted).</summary>
    internal Task<Rule> StoredRuleAsync(TestCompany company, Guid id) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<AutomationDbContext>().Rule.AsNoTracking().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).SingleAsync(r => r.AppId == id));

    /// <summary>The runs of rule <paramref name="id"/> with their steps.</summary>
    internal Task<List<RuleRun>> RunsAsync(TestCompany company, Guid id) => AsAsync(TestActors.System(company.Id), async sp =>
    {
        var db = sp.GetRequiredService<AutomationDbContext>();
        var rule = await db.Rule.AsNoTracking().IgnoreQueryFilters([BizDbContext.SoftDeleteFilter]).SingleAsync(r => r.AppId == id);
        return await db.RuleRun.AsNoTracking().Include(r => r.Steps).Where(r => r.RuleId == rule.Id).OrderBy(r => r.Id).ToListAsync();
    });

    /// <summary>
    /// A rule on <paramref name="eventType"/> with a failed run for <paramref name="envelope"/>, written into the module's tables directly: what
    /// could be stored from before a check came in.
    /// </summary>
    internal Task<(Rule Rule, RuleRun Run)> StoreDirectlyAsync(TestCompany company, string eventType, EventEnvelope envelope) => AsAsync(TestActors.System(company.Id), async sp =>
    {
        var db = sp.GetRequiredService<AutomationDbContext>();
        var now = Clock.GetUtcNow().UtcDateTime;
        var actions = JsonSerializer.Serialize(new[] { Todo("{title}") }, BizJson.Options);
        var rule = new Rule { AppId = Guid.CreateVersion7(), Name = "Von fr\u00fcher", EventType = eventType, IsActive = true, ActiveSince = now.AddMinutes(-1), Actions = actions };
        db.Rule.Add(rule);
        await db.SaveChangesAsync();
        var run = new RuleRun
        {
            AppId = Guid.CreateVersion7(),
            RuleId = rule.Id,
            EventId = envelope.Id,
            EventType = eventType,
            Status = RuleRunStatus.Failed,
            Attempts = 1,
            StartedDate = now,
            Error = "1. todo: failed",
            Envelope = envelope.ToJson(),
            Actions = actions,
        };
        db.RuleRun.Add(run);
        await db.SaveChangesAsync();
        return (rule, run);
    });

    /// <summary>Queues <paramref name="count"/> calls to <paramref name="url"/> in the kernel's queue of webhooks as the system of <paramref name="company"/>.</summary>
    public Task<int> QueueAsync(TestCompany company, string url, int count) => AsAsync(TestActors.System(company.Id), async sp =>
    {
        var queue = sp.GetRequiredService<IWebhookQueue>();
        for (var i = 0; i < count; i++)
        {
            var envelope = Envelope(company, NoteSaved, ModuleIds.Sample, new { id = Guid.CreateVersion7(), title = "Werft" });
            await queue.EnqueueAsync(new WebhookTarget(url, "whsec_test"), envelope, "automation.test:" + Guid.NewGuid().ToString("N"), ModuleIds.Automation);
        }

        return count;
    });

    /// <summary>How often <c>automation.rule.failed</c> was published in <paramref name="company"/>.</summary>
    public Task<int> FailedEventsAsync(TestCompany company) => AsAsync(TestActors.System(null), sp =>
        sp.GetRequiredService<AutomationDbContext>().OutboxMessage.AsNoTracking().CountAsync(m => m.CompanyId == company.Id && m.Type == AutomationEvents.Failed));

    /// <summary>The rows of <c>kernel.WebhookDelivery</c> of <paramref name="company"/> to <paramref name="url"/>.</summary>
    internal Task<List<WebhookDelivery>> DeliveriesAsync(TestCompany company, string url) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<WebhookDelivery>().AsNoTracking().Where(d => d.Url == url).OrderBy(d => d.Id).ToListAsync());

    /// <summary>The rows of <c>kernel.MailDelivery</c> of <paramref name="company"/>.</summary>
    internal Task<List<MailDelivery>> MailsAsync(TestCompany company) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<KernelDbContext>().Set<MailDelivery>().AsNoTracking().OrderBy(d => d.Id).ToListAsync());
}

/// <summary>The test classes that share one <see cref="AutomationFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class AutomationCollection : ICollectionFixture<AutomationFactory>
{
    public const string Name = "automation";
}

/// <summary>
/// A receiver of webhooks in memory: keeps every request; answers 500 while <see cref="Failures"/> is above zero (counting it down); waits at an
/// address while it has a gate (<see cref="Hold"/>); answers an address in <see cref="Statuses"/> always with its status; cancels the source of
/// an address in <see cref="CancelAt"/> once (a server that stops while it sends); answers an address in <see cref="Endless"/> with a body
/// without end and counts what was read.
/// </summary>
public sealed class HookReceiver : HttpMessageHandler
{
    private int _failures;
    private long _read;

    /// <summary>The requests: address, headers (name → value), body.</summary>
    public ConcurrentQueue<(Uri Url, Dictionary<string, string> Headers, string Body)> Requests { get; } = new();

    /// <summary>The addresses that wait until their gate is released.</summary>
    public ConcurrentDictionary<string, TaskCompletionSource> Gates { get; } = new(StringComparer.Ordinal);

    /// <summary>The addresses that always answer with their status.</summary>
    public ConcurrentDictionary<string, HttpStatusCode> Statuses { get; } = new(StringComparer.Ordinal);

    /// <summary>The addresses whose next request cancels the source and stops as a cancelled call does.</summary>
    public ConcurrentDictionary<string, CancellationTokenSource> CancelAt { get; } = new(StringComparer.Ordinal);

    /// <summary>The addresses that answer 200 with a body of 50 MB.</summary>
    public ConcurrentDictionary<string, bool> Endless { get; } = new(StringComparer.Ordinal);

    /// <summary>How many bytes of the endless bodies were read.</summary>
    public long BytesRead => Interlocked.Read(ref _read);

    /// <summary>How many of the next requests fail.</summary>
    public int Failures
    {
        get => Volatile.Read(ref _failures);
        set => Volatile.Write(ref _failures, value);
    }

    /// <summary>Makes <paramref name="url"/> wait until the gate is released.</summary>
    public TaskCompletionSource Hold(string url) => Gates.GetOrAdd(url, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>The requests to <paramref name="url"/>.</summary>
    public IReadOnlyList<(Uri Url, Dictionary<string, string> Headers, string Body)> To(string url) =>
        [.. Requests.Where(r => r.Url.ToString() == url)];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var url = request.RequestUri!.ToString();
        Requests.Enqueue((request.RequestUri!, headers, body));
        if (CancelAt.TryRemove(url, out var stop))
        {
            await stop.CancelAsync();
            throw new OperationCanceledException(stop.Token);
        }

        if (Gates.TryGetValue(url, out var gate))
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        if (Statuses.TryGetValue(url, out var status))
        {
            return new HttpResponseMessage(status);
        }

        if (Endless.ContainsKey(url))
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new EndlessStream(this, 50 * 1024 * 1024)) };
        }

        var fail = Interlocked.Decrement(ref _failures) >= 0;
        if (!fail)
        {
            Interlocked.Exchange(ref _failures, 0);
        }

        return new HttpResponseMessage(fail ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
    }

    protected override void Dispose(bool disposing)
    {
        // shared by every client of the factory for the life of the test app
    }

    /// <summary>A body of <paramref name="length"/> bytes that counts what is read of it.</summary>
    private sealed class EndlessStream(HookReceiver owner, long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            _position += n;
            Interlocked.Add(ref owner._read, n);
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}

/// <summary>What <see cref="ProbeAction"/> does on its next calls.</summary>
public sealed class ProbeControl
{
    private int _fail;
    private CancellationTokenSource? _cancel;

    /// <summary>How many of the next calls fail.</summary>
    public int Fail
    {
        get => Volatile.Read(ref _fail);
        set => Volatile.Write(ref _fail, value);
    }

    private int _done;

    /// <summary>How often it was done (not failed).</summary>
    public int Done => Volatile.Read(ref _done);

    /// <summary>The next call cancels this source and stops as a cancelled call does (a server that stops in the middle of a run).</summary>
    public void CancelNext(CancellationTokenSource source) => Interlocked.Exchange(ref _cancel, source);

    internal void Count() => Interlocked.Increment(ref _done);

    internal CancellationTokenSource? TakeCancel() => Interlocked.Exchange(ref _cancel, null);

    internal bool TakeFail() => Interlocked.Decrement(ref _fail) >= 0 || Interlocked.Exchange(ref _fail, 0) > 0;
}

/// <summary>An action of the sample module for the tests: fails or stops while <see cref="ProbeControl"/> says so, else counts.</summary>
public sealed class ProbeAction(ProbeControl control) : IAutomationAction
{
    public const string ActionId = "sample.probe";

    public string Id => ActionId;

    public string Module => ModuleIds.Sample;

    public string LabelKey => "sample.Title";

    public string? HintKey => null;

    public ActionGroup Group => ActionGroup.Status;

    public IReadOnlyList<AutomationParameter> Parameters { get; } = [];

    public Task<bool> IsAvailableAsync(CancellationToken ct) => Task.FromResult(true);

    public Task<AutomationProblem?> ValidateAsync(IReadOnlyDictionary<string, string> parameters, CancellationToken ct) => Task.FromResult<AutomationProblem?>(null);

    public Task<string> DescribeAsync(AutomationContext context, CancellationToken ct) => Task.FromResult("probe");

    public Task<string?> ExecuteAsync(AutomationContext context, CancellationToken ct)
    {
        if (control.TakeCancel() is { } source)
        {
            source.Cancel();
            throw new OperationCanceledException(source.Token);
        }

        if (control.TakeFail())
        {
            throw new InvalidOperationException("probe failed");
        }

        control.Count();
        return Task.FromResult<string?>("probe");
    }
}
