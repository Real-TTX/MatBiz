using System.Collections.Concurrent;
using System.Data.Common;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using MatBiz.Sample.Data;
using MatBiz.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MatBiz.Tests.Data;

/// <summary>The app of the data tests: <see cref="BizFactory"/> with an audit sink that keeps what it gets (<see cref="Audit"/>).</summary>
public sealed class DataFactory : BizFactory
{
    public DataFactory()
        : this(new RecordingAuditSink())
    {
    }

    private DataFactory(RecordingAuditSink sink)
        : base(services => services.AddSingleton<IAuditSink>(sink))
    {
        Audit = sink;
    }

    /// <summary>What the audit sink got.</summary>
    public RecordingAuditSink Audit { get; }

    /// <summary>A company of its own for a test: no other test sees its rows.</summary>
    public static long NewCompany() => Random.Shared.NextInt64(1_000_000, long.MaxValue / 2);

    /// <summary>Runs <paramref name="action"/> in a scope of its own as <paramref name="actor"/> with the sample module's context.</summary>
    internal Task<T> SampleAsync<T>(BizActor actor, Func<SampleDbContext, IServiceProvider, Task<T>> action) =>
        AsAsync(actor, sp => action(sp.GetRequiredService<SampleDbContext>(), sp));

    /// <summary>The lines of the change log of <paramref name="appId"/>, read straight from the kernel's table (no snapshot rule).</summary>
    internal Task<List<(long Seq, long? CompanyId, string RecordType, long Revision, string Kind)>> ChangeLinesAsync(Guid appId) =>
        AsAsync(TestActors.System(null), async sp =>
        {
            var kernel = sp.GetRequiredService<KernelDbContext>();
            var lines = await kernel.ChangeLog.AsNoTracking().Where(c => c.AppId == appId).OrderBy(c => c.Seq).ToListAsync();
            return lines.Select(c => (c.Seq, c.CompanyId, c.RecordType, c.Revision, c.Kind)).ToList();
        });
}

/// <summary>An audit sink that keeps every record it gets (and checks that it got the transaction of the change).</summary>
public sealed class RecordingAuditSink : IAuditSink
{
    private readonly ConcurrentQueue<(string Source, AuditRecord Record)> _records = new();

    /// <summary>Everything so far.</summary>
    public IReadOnlyList<(string Source, AuditRecord Record)> Records => [.. _records];

    /// <summary>The records of one record.</summary>
    public IReadOnlyList<AuditRecord> Of(Guid recordId) => [.. _records.Select(r => r.Record).Where(r => r.RecordId == recordId)];

    public Task WriteAsync(DbConnection connection, DbTransaction transaction, string source, IReadOnlyList<AuditRecord> records, CancellationToken ct)
    {
        Assert.Same(connection, transaction.Connection);
        foreach (var record in records)
        {
            _records.Enqueue((source, record));
        }

        return Task.CompletedTask;
    }
}
