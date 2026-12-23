using System.Data.Common;
using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Data;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Support;
using MatPlatform;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MatBiz.Tests.Connections;

/// <summary>The app with a MatCloud in memory (<see cref="FakeMatCloud"/>), the key of the platform and every log line down to the headers of the HTTP client.</summary>
public sealed class CloudFactory : BizFactory
{
    /// <summary>The key of the platform, for <c>GET /api/connections</c>.</summary>
    public const string ApiKey = "test-key-of-the-connections";

    public CloudFactory()
        : this(new FakeMatCloud(), new CapturedLog(), new BrokenDatabase())
    {
    }

    private CloudFactory(FakeMatCloud cloud, CapturedLog log, BrokenDatabase broken)
        : base(services =>
        {
            Hang(services, cloud);
            services.ConfigureDbContext<KernelDbContext>(o => o.AddInterceptors(broken));
            services.AddSingleton<ILoggerProvider>(log);
            services.Configure<LoggerFilterOptions>(o =>
            {
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, null, LogLevel.Information, null));
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, "System.Net.Http.HttpClient", LogLevel.Trace, null));
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, "MatPlatform", LogLevel.Trace, null));
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, "MatBiz", LogLevel.Trace, null));
            });
        })
    {
        Cloud = cloud;
        Log = log;
        DatabaseBreak = broken;
    }

    public FakeMatCloud Cloud { get; }

    public CapturedLog Log { get; }

    /// <summary>Breaks one question to the database of the kernel.</summary>
    public BrokenDatabase DatabaseBreak { get; }

    /// <summary>The file MatPlatform keeps the connection in.</summary>
    public string FilePath => Path.Combine(DataDirectory, MatCloudConnection.Folder, MatCloudConnection.FileName);

    protected override IReadOnlyDictionary<string, string?> StartVariables { get; } = new Dictionary<string, string?> { [MatPlatformSettings.ApiKeyVariable] = ApiKey };

    /// <summary>Puts <paramref name="cloud"/> in the place of the network for the client of MatCloud.</summary>
    public static void Hang(IServiceCollection services, HttpMessageHandler cloud) =>
        services.AddHttpClient(MatCloudConnection.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => cloud);

    /// <summary>Runs <paramref name="action"/> on the account of MatCloud as an administrator of the installation.</summary>
    public Task<T> CloudAsync<T>(Func<ICloudAccount, Task<T>> action) =>
        AsAsync(TestActors.Administrator(), sp => action(sp.GetRequiredService<ICloudAccount>()));

    /// <summary>Not connected, the fake as in the beginning, no entry of the audit log about connections counted yet.</summary>
    public async Task<HttpClient> FreshAsync()
    {
        Cloud.Reset();
        await CloudAsync(c => c.DisconnectAsync());
        Cloud.Reset();
        return ClientAs(TestActors.Administrator());
    }

    /// <summary>Connected with the fake through the services.</summary>
    public async Task<HttpClient> ConnectedAsync()
    {
        var client = await FreshAsync();
        await CloudAsync(c => c.StartConnectAsync(FakeMatCloud.Server));
        Cloud.Approve();
        Assert.Equal(CloudState.Connected, (await CloudAsync(c => c.PollAsync())).State);
        return client;
    }

    /// <summary>The entries of the audit log about MatCloud after the entry <paramref name="after"/>, the oldest first.</summary>
    internal Task<List<AuditLog>> AuditAsync(long after = 0) => AsAsync(TestActors.System(null), sp =>
        sp.GetRequiredService<KernelDbContext>().Set<AuditLog>().AsNoTracking()
            .Where(a => a.Id > after && EF.Functions.Like(a.Action, "connections.%")).OrderBy(a => a.Id).ToListAsync());

    /// <summary>The newest entry of the audit log about MatCloud (0 for none).</summary>
    public async Task<long> LastAuditAsync() => (await AuditAsync()).LastOrDefault()?.Id ?? 0;
}

/// <summary>Fails the next command that contains <see cref="Next"/>, once, as a connection that died while nobody used it.</summary>
public sealed class BrokenDatabase : DbCommandInterceptor
{
    /// <summary>A part of the command; null: nothing breaks.</summary>
    public string? Next { get; set; }

    /// <summary>How many commands broke.</summary>
    public int Broken { get; private set; }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Next is { } next && command.CommandText.Contains(next, StringComparison.Ordinal))
        {
            Next = null;
            Broken++;
            throw new NpgsqlException("Exception while reading from stream");
        }

        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}

/// <summary>The test classes that share one <see cref="CloudFactory"/>.</summary>
[CollectionDefinition(Name)]
public sealed class CloudCollection : ICollectionFixture<CloudFactory>
{
    public const string Name = "cloud";
}
