using MatBiz.Kernel.Data;
using MatBiz.Kernel.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;

namespace MatBiz.Kernel.Client;

/// <summary>What <see cref="IdempotencyStore.BeginAsync"/> found.</summary>
public enum IdempotencyOutcome
{
    /// <summary>The key is new: the call runs and its answer is kept (<see cref="IdempotencyStore.CompleteAsync"/>).</summary>
    Started = 0,

    /// <summary>The call ran before with the same body: its answer is given again.</summary>
    Replay = 1,

    /// <summary>The key came before with another method, path or body (<c>422 idempotency_mismatch</c>).</summary>
    Mismatch = 2,

    /// <summary>The first call with the key still runs (<c>409 idempotency_in_progress</c>); after <see cref="IdempotencyStore.LongestCall"/> it counts as gone.</summary>
    InProgress = 3,
}

/// <summary>The answer of <see cref="IdempotencyStore.BeginAsync"/>.</summary>
/// <param name="Outcome">What was found.</param>
/// <param name="Id">The row to complete (<see cref="IdempotencyOutcome.Started"/>).</param>
/// <param name="Status">The kept status (<see cref="IdempotencyOutcome.Replay"/>).</param>
/// <param name="Response">The kept body as JSON; null for none (<see cref="IdempotencyOutcome.Replay"/>).</param>
public sealed record IdempotencyBegin(IdempotencyOutcome Outcome, long? Id = null, int Status = 0, string? Response = null);

/// <summary>
/// The keys of <c>Idempotency-Key</c> (K-16, table <c>kernel.IdempotencyKey</c>): one row per caller and key, unique, with the method, path and
/// the hash of the body of the first call and, once it ended, its status and answer. A row is good for 24 hours; older ones are removed.
/// </summary>
public sealed class IdempotencyStore
{
    /// <summary>How long a key is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>A call without an answer after this time ended with its server: the next call with its key runs, instead of being refused for a day.</summary>
    public static readonly TimeSpan LongestCall = TimeSpan.FromMinutes(10);

    /// <summary>The longest key.</summary>
    public const int MaxKeyLength = IdempotencyKey.KeyLength;

    private static long _lastCleanUp;

    private readonly IBizHost _host;
    private readonly KernelDbContext _db;

    internal IdempotencyStore(IBizHost host, KernelDbContext db)
    {
        _host = host;
        _db = db;
    }

    /// <summary>Claims <paramref name="key"/> of <paramref name="actorKey"/> for this call, or tells what the first call with it did.</summary>
    public async Task<IdempotencyBegin> BeginAsync(string actorKey, string key, string method, string path, string bodyHash, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(actorKey);
        ArgumentNullException.ThrowIfNull(key);
        var now = _host.Clock.GetUtcNow().UtcDateTime;
        await CleanUpAsync(now, ct);
        var cutoff = now - Lifetime;
        var set = _db.Set<IdempotencyKey>();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var row = await set.AsNoTracking().FirstOrDefaultAsync(k => k.ActorKey == actorKey && k.Key == key, ct);
            if (row is not null && row.CreatedAt < cutoff)
            {
                await set.Where(k => k.Id == row.Id).ExecuteDeleteAsync(ct);
                row = null;
            }

            if (row is not null)
            {
                if (row.Method != method || row.Path != path || row.BodyHash != bodyHash)
                {
                    return new IdempotencyBegin(IdempotencyOutcome.Mismatch);
                }

                if (row.Status != 0)
                {
                    return new IdempotencyBegin(IdempotencyOutcome.Replay, row.Id, row.Status, row.Response);
                }

                // of several calls that find the first one gone, one goes on
                return row.CreatedAt < now - LongestCall
                       && await set.Where(k => k.Id == row.Id && k.Status == 0 && k.CreatedAt == row.CreatedAt).ExecuteUpdateAsync(u => u.SetProperty(k => k.CreatedAt, now), ct) == 1
                    ? new IdempotencyBegin(IdempotencyOutcome.Started, row.Id)
                    : new IdempotencyBegin(IdempotencyOutcome.InProgress);
            }

            var fresh = new IdempotencyKey { ActorKey = actorKey, Key = key, Method = method, Path = Cut(path, IdempotencyKey.PathLength), BodyHash = bodyHash, CreatedAt = now };
            set.Add(fresh);
            try
            {
                await _db.SaveChangesAsync(ct);
                return new IdempotencyBegin(IdempotencyOutcome.Started, fresh.Id);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // a call with the same key came at the same moment: read what it claimed
                _db.Entry(fresh).State = EntityState.Detached;
            }
        }

        return new IdempotencyBegin(IdempotencyOutcome.InProgress);
    }

    /// <summary>Keeps the answer of the call that claimed <paramref name="id"/>.</summary>
    public Task CompleteAsync(long id, int status, string? response, CancellationToken ct = default) =>
        _db.Set<IdempotencyKey>().Where(k => k.Id == id)
            .ExecuteUpdateAsync(u => u.SetProperty(k => k.Status, status).SetProperty(k => k.Response, response), ct);

    /// <summary>Gives the key free again (the call failed without an answer worth keeping).</summary>
    public Task AbandonAsync(long id, CancellationToken ct = default) =>
        _db.Set<IdempotencyKey>().Where(k => k.Id == id).ExecuteDeleteAsync(ct);

    /// <summary>Removes every key older than <see cref="Lifetime"/> now (the clean-up of the platform, C-01); returns how many went.</summary>
    internal Task<int> PurgeAsync(CancellationToken ct = default)
    {
        var cutoff = _host.Clock.GetUtcNow().UtcDateTime - Lifetime;
        return _db.Set<IdempotencyKey>().Where(k => k.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    // at most once a minute per process: the rows older than a day go
    private async Task CleanUpAsync(DateTime now, CancellationToken ct)
    {
        var last = Interlocked.Read(ref _lastCleanUp);
        if (now.Ticks - last < TimeSpan.TicksPerMinute && now.Ticks >= last)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _lastCleanUp, now.Ticks, last) == last)
        {
            var cutoff = now - Lifetime;
            await _db.Set<IdempotencyKey>().Where(k => k.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
        }
    }

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>A row of <c>kernel.IdempotencyKey</c>: no company, no audit, not in the change log; removed after 24 hours.</summary>
internal sealed class IdempotencyKey
{
    public const int KeyLength = 100;

    public const int PathLength = 400;

    public long Id { get; set; }

    /// <summary>Who sent it: the hash of the key of the request and the company.</summary>
    public string ActorKey { get; set; } = string.Empty;

    public string Key { get; set; } = string.Empty;

    public string Method { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the body, lower case hex.</summary>
    public string BodyHash { get; set; } = string.Empty;

    /// <summary>The status of the answer; 0 while the call runs.</summary>
    public int Status { get; set; }

    /// <summary>The body of the answer (JSON); null for none.</summary>
    public string? Response { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>The table of the keys in the kernel's schema.</summary>
internal sealed class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
{
    public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ActorKey).HasMaxLength(200);
        builder.Property(x => x.Key).HasMaxLength(IdempotencyKey.KeyLength);
        builder.Property(x => x.Method).HasMaxLength(10);
        builder.Property(x => x.Path).HasMaxLength(IdempotencyKey.PathLength);
        builder.Property(x => x.BodyHash).HasMaxLength(64);
        builder.Property(x => x.Response).HasColumnType("jsonb");
        builder.HasIndex(x => new { x.ActorKey, x.Key }).IsUnique();
        builder.HasIndex(x => x.CreatedAt);
    }
}
