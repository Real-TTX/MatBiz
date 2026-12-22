using System.Collections.Concurrent;
using MatBiz.Host.Accounts;

namespace MatBiz.Host.Devices;

/// <summary>
/// The answers of <see cref="DeviceService.AuthenticateAsync"/> for 20 seconds of the app's clock, so a client with many calls does not ask the
/// database each time. Disconnecting or replacing a device makes every answer stale (<see cref="Invalidate"/>); a change of an account does so
/// for its person through the epochs of <see cref="SessionCache"/> (switched off, made an administrator …); a restore clears it.
/// </summary>
internal sealed class DeviceCache(TimeProvider clock, SessionCache sessions) : Kernel.Hosting.IDatabaseCache
{
    /// <summary>How long an answer is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(20);

    private const int Most = 10_000;

    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private long _generation;

    /// <summary>Every answer is stale: a device was disconnected or replaced.</summary>
    public void Invalidate() => Interlocked.Increment(ref _generation);

    /// <summary>Forgets everything (a restore of a backup, K-19).</summary>
    public void Clear()
    {
        _entries.Clear();
        Invalidate();
    }

    /// <summary>The generation and the epoch of everything now, read before the database is asked.</summary>
    public (long Generation, long All) Mark() => (Interlocked.Read(ref _generation), sessions.Mark(null).All);

    /// <summary>The fresh answer for the hash of a key, when there is one.</summary>
    public bool TryGet(string hash, out DeviceSnapshot? snapshot)
    {
        snapshot = null;
        if (!_entries.TryGetValue(hash, out var entry))
        {
            return false;
        }

        var fresh = clock.GetUtcNow() - entry.At < Lifetime
                    && entry.Generation == Interlocked.Read(ref _generation)
                    && entry.All == sessions.Mark(null).All
                    && (entry.Snapshot is null || sessions.EpochOf(entry.Snapshot.PersonId) == entry.Epoch);
        if (!fresh)
        {
            _entries.TryRemove(hash, out _);
            return false;
        }

        snapshot = entry.Snapshot;
        return true;
    }

    /// <summary>Keeps the answer for the hash of a key; <paramref name="mark"/> as read before the database was asked.</summary>
    public void Set(string hash, DeviceSnapshot? snapshot, (long Generation, long All) mark)
    {
        if (_entries.Count >= Most)
        {
            _entries.Clear();
        }

        var epoch = snapshot is null ? 0 : sessions.EpochOf(snapshot.PersonId);
        _entries[hash] = new Entry(snapshot, mark.Generation, mark.All, epoch, clock.GetUtcNow());
    }

    /// <summary>Keeps the newer last use of a cached device without making the answer younger.</summary>
    public void Touch(string hash, DeviceSnapshot snapshot)
    {
        if (_entries.TryGetValue(hash, out var entry))
        {
            _entries.TryUpdate(hash, entry with { Snapshot = snapshot }, entry);
        }
    }

    private sealed record Entry(DeviceSnapshot? Snapshot, long Generation, long All, long Epoch, DateTimeOffset At);
}
