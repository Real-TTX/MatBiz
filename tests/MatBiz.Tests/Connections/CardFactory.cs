using System.Net;
using System.Reflection;
using MatBiz.Contracts.Backup;
using MatBiz.Host.Backup;
using MatBiz.Host.Backup.Models;
using MatBiz.Host.Connections.Cards;
using MatBiz.Host.Data;
using MatBiz.Tests.Backup;
using MatBiz.Tests.Identity;
using MatBiz.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MatBiz.Tests.Connections;

/// <summary>
/// The app with everything the cards of the core (C-10) look at: a MatIdentity in memory (<see cref="FakeIdentity"/>), a NAS in memory (<see cref="FakeNas"/>,
/// SMB needs port 445 of a server) and every log line down to the headers of the HTTP client. Nothing leaves the machine.
/// </summary>
public sealed class CardFactory : IdentityFactory
{
    public CardFactory()
        : this(new FakeIdentity(), new FakeNas(), new CapturedLog())
    {
    }

    private CardFactory(FakeIdentity identity, FakeNas nas, CapturedLog log)
        : base(services =>
        {
            services.AddHttpClient(IdentityProbe.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => identity);
            services.AddScoped<IBackupTargets>(sp => FakeNas.Wrap<IBackupTargets>(ActivatorUtilities.CreateInstance<BackupTargetService>(sp), nas));
            services.AddScoped<IBackups>(sp => FakeNas.Wrap<IBackups>(sp.GetRequiredService<BackupService>(), nas));
            services.AddSingleton<ILoggerProvider>(log);
            services.Configure<LoggerFilterOptions>(o =>
            {
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, null, LogLevel.Information, null));
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, "System.Net.Http.HttpClient", LogLevel.Trace, null));
                o.Rules.Add(new LoggerFilterRule(typeof(CapturedLog).FullName, "MatBiz", LogLevel.Trace, null));
            });
        })
    {
        Identity = identity;
        Nas = nas;
        Log = log;
    }

    /// <summary>The MatIdentity the check asks.</summary>
    public FakeIdentity Identity { get; }

    /// <summary>The NAS the check asks.</summary>
    public FakeNas Nas { get; }

    public CapturedLog Log { get; }

    /// <summary>A target on a share.</summary>
    public Task<BackupTargetDto> NasTargetAsync(string name, string share = "backup") => this.AdminAsync(sp => sp.GetRequiredService<IBackupTargets>().SaveAsync(
        null, new BackupTargetInput { Name = name, Kind = BackupTargetKind.Smb, Host = "nas", Share = share, UserName = "sicherung", Password = FakeNas.Password }, null));

    /// <summary>A run that ended <paramref name="daysAgo"/> days before now at <paramref name="hour"/> o'clock (UTC).</summary>
    internal Task BackupRunAsync(BackupPlanDto plan, int daysAgo, BackupRunStatus status, long size = 0, int hour = 1) => AsAsync(TestActors.System(null), async sp =>
    {
        var db = sp.GetRequiredService<HostDbContext>();
        var at = Clock.GetUtcNow().UtcDateTime.Date.AddDays(-daysAgo).AddHours(hour);
        db.BackupRun.Add(new BackupRun
        {
            PlanId = db.BackupPlan.Where(p => p.AppId == plan.Id).Select(p => p.Id).Single(),
            PlanName = plan.Name,
            TargetName = plan.TargetName,
            Status = status,
            Size = size,
            StartedAt = at,
            FinishedAt = at.AddMinutes(1),
        });
        await db.SaveChangesAsync();
    });
}

/// <summary>A MatIdentity in memory: answers with <see cref="Answer"/> and remembers who asked for what.</summary>
public sealed class FakeIdentity : HttpMessageHandler
{
    /// <summary>What a foreign server might say: never shown, never in a log.</summary>
    public const string RawMessage = "raw words of the other side";

    /// <summary>The requests: method, address and names of the headers.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>The answer.</summary>
    public Func<HttpResponseMessage> Answer { get; set; } = Discovery;

    /// <summary>What an OpenID provider answers.</summary>
    public static HttpResponseMessage Discovery() => Json("""{"issuer":"http://identity.test","authorization_endpoint":"http://identity.test/connect/authorize","token_endpoint":"http://identity.test/connect/token"}""");

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, null, "application/json") };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Requests.Add($"{request.Method} {request.RequestUri} {string.Join(',', request.Headers.Select(h => h.Key))}".TrimEnd());
        return Task.FromResult(Answer());
    }
}

/// <summary>A NAS in memory: "Prüfen" and the list of the files of a share are answered here, everything else by the services.</summary>
public sealed class FakeNas
{
    /// <summary>The password of the share: never shown, never in a log.</summary>
    public const string Password = "nas-geheim-77";

    /// <summary>Whether the NAS takes the sign-in; false: it says so in its own words.</summary>
    public bool Answers { get; set; } = true;

    /// <summary>What lies there, for every target the same.</summary>
    public IReadOnlyList<BackupFileDto> Files { get; set; } = [];

    /// <summary>How often a target was checked.</summary>
    public int Checks { get; private set; }

    /// <summary><paramref name="inner"/> with the answers of <paramref name="nas"/>.</summary>
    public static T Wrap<T>(T inner, FakeNas nas)
        where T : class
    {
        var proxy = DispatchProxy.Create<T, Proxy>();
        ((Proxy)(object)proxy).Set(inner, nas);
        return proxy;
    }

    private object? Answer(string method)
    {
        switch (method)
        {
            case nameof(IBackupTargets.CheckAsync):
                Checks++;
                return Task.FromResult(new BackupCheckDto(Answers, Answers ? "ok" : FakeIdentity.RawMessage));
            case nameof(IBackups.ListFilesAsync):
                return Task.FromResult(Files);
            default:
                return null;
        }
    }

    /// <summary>The service in front of the real one (public: <see cref="DispatchProxy"/> derives from it).</summary>
    public class Proxy : DispatchProxy
    {
        private object? _inner;
        private FakeNas? _nas;

        internal void Set(object inner, FakeNas nas) => (_inner, _nas) = (inner, nas);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            return _nas!.Answer(targetMethod.Name) ?? targetMethod.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
        }
    }
}
