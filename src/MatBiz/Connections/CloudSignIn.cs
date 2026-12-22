using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Connections;

/// <summary>
/// The running sign-in at MatCloud (C-04): from the code on the page until somebody confirmed or refused it there, or it expired. It asks every few
/// seconds by itself, so nobody has to stay on the page, and as the administrator who started it: the moment the key arrives is written to the audit
/// log exactly once, whether this loop or "Jetzt prüfen" found it. MatPlatform's own loop is not used: it cannot tell MatBiz and stops at the first
/// refusal of an overloaded server.
/// </summary>
internal sealed class CloudSignIn(
    MatCloudConnection connection, IServiceScopeFactory scopes, TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<CloudSignIn> logger) : IDisposable
{
    /// <summary>The time between two questions (MatCloud asks for at least two seconds).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _one = new(1, 1);
    private Waiting? _waiting;

    /// <summary>Asks about the sign-in <paramref name="actor"/> has just started until it is decided; an earlier one is no longer asked about.</summary>
    public void Watch(BizActor actor)
    {
        var waiting = new Waiting(actor, CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping));
        Interlocked.Exchange(ref _waiting, waiting)?.Stop();

        // the loop outlives the request: it takes nothing of its flow along (the request, its actor, its language)
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(() => AskUntilDecidedAsync(waiting.Token), CancellationToken.None);
        }
    }

    /// <summary>Stops asking.</summary>
    public void Stop() => Interlocked.Exchange(ref _waiting, null)?.Stop();

    /// <summary>Asks once. When the key arrived with this answer, the connection is noted: the last check and the audit log.</summary>
    public async Task<MatCloudStatus> AskAsync(CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            var before = await connection.GetStatusAsync(ct);
            if (before.State != MatCloudState.Pending)
            {
                return before;
            }

            var now = await connection.PollAsync(ct);
            if (now.IsConnected)
            {
                await NoteAsync(now, CancellationToken.None);
            }

            return now;
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose()
    {
        Stop();
        _one.Dispose();
    }

    private async Task AskUntilDecidedAsync(CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Interval, clock, ct);
                try
                {
                    if ((await AskAsync(ct)).State != MatCloudState.Pending)
                    {
                        return;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // the code is still valid: the next question may be answered. Only the kind of the problem, no words of the other side
                    logger.LogInformation("MatCloud could not be asked about the sign-in ({Kind}, {Status}).", ex.GetType().Name, (int?)(ex as MatCloudException)?.Status);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // cancelled on the page, a newer sign-in, or the application is stopping
        }
    }

    private async Task NoteAsync(MatCloudStatus now, CancellationToken ct)
    {
        var actor = Volatile.Read(ref _waiting)?.Actor ?? BizActor.System(companyId: null);
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor))
        {
            await scope.ServiceProvider.GetRequiredService<ConnectionChecks>().SaveAsync(MatCloudAccount.ConnectionId, nameof(CloudState.Connected), null, ct);
            await scope.ServiceProvider.GetRequiredService<IAuditLog>().WriteAsync(
                MatCloudAccount.ConnectedAction,
                summary: Text.In(BizLanguages.Default, "connections.MatCloud.Audit.Connected", MatCloudAccount.AccountOf(now), CloudAddress.Host(now.Server!)),
                ct: ct);
        }
    }

    private sealed class Waiting(BizActor actor, CancellationTokenSource stop)
    {
        public BizActor Actor { get; } = actor;

        public CancellationToken Token { get; } = stop.Token;

        public void Stop()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }
}
