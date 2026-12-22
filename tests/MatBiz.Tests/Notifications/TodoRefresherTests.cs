using System.Collections.Concurrent;
using MatBiz.Contracts.Modules;
using MatBiz.Contracts.Sample;
using MatBiz.Contracts.Todos;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Modules;
using MatBiz.Kernel.Todos;
using MatBiz.Sample.Business;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Notifications;

/// <summary>
/// The background run of "Zu erledigen" (K-17): it asks every source per company as the system of that company, skips the sources of modules
/// that are off, and a failing source stops no other one (it is in the log). An app of its own with two test sources and a log in memory.
/// </summary>
public sealed class TodoRefresherTests
{
    [DatabaseFact]
    public async Task The_sources_are_asked_per_company_without_modules_that_are_off_and_one_failure_stops_nothing()
    {
        var probe = new SourceProbe();
        var log = new LogProbe();
        await using var app = BizFactory.With(services =>
        {
            services.AddSingleton(probe);
            services.AddSingleton<ILoggerProvider>(log);
            services.AddTodoSource<FailingSource>();
            services.AddTodoSource<KernelSource>();
            services.AddTodoSource<SampleSource>();
        });

        var first = await app.CreateCompanyAsync("Quellen A");
        var second = await app.CreateCompanyAsync("Quellen B");
        await app.AsAsync(TestActors.Admin(second.Id), sp => sp.GetRequiredService<ModuleSwitchService>().DisableAsync(ModuleIds.Sample));

        var refresher = app.Services.GetRequiredService<TodoRefresher>();
        var ran = await refresher.RefreshAllAsync();

        // the kernel's source in both companies, the sample's only where it is on; each as the system of its company
        Assert.Contains(first.Id, probe.Kernel);
        Assert.Contains(second.Id, probe.Kernel);
        Assert.Contains(first.Id, probe.Sample);
        Assert.DoesNotContain(second.Id, probe.Sample);
        Assert.All(probe.Actors, a => Assert.Equal((BizChannel.System, (long?)null), (a.Channel, a.PersonId)));
        Assert.True(ran >= 3, $"{ran} sources ran");

        // the failing source is in the log, once per company, and the others ran after it
        var failures = log.Entries.Where(e => e.Level == LogLevel.Error && e.Message.Contains(nameof(FailingSource), StringComparison.Ordinal)).ToList();
        Assert.Contains(failures, f => f.Message.Contains($"company {first.Id}", StringComparison.Ordinal));
        Assert.Contains(failures, f => f.Message.Contains($"company {second.Id}", StringComparison.Ordinal));
        Assert.All(failures, f => Assert.IsType<InvalidOperationException>(f.Exception));
    }

    [DatabaseFact]
    public async Task The_sample_source_reports_a_note_without_text_and_resolves_it_once_it_has_one()
    {
        await using var app = new BizFactory();
        var company = await app.CreateCompanyAsync("Quellen C");
        var admin = TestActors.Admin(company.Id);
        var note = await app.SaveNoteAsync(admin, "Leere Notiz", body: string.Empty);
        var refresher = app.Services.GetRequiredService<TodoRefresher>();

        await refresher.RefreshAsync(company.Id);
        var open = await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()));
        var item = Assert.Single(open.Items, i => i.Key == SampleTodos.KeyOf(note.Id));
        Assert.Equal(("Notiz „Leere Notiz“ hat noch keinen Text", "/sample/Edit?id=" + note.Id.ToString("D")), (item.Title, item.ActionHref));

        // the person with the right to read only does not see it
        Assert.Empty((await app.AsAsync(TestActors.Person(company.Id, MatBiz.Sample.SampleModule.NotesRead), sp => sp.GetRequiredService<ITodos>().ListAsync(new TodoQuery()))).Items);

        await app.AsAsync(admin, sp => sp.GetRequiredService<SampleService>().SaveAsync(new SampleNoteInput(note.Id, note.Title, "Jetzt mit Text"), note.Revision));
        await refresher.RefreshAsync(company.Id);
        var done = await app.AsAsync(admin, sp => sp.GetRequiredService<ITodos>().GetAsync(item.Id));
        Assert.Equal((TodoState.Done, TodoClosedBy.Module), (done!.State, done.ClosedBy));
    }

    /// <summary>What the test sources saw.</summary>
    public sealed class SourceProbe
    {
        public ConcurrentBag<long> Kernel { get; } = [];

        public ConcurrentBag<long> Sample { get; } = [];

        public ConcurrentBag<BizActor> Actors { get; } = [];
    }

    /// <summary>A source of the kernel that always fails (registered first).</summary>
    public sealed class FailingSource : ITodoSource
    {
        public string Module => "kernel";

        public Task RefreshAsync(ITodoSink sink, CancellationToken ct) => throw new InvalidOperationException("The source fails on purpose.");
    }

    /// <summary>A source of the kernel: asked in every company.</summary>
    public sealed class KernelSource(SourceProbe probe, IBizHost host) : ITodoSource
    {
        public string Module => "kernel";

        public Task RefreshAsync(ITodoSink sink, CancellationToken ct)
        {
            probe.Kernel.Add(host.Actor.CompanyId!.Value);
            probe.Actors.Add(host.Actor);
            return Task.CompletedTask;
        }
    }

    /// <summary>A source of the sample: asked only where the sample is on.</summary>
    public sealed class SampleSource(SourceProbe probe, IBizHost host) : ITodoSource
    {
        public string Module => ModuleIds.Sample;

        public Task RefreshAsync(ITodoSink sink, CancellationToken ct)
        {
            probe.Sample.Add(host.Actor.CompanyId!.Value);
            probe.Actors.Add(host.Actor);
            return Task.CompletedTask;
        }
    }

    /// <summary>The log in memory.</summary>
    public sealed class LogProbe : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private sealed class Logger(LogProbe owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Entries.Enqueue((logLevel, formatter(state, exception), exception));
        }
    }
}
