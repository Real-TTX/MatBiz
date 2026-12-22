namespace MatBiz.Kernel.Rights;

/// <summary>
/// The seam to MatIdentity (K-04, ARCHITECTURE 5.4): when it is connected and sets the rights of a person, its answer wins over the person's own
/// roles; else the own roles decide. MatAccess knows no company, so what it decides holds in every company the person is a member of. The
/// kernel's default (<see cref="NoExternalAccess"/>) always answers the fallback; the standalone host registers <c>PlatformAccess</c>.
/// </summary>
public interface IExternalAccess
{
    /// <summary>Whether <paramref name="personId"/> has <paramref name="right"/>: the answer of MatIdentity when it decides, else <paramref name="fallback"/>.</summary>
    Task<bool> HasAsync(long personId, string right, bool fallback, CancellationToken ct = default);

    /// <summary>Whether MatIdentity sets the rights of <paramref name="personId"/> (the page "People" shows them as fixed).</summary>
    Task<bool> IsDecidedAsync(long personId, CancellationToken ct = default);

    /// <summary>The sentence for a person whose rights are set elsewhere, in <paramref name="language"/>; null when nobody else decides.</summary>
    string? DecidedText(string language);
}

/// <summary>Nobody else decides: the own roles do.</summary>
public sealed class NoExternalAccess : IExternalAccess
{
    public Task<bool> HasAsync(long personId, string right, bool fallback, CancellationToken ct = default) => Task.FromResult(fallback);

    public Task<bool> IsDecidedAsync(long personId, CancellationToken ct = default) => Task.FromResult(false);

    public string? DecidedText(string language) => null;
}

/// <summary>
/// A right as the Mat platform contract names it and back: the contract allows <c>^[a-z0-9][a-z0-9_-]{0,63}$</c>, so every dot becomes a dash
/// (<c>contacts.read</c> is <c>contacts-read</c>). A right has no dash of its own (<see cref="Contracts.Rights.RightKey"/>), so the way back is
/// exact. C-01 uses the same mapping for the manifest.
/// </summary>
public static class PlatformKeys
{
    /// <summary>The key of the platform for <paramref name="right"/>.</summary>
    public static string ToPlatform(string right)
    {
        ArgumentNullException.ThrowIfNull(right);
        return right.Replace('.', '-');
    }

    /// <summary>The right of the platform's key <paramref name="key"/>.</summary>
    public static string FromPlatform(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Replace('-', '.');
    }
}
