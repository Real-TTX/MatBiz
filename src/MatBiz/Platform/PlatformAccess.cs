using System.Collections.Concurrent;
using MatBiz.Kernel.Accounts;
using MatBiz.Kernel.Rights;
using MatPlatform;

namespace MatBiz.Host.Platform;

/// <summary>
/// MatIdentity behind <see cref="IExternalAccess"/> (K-04): a person with a subject of MatIdentity (<see cref="IAccounts.IdentitySubjectAsync"/>,
/// set by C-02 when the account is linked) is asked through <see cref="MatAccess.HasAsync"/> with the platform's key of the right (<see cref="PlatformKeys"/>);
/// without one the own roles decide. One per request: the subject of a person is looked up once.
/// </summary>
public sealed class PlatformAccess(MatAccess access, IAccounts accounts) : IExternalAccess
{
    private readonly ConcurrentDictionary<long, string?> _subjects = new();

    public async Task<bool> HasAsync(long personId, string right, bool fallback, CancellationToken ct = default) =>
        await SubjectAsync(personId, ct) is { } subject
            ? await access.HasAsync(subject, PlatformKeys.ToPlatform(right), fallback, ct)
            : fallback;

    public async Task<bool> IsDecidedAsync(long personId, CancellationToken ct = default) =>
        await SubjectAsync(personId, ct) is { } subject && await access.IsDecidedAsync(subject, ct);

    public string? DecidedText(string language) => MatAccess.Describe(language);

    private async Task<string?> SubjectAsync(long personId, CancellationToken ct)
    {
        if (_subjects.TryGetValue(personId, out var known))
        {
            return known;
        }

        var subject = await accounts.IdentitySubjectAsync(personId, ct);
        _subjects[personId] = subject;
        return subject;
    }
}
