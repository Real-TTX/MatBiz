using MatBiz.Contracts.Connections;
using MatBiz.Kernel.Audit;
using MatBiz.Kernel.Connections;
using MatBiz.Kernel.Hosting;
using MatBiz.Kernel.Mail;
using MatBiz.Kernel.Texts;
using MatPlatform;

namespace MatBiz.Host.Connections;

/// <summary>
/// The running sign-in at MatCloud (C-04): from the code on the page until somebody confirmed or refused it there, or it expired. It asks every few
/// seconds by itself, so nobody has to stay on the page, and as the administrator who started it: the moment the key arrives is written to the audit
/// log exactly once, whether this loop or "Jetzt prüfen" found it. MatPlatform's own loop is not used: it cannot tell MatBiz and stops at the first
/// refusal of an overloaded server.
/// <para>
/// MatCloud hands the key out exactly once. So whoever asks may give up only while waiting for the turn (<see cref="InTurnAsync"/>): a question that
/// has begun, keeping its key and noting it run to the end, bounded by <see cref="HostConnectionServices.RequestTimeout"/>.
/// </para>
/// </summary>
internal sealed class CloudSignIn(
    MatCloudConnection connection, CloudMemory memory, IServiceScopeFactory scopes, TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<CloudSignIn> logger) : IDisposable
{
    /// <summary>The time between two questions (MatCloud asks for at least two seconds).</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _one = new(1, 1);
    private Waiting? _waiting;

    /// <summary>The address of the last sign-in, also after it ended without a connection; null when it was cancelled or there was none.</summary>
    public string? Server => Volatile.Read(ref _waiting)?.Start.Server;

    /// <summary>
    /// Asks about the sign-in <paramref name="actor"/> has just started (<paramref name="start"/>: how it stands) until it is decided; an earlier one is
    /// no longer asked about.
    /// </summary>
    public void Watch(BizActor actor, MatCloudStatus start)
    {
        var waiting = new Waiting(actor, start, CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping));
        Interlocked.Exchange(ref _waiting, waiting)?.Stop();

        // the loop outlives the request: it takes nothing of its flow along (the request, its actor, its language)
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(() => AskUntilDecidedAsync(waiting.Token), CancellationToken.None);
        }
    }

    /// <summary>Stops asking and forgets the sign-in.</summary>
    public void Stop() => Interlocked.Exchange(ref _waiting, null)?.Stop();

    /// <summary>
    /// Where the connection stands; asks nobody. MatPlatform gives a code up as soon as somebody looks after it expired, although MatCloud still hands
    /// out the key when the code was confirmed in time. So in its last seconds the sign-in is told from memory, until the last question was asked.
    /// </summary>
    public async Task<MatCloudStatus> StatusAsync(CancellationToken ct) =>
        Volatile.Read(ref _waiting) is { Decided: false } waiting && clock.GetUtcNow() + Interval >= waiting.Start.ExpiresAt
            ? waiting.Start
            : await connection.GetStatusAsync(ct);

    /// <summary>Asks once. When the key arrived with this answer, the connection is noted: the last check and the audit log.</summary>
    /// <param name="ct">Gives up waiting for the turn; a question that has begun is not aborted.</param>
    public Task<MatCloudStatus> AskAsync(CancellationToken ct) => InTurnAsync(AskOnceAsync, ct);

    /// <summary>Asking, starting and disconnecting happen one after the other. <paramref name="ct"/> only waits for the turn.</summary>
    public async Task<T> InTurnAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        try
        {
            return await action();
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

    private async Task<MatCloudStatus> AskOnceAsync()
    {
        var waiting = Volatile.Read(ref _waiting);
        var now = await StatusAsync(CancellationToken.None);
        if (now.State != MatCloudState.Pending)
        {
            waiting?.Decide();
            return now;
        }

        // the code has expired by now: this is the last question, whatever comes back
        var last = clock.GetUtcNow() >= waiting?.Start.ExpiresAt;
        try
        {
            now = await connection.PollAsync(CancellationToken.None);
        }
        finally
        {
            if (last || now.State != MatCloudState.Pending)
            {
                waiting?.Decide();
            }
        }

        if (now.IsConnected)
        {
            await NoteAsync(waiting?.Actor ?? BizActor.System(companyId: null));
        }

        return now;
    }

    private async Task NoteAsync(BizActor actor)
    {
        // it may be another account: what the earlier one said about mail and space holds no longer
        memory.Forget();
        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(actor))
        {
            await scope.ServiceProvider.GetRequiredService<ConnectionChecks>()
                .SaveAsync(MatCloudAccount.ConnectionId, nameof(CloudState.Connected), null, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<CloudMailPause>().EndAsync(CancellationToken.None);

            // it stands in the log of the company the administrator works in, which others may read: no account and no address
            await scope.ServiceProvider.GetRequiredService<IAuditLog>().WriteAsync(
                MatCloudAccount.ConnectedAction, summary: Text.In(BizLanguages.Default, "connections.MatCloud.Audit.Connected"), ct: CancellationToken.None);
        }
    }

    private sealed class Waiting(BizActor actor, MatCloudStatus start, CancellationTokenSource stop)
    {
        private volatile bool _decided;

        public BizActor Actor { get; } = actor;

        /// <summary>How the sign-in stood when it began: its address, its code and until when that is valid.</summary>
        public MatCloudStatus Start { get; } = start;

        public CancellationToken Token { get; } = stop.Token;

        /// <summary>Confirmed, refused or given up: nothing is asked any more.</summary>
        public bool Decided => _decided;

        public void Decide() => _decided = true;

        public void Stop()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }
}
