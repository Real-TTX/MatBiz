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
    private readonly SemaphoreSlim _one = new(1, 1);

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

    /// <summary>Gets a code and asks about it until it is decided; an earlier one is no longer asked about.</summary>
    /// <exception cref="TaskBoardException">MatDo gives no code.</exception>
    public async Task StartAsync(BizActor actor, long companyId, string address, string device, CancellationToken ct)
    {
        var start = await board.StartSignInAsync(address, device, ct);
        var waiting = new Waiting(actor, address, device, start, clock.GetUtcNow() + start.ExpiresIn, CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping));
        Forget(companyId);
        _waiting[companyId] = waiting;

        // the loop outlives the request: it takes nothing of its flow along (the request, its actor, its language)
        using (ExecutionContext.SuppressFlow())
        {
            _ = Task.Run(() => AskUntilDecidedAsync(companyId, waiting), CancellationToken.None);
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
        await _one.WaitAsync(ct);
        try
        {
            if (Of(companyId) is { End: null } waiting)
            {
                await AskAsync(companyId, waiting);
            }
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose()
    {
        foreach (var companyId in _waiting.Keys)
        {
            Forget(companyId);
        }

        _one.Dispose();
    }

    private async Task AskAsync(long companyId, Waiting waiting)
    {
        var answer = await board.PollAsync(waiting.Address, waiting.SignIn.DeviceCode, CancellationToken.None);
        if (answer.Result == TaskSignInResult.Pending)
        {
            return;
        }

        // cancelled or started anew while MatDo answered: the key of an earlier code is not kept
        if (answer.Token is { } token && _waiting.GetValueOrDefault(companyId) == waiting)
        {
            await using var scope = scopes.CreateAsyncScope();
            using (scope.ServiceProvider.GetRequiredService<IBizHost>().RunAs(waiting.Actor))
            {
                await scope.ServiceProvider.GetRequiredService<TaskBoardService>().FinishAsync(waiting.Address, waiting.Device, token);
            }

            Forget(companyId);
            return;
        }

        waiting.Decide(answer.Result);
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
