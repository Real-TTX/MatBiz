using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using MatBiz.Automation;
using MatBiz.Automation.Business;
using MatBiz.Automation.Data;
using MatBiz.Automation.Models;
using MatBiz.Contracts.Automation;
using MatBiz.Contracts.Events;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sample;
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
/// The app of the automation tests: a test way of mail (<see cref="TestMailTransport"/>), a receiver of webhooks in memory that fails while told
/// to (<see cref="Hooks"/>), and helpers: a company with the module on, a rule through the service, a note of the sample module (its event
/// <c>sample.note.saved</c> is the event "of another module"), the delivery of the events and the rows of the module.
/// </summary>
public sealed class AutomationFactory : BizFactory
{
    public AutomationFactory()
        : this(new TestMailTransport(), new HookReceiver())
    {
    }

    private AutomationFactory(TestMailTransport transport, HookReceiver hooks)
        : base(services =>
        {
            services.AddSingleton(transport);
            services.AddScoped<IMailTransport>(sp => sp.GetRequiredService<TestMailTransport>());
            services.AddHttpClient(WebhookSender.ClientName).ConfigurePrimaryHttpMessageHandler(() => hooks);
        })
    {
        Transport = transport;
        Hooks = hooks;
    }

    /// <summary>The test way of mail.</summary>
    public TestMailTransport Transport { get; }

    /// <summary>Every request to a webhook.</summary>
    public HookReceiver Hooks { get; }

    /// <summary>The event the tests wait for.</summary>
    public const string NoteSaved = SampleService.SavedEvent;

    /// <summary>The delivery of events.</summary>
    public EventDispatcher Dispatcher => Services.GetRequiredService<EventDispatcher>();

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

    /// <summary>Saves a note of the sample module (it publishes <see cref="NoteSaved"/>) and returns its id.</summary>
    public Task<Guid> NoteAsync(TestCompany company, string title) =>
        AsAsync(TestActors.Admin(company.Id), async sp => (await sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(null, title, "Text"), null)).Id);

    /// <summary>Delivers what is due, twice (events set off by handlers come in the second pass).</summary>
    public async Task DeliverAsync()
    {
        await Dispatcher.DispatchOnceAsync();
        await Dispatcher.DispatchOnceAsync();
    }

    /// <summary>The envelope of the event of note <paramref name="note"/>, as the delivery hands it out.</summary>
    public Task<EventEnvelope> EnvelopeOfAsync(TestCompany company, Guid note) => AsAsync(TestActors.System(null), async sp =>
    {
        var key = note.ToString("D");
        var message = (await sp.GetRequiredService<SampleDbContext>().OutboxMessage.AsNoTracking().Where(m => m.CompanyId == company.Id && m.Type == NoteSaved).ToListAsync())
            .Single(m => m.Payload.Contains(key, StringComparison.Ordinal));
        using var payload = JsonDocument.Parse(message.Payload);
        return new EventEnvelope(message.EventId, message.Type, message.Version, message.OccurredDate, company.AppId, null, ModuleIds.Sample, message.CorrelationId, payload.RootElement.Clone());
    });

    /// <summary>Hands <paramref name="envelope"/> to the rule runner of the module as the delivery does (the system of the company).</summary>
    public Task HandleAsync(TestCompany company, EventEnvelope envelope) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<RuleRunner>().HandleAsync(envelope, CancellationToken.None));

    /// <summary>The rule <paramref name="id"/> as it is stored.</summary>
    internal Task<Rule> StoredRuleAsync(TestCompany company, Guid id) =>
        AsAsync(TestActors.System(company.Id), sp => sp.GetRequiredService<AutomationDbContext>().Rule.AsNoTracking().SingleAsync(r => r.AppId == id));

    /// <summary>The runs of rule <paramref name="id"/> with their steps.</summary>
    internal Task<List<RuleRun>> RunsAsync(TestCompany company, Guid id) => AsAsync(TestActors.System(company.Id), async sp =>
    {
        var db = sp.GetRequiredService<AutomationDbContext>();
        var rule = await db.Rule.AsNoTracking().IgnoreQueryFilters([MatBiz.Kernel.Data.BizDbContext.SoftDeleteFilter]).SingleAsync(r => r.AppId == id);
        return await db.RuleRun.AsNoTracking().Include(r => r.Steps).Where(r => r.RuleId == rule.Id).OrderBy(r => r.Id).ToListAsync();
    });
}

/// <summary>The test classes that share one <see cref="AutomationFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class AutomationCollection : ICollectionFixture<AutomationFactory>
{
    public const string Name = "automation";
}

/// <summary>A receiver of webhooks in memory: keeps every request and answers 500 while <see cref="Failures"/> is above zero (counting it down).</summary>
public sealed class HookReceiver : HttpMessageHandler
{
    private int _failures;

    /// <summary>The requests: address, headers (name → value), body.</summary>
    public ConcurrentQueue<(Uri Url, Dictionary<string, string> Headers, string Body)> Requests { get; } = new();

    /// <summary>How many of the next requests fail.</summary>
    public int Failures
    {
        get => Volatile.Read(ref _failures);
        set => Volatile.Write(ref _failures, value);
    }

    /// <summary>The requests to <paramref name="url"/>.</summary>
    public IReadOnlyList<(Uri Url, Dictionary<string, string> Headers, string Body)> To(string url) =>
        [.. Requests.Where(r => r.Url.ToString() == url)];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue((request.RequestUri!, headers, body));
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
}
