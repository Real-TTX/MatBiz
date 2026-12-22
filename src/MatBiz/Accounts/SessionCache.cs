using System.Collections.Concurrent;
using MatBiz.Kernel.Rights;

namespace MatBiz.Host.Accounts;

/// <summary>What a request needs to know about its session: still valid, who is behind it, what the person chose.</summary>
/// <param name="Token">The token of the session (what the cookie carries).</param>
/// <param name="PersonId">The person (the account's key).</param>
/// <param name="AppId">The account's id outside the database.</param>
/// <param name="Name">The name.</param>
/// <param name="Email">The address.</param>
/// <param name="IsAdmin">An administrator of the installation.</param>
/// <param name="Language">The language of the pages.</param>
/// <param name="TimeZone">The time zone.</param>
/// <param name="Theme">The theme (<c>system</c>, <c>light</c>, <c>dark</c>).</param>
/// <param name="HasSecondStep">Whether the person set up a second step.</param>
/// <param name="MustSetUpSecondStep">Whether the rules of the installation want a second step the person does not have yet.</param>
/// <param name="ExpiresDate">When the session ends (UTC).</param>
/// <param name="ViaIdentity">Whether the session came through MatIdentity (C-02): it keeps an ID token or a <c>sid</c>.</param>
internal sealed record SessionSnapshot(
    Guid Token,
    long PersonId,
    Guid AppId,
    string Name,
    string Email,
    bool IsAdmin,
    string Language,
    string TimeZone,
    string Theme,
    bool HasSecondStep,
    bool MustSetUpSecondStep,
    DateTime ExpiresDate,
    bool ViaIdentity = false);

/// <summary>
/// The answers of <see cref="SignInService.ValidateAsync"/> for 15 seconds of the app's clock (port of generation 2's <c>SessionCache</c>), so a
/// page with many requests does not ask the database each time. Ending a session or changing an account calls <see cref="InvalidateUser"/>,
/// which makes every cached answer for that person stale at once; a change of the rules calls <see cref="InvalidateAll"/>.
/// </summary>
internal sealed class SessionCache(TimeProvider clock, RightsCache rights) : Kernel.Hosting.IDatabaseCache
{
    /// <summary>How long an answer is kept.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);

    private const int Most = 10_000;

    private readonly ConcurrentDictionary<Guid, Entry> _entries = new();
    private readonly ConcurrentDictionary<long, long> _epochs = new();
    private long _all;

    /// <summary>Every cached answer about <paramref name="personId"/> is stale.</summary>
    public void InvalidateUser(long personId)
    {
        _epochs.AddOrUpdate(personId, 1, (_, old) => old + 1);

        // K-04: a change of the account (administrator, active, subject) changes its rights too
        rights.Forget(personId);
    }

    /// <summary>Every cached answer is stale (the rules of the sign-in changed, a restore).</summary>
    public void InvalidateAll()
    {
        Interlocked.Increment(ref _all);
        rights.Clear();
    }

    /// <summary>A restore replaced the database (K-19): every cached answer is stale.</summary>
    public void Clear() => InvalidateAll();

    /// <summary>The cached answer for <paramref name="token"/>, when there is a fresh one.</summary>
    public bool TryGet(Guid token, out SessionSnapshot? snapshot)
    {
        snapshot = null;
        if (!_entries.TryGetValue(token, out var entry))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        var fresh = now - entry.At < Lifetime
                    && entry.All == Interlocked.Read(ref _all)
                    && (entry.Snapshot is null || (_epochs.GetValueOrDefault(entry.Snapshot.PersonId) == entry.Epoch && entry.Snapshot.ExpiresDate > now.UtcDateTime));
        if (!fresh)
        {
            _entries.TryRemove(token, out _);
            return false;
        }

        snapshot = entry.Snapshot;
        return true;
    }

    /// <summary>Keeps the answer for <paramref name="token"/>; <paramref name="epoch"/> and <paramref name="all"/> as read before the database was asked.</summary>
    public void Set(Guid token, SessionSnapshot? snapshot, long epoch, long all)
    {
        if (_entries.Count >= Most)
        {
            _entries.Clear();
        }

        _entries[token] = new Entry(snapshot, epoch, all, clock.GetUtcNow());
    }

    /// <summary>The epoch of a person and of everything now (read before the database is asked, so a change in between is not hidden).</summary>
    public (long Epoch, long All) Mark(long? personId) =>
        (personId is { } id ? _epochs.GetValueOrDefault(id) : 0, Interlocked.Read(ref _all));

    /// <summary>The epoch of <paramref name="personId"/>.</summary>
    public long EpochOf(long personId) => _epochs.GetValueOrDefault(personId);

    private sealed record Entry(SessionSnapshot? Snapshot, long Epoch, long All, DateTimeOffset At);
}
