using MatBiz.Contracts;
using MatBiz.Contracts.Connections;

namespace MatBiz.Host.Connections;

/// <summary>
/// What MatCloud said last about mail and the space (C-05), for the process: a run with many mails asks once, and the pages show numbers without asking
/// anybody. Forgotten when the installation is connected anew or disconnected; after a restart the next question or "Prüfen" fills it.
/// </summary>
internal sealed class CloudMemory(TimeProvider clock) : IDisposable
{
    /// <summary>How long an answer about mail holds.</summary>
    public static readonly TimeSpan MailKept = TimeSpan.FromMinutes(5);

    /// <summary>How long nobody asks again after a question that failed: every page and every mail would wait for the same silence.</summary>
    public static readonly TimeSpan ProblemKept = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lock _gate = new();
    private int _connection;
    private (CloudMailStatusDto Status, DateTimeOffset At)? _mail;
    private (BizException Problem, DateTimeOffset At)? _problem;
    private CloudStorageDto? _storage;

    /// <summary>What was heard last about mail, however old.</summary>
    public CloudMailStatusDto? Mail
    {
        get
        {
            lock (_gate)
            {
                return _mail?.Status;
            }
        }
    }

    /// <summary>What was heard last about the backups.</summary>
    public CloudStorageDto? Storage
    {
        get
        {
            lock (_gate)
            {
                return _storage;
            }
        }
    }

    /// <summary>
    /// The status of the mails: the kept one while it is new enough, else what <paramref name="ask"/> brings, asked by one caller while the others wait for
    /// it. A problem is kept, too, for a shorter time.
    /// </summary>
    /// <param name="ask">The question; it throws only <see cref="BizException"/> (or the cancellation).</param>
    /// <param name="fresh">Whether to ask in any case ("Prüfen").</param>
    /// <param name="ct">The cancellation.</param>
    public async Task<CloudMailStatusDto> MailAsync(Func<Task<CloudMailStatusDto>> ask, bool fresh, CancellationToken ct)
    {
        if (!fresh && Kept() is { } kept)
        {
            return kept;
        }

        await _one.WaitAsync(ct);
        try
        {
            if (!fresh && Kept() is { } meanwhile)
            {
                return meanwhile;
            }

            var connection = Volatile.Read(ref _connection);
            try
            {
                var status = await ask();
                Keep(connection, () => (_mail, _problem) = ((status, clock.GetUtcNow()), null));
                return status;
            }
            catch (BizException ex)
            {
                Keep(connection, () => _problem = (ex, clock.GetUtcNow()));
                throw;
            }
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>A mail went out: one more of today.</summary>
    public void Sent()
    {
        lock (_gate)
        {
            if (_mail is { } mail)
            {
                _mail = (mail.Status with { SentToday = mail.Status.SentToday + 1 }, mail.At);
            }
        }
    }

    /// <summary>The number of the present connection, to be given back to <see cref="Heard"/>.</summary>
    public int Connection => Volatile.Read(ref _connection);

    /// <summary>The backups and the space, asked over the connection <paramref name="connection"/>; an answer of an earlier account is dropped.</summary>
    public void Heard(int connection, CloudStorageDto storage) => Keep(connection, () => _storage = storage);

    /// <summary>Another connection, or none.</summary>
    public void Forget()
    {
        lock (_gate)
        {
            _connection++;
            (_mail, _problem, _storage) = (null, null, null);
        }
    }

    public void Dispose() => _one.Dispose();

    private void Keep(int connection, Action keep)
    {
        lock (_gate)
        {
            if (connection == _connection)
            {
                keep();
            }
        }
    }

    private CloudMailStatusDto? Kept()
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            if (_problem is { } problem && now - problem.At < ProblemKept)
            {
                // the same problem as a new exception: one instance must not collect the traces of several callers
                throw new BizException(problem.Problem.Code, problem.Problem.TextKey, [.. problem.Problem.Args]);
            }

            return _mail is { } mail && now - mail.At < MailKept ? mail.Status : null;
        }
    }
}
