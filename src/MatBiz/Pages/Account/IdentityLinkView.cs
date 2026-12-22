using MatBiz.Contracts.Accounts;
using MatPlatform;

namespace MatBiz.Host.Pages.Account;

/// <summary>
/// What the pages of an account show about its link to MatIdentity (C-02): since when, and what MatIdentity sets there (role, rights and quotas,
/// shown as fixed). Read from the account and from <see cref="MatAccess"/> (what MatIdentity sent at the person's last sign-in).
/// </summary>
/// <param name="LinkedAt">When the account was linked (UTC).</param>
/// <param name="Role">The role of the installation (fixed when <paramref name="Decided"/>).</param>
/// <param name="Decided">MatIdentity sets role, rights and quotas of the person.</param>
/// <param name="Permissions">The rights MatIdentity gave (platform keys).</param>
/// <param name="Quotas">The quotas MatIdentity set (null: no limit).</param>
public sealed record IdentityLinkView(DateTime? LinkedAt, AccountRole Role, bool Decided, IReadOnlyList<string> Permissions, IReadOnlyDictionary<string, long?> Quotas)
{
    /// <summary>The view of <paramref name="account"/>; null when it is not linked.</summary>
    public static async Task<IdentityLinkView?> LoadAsync(MatAccess access, AccountDto account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(account);
        if (account.IdentitySubject is not { } subject)
        {
            return null;
        }

        var person = await access.GetAsync(subject, ct);
        return person is { Decided: true }
            ? new IdentityLinkView(account.IdentityLinkedAt, account.Role, true, person.Permissions, person.Quotas)
            : new IdentityLinkView(account.IdentityLinkedAt, account.Role, false, [], new Dictionary<string, long?>());
    }
}
