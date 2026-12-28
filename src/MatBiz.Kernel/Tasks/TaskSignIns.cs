using System.Collections.Concurrent;
using MatBiz.Kernel.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatBiz.Kernel.Tasks;

/// <summary>
/// The running sign-ins at MatDo (C-08), one per company: from the code on the page until somebody confirmed or refused it there, or it expired. It asks by itself in the
/// rhythm MatDo names, so nobody has to stay on the page, and as the person who started it.
/// <para>
/// MatDo hands the key out exactly once. So whoever asks may give up only while waiting for the turn: a question that has begun and keeping its key run to the end.
/// </para>
/// </summary>
internal sealed class TaskSignIns(ITaskBoard board, IServiceScopeFactory scopes, TimeProvider clock, IHostApplicationLifetime lifetime, ILogger<TaskSignIns> logger) : IDisposable
{
    private readonly ConcurrentDictionary<long, Waiting> _waiting = new();
    private readonly Lock _change = new();

    /// <summary>The sign-in of the company: waiting, or how it ended without a key (until the next one); null for none.</summary>
    public Waiting? Of(long companyId)
    {
        var waiting = _waiting.GetValueOrDefault(companyId);
        if (waiting is { End: null } && clock.GetUtcNow() >= waiting.ExpiresAt + waiting.SignIn.Interval)
        {
            waiting.Decide(TaskSignInResult.Expired);
        }

        return waiting;
    }

    /// <summary>
    /// Gets a code and asks about it until it is decided; an earlier one of the same person is no longer asked about. False when another person's sign-in waits: whoever confirms
    /// a code gives their account to the view of the one who started, so nobody's code takes the place of another's.
    /// </summary>
    /// <exception cref="TaskBoardException">MatDo gives no code.</exception>
    public async Task<bool> StartAsync(BizActor actor, long companyId, string address, string device, CancellationToken ct)
    {
        var start = await board.StartSignInAsync(address, device, ct);
        var waiting = new Waiting(actor, address, device, start, clock.GetUtcNow() + start.ExpiresIn, CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping));
        lock (_change)
        {
            if (Of(companyId) is { End: null } other && other.Actor.PersonId != actor.PersonId)
            {
                waiting.Stop();
                return false;
            }

            Forget(companyId);
            _waiting[companyId] = waiting;
        }

        // the loop outlives the request: it takes nothing of its flow along (the request, its actor, its language)
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(() => AskUntilDecidedAsync(companyId, waiting), CancellationToken.None);
        }

        return true;
    }

    /// <summary>Forgets how a sign-in ended; one that waits goes on.</summary>
    public void ForgetEnded(long companyId)
    {
        if (_waiting.GetValueOrDefault(companyId) is { End: not null } ended)
        {
            Remove(companyId, ended);
        }
    }

    /// <summary>Stops asking and forgets the sign-in.</summary>
    public void Forget(long companyId)
    {
        if (_waiting.TryRemove(companyId, out var waiting))
        {
            waiting.Stop();
        }
    }

    /// <summary>Asks once about the sign-in of the company, if one waits.</summary>
    /// <param name="companyId">The company.</param>
    /// <param name="ct">Gives up waiting for the turn; a question that has begun is not aborted.</param>
    /// <exception cref="TaskBoardException">MatDo does not answer.</exception>
    public async Task AskAsync(long companyId, CancellationToken ct)
    {
        if (Of(companyId) is not { End: null } waiting)
        {
            return;
        }

        // the turn belongs to this sign-in: a MatDo that hangs holds up no other company
        await waiting.Turn.WaitAsync(ct);
        try
        {
            if (waiting.End is null && _waiting.GetValueOrDefault(companyId) == waiting)
            {
                await AskAsync(companyId, waiting);
            }
        }
        finally
        {
            waiting.Turn.Release();
        }
    }

    public void Dispose()
    {
        foreach (var companyId in _waiting.Keys)
        {
            Forget(companyId);
        }
    }

    /// <summary>Takes away exactly this sign-in, never a newer one.</summary>
    private void Remove(long companyId, Waiting waiting)
    {
        if (_waiting.TryRemove(new KeyValuePair<long, Waiting>(companyId, waiting)))
        {
            waiting.Stop();
        }
    }

    private async Task AskAsync(long companyId, Waiting waiting)
    {
        var answer = await board.PollAsync(waiting.Address, waiting.SignIn.DeviceCode, CancellationToken.None);
        if (answer.Result == TaskSignInResult.Pending)
        {
            return;
        }

        if (answer.Token is not { } token)
        {
            waiting.Decide(answer.Result);
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(waiting.Actor))
        {
            var service = scope.ServiceProvider.GetRequiredService<TaskBoardService>();
            if (!await service.MayStillConnectAsync())
            {
                // the code was valid for minutes: the right may have gone meanwhile
                waiting.Decide(TaskSignInResult.Denied);
                return;
            }

            // cancelled while MatDo answered: the key of that code is not kept
            if (_waiting.GetValueOrDefault(companyId) != waiting)
            {
                return;
            }

            await service.KeepKeyAsync(waiting.Address, waiting.Device, token);

            try
            {
                // until account and project are known the page goes on waiting: it draws the connection once
                await service.SettleAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning("The new connection with MatDo of the company {Company} could not be set up at once ({Kind}); the worker goes on with it.", companyId, ex.GetType().Name);
            }
            finally
            {
                // the company is connected: whatever happened after the key was kept, this sign-in did not fail
                Remove(companyId, waiting);
            }
        }
    }

    private async Task AskUntilDecidedAsync(long companyId, Waiting waiting)
    {
        var pause = waiting.SignIn.Interval;
        try
        {
            while (waiting.End is null)
            {
                await Task.Delay(pause, clock, waiting.Token);
                pause = waiting.SignIn.Interval;
                try
                {
                    await AskAsync(companyId, waiting.Token);
                }
                catch (TaskBoardException ex)
                {
                    // the code is still valid: the next question may be answered
                    pause = ex.Problem == TaskBoardProblem.TooMany ? ex.RetryAfter ?? TaskStore.UsualPause : pause;
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not ObjectDisposedException)
                {
                    // MatDo gives the key once: it is lost, somebody has to start again. Only the kind of the problem
                    logger.LogError("The sign-in at MatDo could not be kept for the company {Company} ({Kind}).", companyId, ex.GetType().Name);
                    waiting.Decide(TaskSignInResult.Expired);
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // cancelled on the page, a newer sign-in, or the application is stopping
        }
    }

    /// <summary>A sign-in and how it ended.</summary>
    internal sealed class Waiting(BizActor actor, string address, string device, TaskSignIn signIn, DateTimeOffset expiresAt, CancellationTokenSource stop)
    {
        private volatile object? _end;

        public BizActor Actor { get; } = actor;

        public string Address { get; } = address;

        public string Device { get; } = device;

        public TaskSignIn SignIn { get; } = signIn;

        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        public CancellationToken Token { get; } = stop.Token;

        /// <summary>One question at a time. Never disposed: one that is running still gives it back.</summary>
        public SemaphoreSlim Turn { get; } = new(1, 1);

        /// <summary>How it ended; null while it waits.</summary>
        public TaskSignInResult? End => (TaskSignInResult?)_end;

        public void Decide(TaskSignInResult end) => _end = end;

        public void Stop()
        {
            stop.Cancel();
            stop.Dispose();
        }
    }
}
